use std::io;
use std::sync::Arc;

use super::epp::AdaptivePowerEppTuner;
use super::ownership::{active_spanky_scheme, read_ac_setting, restore_all, EPP_SETTING};
use super::profile::AdaptivePowerProfile;
use super::sampler::AdaptiveProcessSampler;
use crate::adaptive_power_types::{
    ForegroundIdentity, PowerModeState, ProcessSample, RuntimeMode, StatusCriticalKey,
};
use crate::ai_smart::AiSmartRuntimeDecision;
use crate::ai_system_types::{load_config, AiSystemRuntimeConfig};
use crate::cancel::{CancellationToken, Cancelled};
use crate::lianli_hid;
use crate::logging;
use crate::native::power::WorkloadStabilizer;
use crate::native::{AiCpuLoadSource, AiWorkloadClass, NativeCore};
use crate::telemetry::CpuTelemetrySample;
use crate::time::{qpc_frequency, qpc_now, DotNetDateTime, TICKS_PER_SECOND};

mod foreground;
mod policy;
mod sampling;
mod status;
mod tick_log;
mod transition;

use foreground::foreground_identity;
use sampling::SampleMetrics;
use status::StatusInput;
use tick_log::TickLogInput;
use transition::TransitionInput;

const REFRESH_INTERVAL_TICKS: i64 = 30 * TICKS_PER_SECOND;
const STATUS_RETRY_TICKS: i64 = 30 * TICKS_PER_SECOND;

/// Produkční orchestrace adaptive power runtimeu. Čisté politiky a mutace
/// zůstávají v NativeCore; tento modul jen spojuje evidence, stav a read-back.
pub(crate) struct AdaptivePowerRuntimeService {
    native: Arc<NativeCore>,
    sampler: Option<AdaptiveProcessSampler>,
    profile: AdaptivePowerProfile,
    epp_tuner: AdaptivePowerEppTuner,
    stabilizer: Option<WorkloadStabilizer>,
    frequency: i64,
    mode: RuntimeMode,
    power_state: PowerModeState,
    load_initialized: bool,
    last_cpu_load_source: AiCpuLoadSource,
    smoothed_load: f64,
    last_apply_stamp: i64,
    last_mode_transition_utc: DotNetDateTime,
    last_mode_transition_stamp: i64,
    last_idle_exit_utc: DotNetDateTime,
    verified_transitions: i32,
    last_log_utc: DotNetDateTime,
    last_cooling_limit_log_utc: DotNetDateTime,
    last_base_heal_stamp: i64,
    last_disabled_restore_utc: DotNetDateTime,
    was_power_managed: bool,
    last_status_write_utc: DotNetDateTime,
    last_status_failure_utc: DotNetDateTime,
    last_status_error_log_utc: DotNetDateTime,
    last_critical_status_key: Option<StatusCriticalKey>,
    cached_process_sample: ProcessSample,
    last_process_sample_utc: DotNetDateTime,
    last_sampled_foreground: ForegroundIdentity,
    last_blocker: String,
    current_config: Option<AiSystemRuntimeConfig>,
    game_active: bool,
    real_idle: bool,
    load_percent: f64,
    cpu_load_known: bool,
    workload: AiWorkloadClass,
    last_sample_metric_utc: DotNetDateTime,
    sample_metrics: SampleMetrics,
    sampler_summary: String,
}

impl AdaptivePowerRuntimeService {
    pub(crate) fn new(native: Arc<NativeCore>) -> Self {
        let profile = AdaptivePowerProfile::load(&native);
        let sampler = match AdaptiveProcessSampler::new(Arc::clone(&native)) {
            Ok(sampler) => Some(sampler),
            Err(error) => {
                logging::error(
                    "power",
                    "Adaptive process sampler init failed; CPU evidence stays unavailable",
                    Some(&error),
                );
                None
            }
        };
        let stabilizer = native.create_workload_stabilizer().ok();
        Self {
            native: native.clone(),
            sampler,
            profile,
            epp_tuner: AdaptivePowerEppTuner::new(Arc::clone(&native)),
            stabilizer,
            frequency: qpc_frequency().unwrap_or(0),
            mode: RuntimeMode::Unknown,
            power_state: PowerModeState::default(),
            load_initialized: false,
            last_cpu_load_source: AiCpuLoadSource::Unknown,
            smoothed_load: 0.0,
            last_apply_stamp: 0,
            last_mode_transition_utc: DotNetDateTime::MIN_VALUE,
            last_mode_transition_stamp: 0,
            last_idle_exit_utc: DotNetDateTime::MIN_VALUE,
            verified_transitions: 0,
            last_log_utc: DotNetDateTime::MIN_VALUE,
            last_cooling_limit_log_utc: DotNetDateTime::MIN_VALUE,
            last_base_heal_stamp: 0,
            last_disabled_restore_utc: DotNetDateTime::MIN_VALUE,
            was_power_managed: false,
            last_status_write_utc: DotNetDateTime::MIN_VALUE,
            last_status_failure_utc: DotNetDateTime::MIN_VALUE,
            last_status_error_log_utc: DotNetDateTime::MIN_VALUE,
            last_critical_status_key: None,
            cached_process_sample: ProcessSample::default(),
            last_process_sample_utc: DotNetDateTime::MIN_VALUE,
            last_sampled_foreground: ForegroundIdentity::default(),
            last_blocker: String::new(),
            current_config: None,
            game_active: false,
            real_idle: false,
            load_percent: 0.0,
            cpu_load_known: false,
            workload: AiWorkloadClass::Unknown,
            last_sample_metric_utc: DotNetDateTime::MIN_VALUE,
            sample_metrics: SampleMetrics::default(),
            sampler_summary: "Měření nákladů monitoringu se připravuje".to_owned(),
        }
    }

    pub(crate) fn blocker(&self) -> &str {
        &self.last_blocker
    }

    pub(crate) fn mode_name(&self) -> &'static str {
        self.mode.name()
    }

    pub(crate) fn game_active(&self) -> bool {
        self.game_active
    }

    pub(crate) fn real_idle(&self) -> bool {
        self.real_idle
    }

    pub(crate) fn cpu_load_known(&self) -> bool {
        self.cpu_load_known
    }

    pub(crate) fn load_percent(&self) -> f64 {
        self.load_percent
    }

    pub(crate) fn workload(&self) -> AiWorkloadClass {
        self.workload
    }

    pub(crate) fn current_config(&self) -> Option<AiSystemRuntimeConfig> {
        self.current_config.clone()
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "Vstupy odpovídají jednomu FanAgent ticku."
    )]
    pub(crate) fn tick(
        &mut self,
        telemetry: &CpuTelemetrySample,
        fan_rpms: Option<[i32; lianli_hid::PHYSICAL_FAN_CHANNELS]>,
        auto65_enabled: bool,
        ai_smart_enabled: bool,
        smoothness_allows_experiment: bool,
        ai_decision: &AiSmartRuntimeDecision,
        cancellation: &CancellationToken,
    ) -> io::Result<()> {
        cancellation
            .run(|| ())
            .map_err(|_| io::Error::new(io::ErrorKind::Interrupted, Cancelled))?;
        let previous_cpu_load_known = self.cpu_load_known;
        self.cpu_load_known = false;
        self.current_config = None;

        let snapshot_now = DotNetDateTime::utc_now();
        let user_input_idle = self.user_input_idle();
        let scan_interval = self.native.adaptive_scan_interval(
            self.workload.ordinal(),
            self.game_active,
            telemetry.load_percent,
            self.workload == AiWorkloadClass::Idle && user_input_idle,
        )?;
        let foreground = foreground_identity(&self.native);
        let had_process_baseline = self.last_process_sample_utc != DotNetDateTime::MIN_VALUE;
        let reuse = self.native.adaptive_can_reuse(
            self.last_process_sample_utc.ticks(),
            snapshot_now.ticks(),
            i64::from(scan_interval) * TICKS_PER_SECOND,
            self.cached_process_sample.foreground_pid,
            foreground.process_id,
            self.last_sampled_foreground.window != 0,
            self.last_sampled_foreground.window,
            foreground.window,
        )?;
        let process_sample = if reuse {
            self.sample_metrics.cache_reuses = self.sample_metrics.cache_reuses.saturating_add(1);
            self.cached_process_sample.clone()
        } else {
            let sample =
                self.sample_process_load(foreground.process_id, snapshot_now, cancellation)?;
            let after = foreground_identity(&self.native);
            if !self
                .native
                .adaptive_same_foreground(
                    foreground.window,
                    foreground.process_id,
                    after.window,
                    after.process_id,
                )
                .unwrap_or(false)
            {
                self.last_sampled_foreground = ForegroundIdentity::default();
                self.workload = AiWorkloadClass::Unknown;
                return Ok(());
            }
            self.last_sampled_foreground = foreground;
            sample
        };
        self.cached_process_sample = process_sample.clone();

        if !had_process_baseline {
            if let Some(stabilizer) = self.stabilizer.as_mut() {
                let _ = stabilizer.reset();
            }
        }
        let selected = self.native.select_cpu_load(
            telemetry.load_percent,
            process_sample.total_percent,
            process_sample.representative_coverage,
        )?;
        let (cpu_load_known, raw_load, current_source) = match selected {
            Some((raw, source)) => (true, raw, source),
            None => (false, 0.0, AiCpuLoadSource::Unknown),
        };
        if cpu_load_known {
            self.smoothed_load = self.native.smooth_cpu_load(
                self.smoothed_load,
                raw_load,
                self.load_initialized,
                self.last_cpu_load_source,
                current_source,
            )?;
            self.load_initialized = true;
        } else {
            self.load_initialized = false;
            if let Some(stabilizer) = self.stabilizer.as_mut() {
                let _ = stabilizer.reset();
            }
        }
        self.last_cpu_load_source = current_source;
        let load = if cpu_load_known {
            self.smoothed_load.clamp(0.0, 100.0)
        } else {
            f64::NAN
        };
        if !cpu_load_known {
            self.last_blocker = "CPU evidence unavailable".to_owned();
        } else if process_sample.top_process.trim().is_empty() {
            self.last_blocker = "none".to_owned();
        } else if !reuse || !previous_cpu_load_known {
            self.last_blocker = format!(
                "{} {:.1}%",
                process_sample.top_process, process_sample.top_percent
            );
        }

        let hardware_cpu_trusted = telemetry
            .load_percent
            .is_some_and(|value| self.native.cpu_load_valid(value).unwrap_or(false));
        let real_idle = hardware_cpu_trusted
            && cpu_load_known
            && self
                .native
                .adaptive_idle_is_real(load, user_input_idle)
                .unwrap_or(false);
        let observed_workload = if cpu_load_known {
            self.native.classify_workload(
                process_sample.game_active,
                real_idle,
                Some(&process_sample.foreground_process),
                Some(&process_sample.top_process),
                process_sample.top_percent,
                load,
            )?
        } else {
            AiWorkloadClass::Unknown
        };
        let workload = if cpu_load_known {
            self.stabilizer
                .as_mut()
                .and_then(|stabilizer| {
                    stabilizer
                        .update_distinct(
                            observed_workload.ordinal(),
                            self.last_process_sample_utc.ticks(),
                        )
                        .ok()
                })
                .and_then(|snapshot| AiWorkloadClass::from_ordinal(snapshot.stable))
                .unwrap_or(AiWorkloadClass::Unknown)
        } else {
            AiWorkloadClass::Unknown
        };

        self.game_active = process_sample.game_active;
        self.real_idle = real_idle;
        if cpu_load_known {
            self.load_percent = load;
        }
        self.cpu_load_known = cpu_load_known;
        self.workload = workload;

        let config = load_config().sanitize();
        let power_managed = config.enabled && config.power_plan_enabled;
        self.current_config = Some(config);
        if !power_managed {
            let now = DotNetDateTime::utc_now();
            if self.native.power_wall_clock_due(
                now.ticks(),
                self.last_disabled_restore_utc.ticks(),
                STATUS_RETRY_TICKS,
                self.was_power_managed,
            )? {
                restore_all(&self.native, cancellation)?;
                self.last_disabled_restore_utc = now;
            }
            self.was_power_managed = false;
            self.power_state = PowerModeState::default();
            self.mode = RuntimeMode::Unknown;
            self.last_apply_stamp = 0;
            self.last_mode_transition_utc = DotNetDateTime::MIN_VALUE;
            self.last_mode_transition_stamp = 0;
            self.last_idle_exit_utc = DotNetDateTime::MIN_VALUE;
            self.last_base_heal_stamp = 0;
        } else {
            self.was_power_managed = true;
            self.last_disabled_restore_utc = DotNetDateTime::MIN_VALUE;
        }
        if !cpu_load_known {
            return Ok(());
        }

        let desired = if power_managed {
            self.choose_mode(
                load,
                raw_load,
                real_idle,
                user_input_idle,
                process_sample.game_active,
                ai_smart_enabled,
                ai_decision,
                telemetry.package_power_w,
                telemetry.effective_clock_mhz,
                workload,
            )?
        } else {
            RuntimeMode::Unknown
        };
        let now_stamp = qpc_now()?;
        // QPC frekvence se brala jednou v `new()` a `unwrap_or(0)` z dočasného
        // selhání udělal trvalý stav: `power_refresh_due` s frekvencí 0 vrací
        // legální „ne“, takže 30s ověřování ani samooprava základu by už nikdy
        // neběhly a bez jediné logovací řádky. QPC právě odpověděl, tedy
        // frekvenci zkusíme znovu; při dalším selhání chybu hlásíme najevo.
        if self.frequency == 0 {
            self.frequency = qpc_frequency()?;
        }
        let verify_due = self.native.power_refresh_due(
            self.last_apply_stamp,
            now_stamp,
            self.frequency,
            REFRESH_INTERVAL_TICKS,
        )?;
        let plan = active_spanky_scheme(&self.native)?;
        let active_plan = if power_managed { plan.as_ref() } else { None };
        let tuner_plan_active = active_plan.is_some();
        let mut actual_tuner_epp = -1;
        let tuner_epp_known = if let Some(active_guid) = active_plan {
            read_ac_setting(&self.native, active_guid, EPP_SETTING)?.is_some_and(|value| {
                actual_tuner_epp = value;
                true
            })
        } else {
            false
        };
        let stable_balanced = self.epp_tuner.stable_balanced_window(
            desired == RuntimeMode::Balanced,
            self.mode == RuntimeMode::Balanced,
            self.last_mode_transition_stamp,
            now_stamp,
            self.frequency,
        );
        let learned_epp = self.epp_tuner.tick(
            tuner_plan_active && ai_smart_enabled && smoothness_allows_experiment,
            desired == RuntimeMode::Balanced,
            process_sample.game_active,
            real_idle,
            load,
            telemetry.celsius,
            plan.as_ref().map(ToString::to_string).as_deref(),
            actual_tuner_epp,
            stable_balanced,
            cancellation,
        );
        let adaptive_transition = desired == RuntimeMode::Balanced
            && tuner_plan_active
            && actual_tuner_epp != learned_epp;
        // Režimové náběhové cíle se počítají jednou za tick a používají je obě
        // cesty – mutace při přepnutí režimu i self-heal – aby léčil tutéž
        // cílovou hodnotu a nebojoval s právě přepnutým režimem.
        let ramp = self.profile.ramp_targets(desired);
        let transition = self.apply_transition(&TransitionInput {
            plan: active_plan,
            desired,
            verify_due,
            adaptive_transition,
            learned_epp,
            actual_epp: actual_tuner_epp,
            epp_known: tuner_epp_known,
            game_active: process_sample.game_active,
            load,
            raw_load,
            ramp: &ramp,
            now_stamp,
            cancellation,
        })?;
        let mut scheme_may_have_changed = transition.scheme_may_have_changed;
        if self.heal_base_settings(active_plan, &ramp, now_stamp, cancellation)? {
            scheme_may_have_changed = true;
        }
        let status = self.build_status(&StatusInput {
            telemetry,
            load,
            process_sample: &process_sample,
            real_idle,
            workload,
            power_managed,
            epp_known: tuner_epp_known,
            actual_epp: actual_tuner_epp,
            boost_known: transition.boost_known,
            boost: transition.boost,
            scheme_may_have_changed,
            plan: plan.as_ref(),
        })?;
        self.maybe_write_status(&status)?;

        self.record_tick_log(&TickLogInput {
            telemetry,
            fan_rpms,
            auto65_enabled,
            load,
            raw_load,
            real_idle,
            workload,
            observed_workload,
        })?;
        Ok(())
    }
}

#[cfg(test)]
mod tests;
