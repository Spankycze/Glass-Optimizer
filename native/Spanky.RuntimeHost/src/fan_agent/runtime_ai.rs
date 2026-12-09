use super::helpers::*;
use super::runtime::*;
use super::state::*;
use super::*;
use crate::ai_system_types::AiSystemRuntimeConfig;
use crate::smoothness::AiSystemSmoothnessHealth;

impl AgentRuntime {
    pub(super) fn tick_ai_smart(
        &mut self,
        profile: &FanProfile,
        telemetry: &CpuTelemetrySample,
        live_rpms: Option<[i32; lianli_hid::PHYSICAL_FAN_CHANNELS]>,
        target_mode_rpm: i32,
        previous: &AiSmartRuntimeDecision,
        error_log: &mut ErrorLog,
    ) -> AiSmartRuntimeDecision {
        let game_active = self.adaptive_power.game_active();
        let real_idle = self.adaptive_power.real_idle();
        let cpu_load_known = self.adaptive_power.cpu_load_known();
        let load_percent = if cpu_load_known {
            self.adaptive_power.load_percent()
        } else {
            f64::NAN
        };
        let workload = self.adaptive_power.workload();
        let adaptive = &self.adaptive_power;
        let ai_smart = &mut self.ai_smart;
        let result = catch_unwind(AssertUnwindSafe(|| {
            ai_smart.tick(
                profile.ai_smart_runtime_enabled,
                telemetry,
                live_rpms,
                target_mode_rpm,
                live_rpms.is_some(),
                game_active,
                real_idle,
                load_percent,
                adaptive.blocker(),
                workload,
            )
        }));
        match result {
            Ok(decision) => decision,
            Err(payload) => {
                let detail = logging::panic_detail_boxed(&payload);
                if error_due(
                    error_log,
                    &format!("AiSmartRuntimeService::tick panicked: {detail}"),
                    Instant::now(),
                    AI_ERROR_INTERVAL,
                ) {
                    logging::error(
                        "ai-system",
                        format!("AI Smart runtime tick panicked: {detail}"),
                        None,
                    );
                }
                previous.clone()
            }
        }
    }

    pub(super) fn tick_adaptive_power(
        &mut self,
        profile: &FanProfile,
        telemetry: &CpuTelemetrySample,
        live_rpms: Option<[i32; lianli_hid::PHYSICAL_FAN_CHANNELS]>,
        ai_decision: &AiSmartRuntimeDecision,
        cancellation: &CancellationToken,
        error_log: &mut ErrorLog,
    ) {
        let ai_only = self.ai_only;
        let smoothness_allows_experiment = self.smoothness.allows_background_experiment();
        let adaptive = &mut self.adaptive_power;
        let result = catch_unwind(AssertUnwindSafe(|| {
            adaptive.tick(
                telemetry,
                if ai_only { None } else { live_rpms },
                profile.cpu_temp_target_enabled,
                profile.ai_smart_runtime_enabled,
                smoothness_allows_experiment,
                ai_decision,
                cancellation,
            )
        }));
        match result {
            Ok(Ok(())) => {}
            Ok(Err(error)) => {
                if error_due(
                    error_log,
                    &error.to_string(),
                    Instant::now(),
                    POWER_ERROR_INTERVAL,
                ) {
                    logging::error("power", "Adaptive runtime power tick failed", Some(&error));
                }
            }
            Err(payload) => {
                let detail = logging::panic_detail_boxed(&payload);
                if error_due(
                    error_log,
                    &format!("AdaptivePowerRuntimeService::tick panicked: {detail}"),
                    Instant::now(),
                    POWER_ERROR_INTERVAL,
                ) {
                    logging::error(
                        "power",
                        format!("Adaptive runtime power tick panicked: {detail}"),
                        None,
                    );
                }
            }
        }
    }

    pub(super) fn update_ai_guards_and_submit(&mut self, state: &mut FanLoopState) {
        let load_percent = known_load_percent(&self.adaptive_power);
        let game_active = self.adaptive_power.game_active();

        let smoothness_allows_experiment = {
            let error_log = &mut state.ai_error_log;
            sample_smoothness(&mut self.smoothness, load_percent, game_active, error_log);
            gate_or_false("AI smoothness experiment gate panicked", error_log, || {
                self.smoothness.allows_background_experiment()
            })
        };

        let config = self.adaptive_power.current_config();
        let scheduler_enabled = self_optimization_enabled(config.as_ref());
        let scheduler_allows_priority_trial = {
            let error_log = &mut state.ai_error_log;
            queue_scheduler_evidence(
                &self.scheduler_evidence,
                scheduler_enabled,
                load_percent,
                game_active,
                error_log,
            );
            gate_or_false(
                "AI scheduler priority trial gate panicked",
                error_log,
                || self.scheduler_evidence.allows_new_priority_trial(),
            )
        };

        let available_ram_mib = idle_available_ram_mib(self.smoothness.current());
        let real_idle = self.adaptive_power.real_idle();
        let config_enabled = config.as_ref().map(|cfg| cfg.enabled);
        let now = Instant::now();
        if !state.ai_dispatch.should_submit(
            now,
            game_active,
            real_idle,
            smoothness_allows_experiment,
            config_enabled,
            load_percent,
        ) {
            return;
        }
        let Some(lane) = self.ai_maintenance.as_ref() else {
            return;
        };
        let input = AiSystemTickInput {
            config,
            cpu_load_percent: load_percent,
            game_active,
            real_idle,
            smoothness_allows_experiment,
            scheduler_allows_priority_trial,
            available_ram_mib,
        };
        if lane.submit(input) {
            state.ai_dispatch.record(
                now,
                game_active,
                real_idle,
                smoothness_allows_experiment,
                config_enabled,
            );
        }
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "položky odpovídají polím publikovaného health snapshotu; obal by jen duplikoval totéž"
    )]
    pub(super) fn publish_health(
        &mut self,
        profile: &FanProfile,
        telemetry: &CpuTelemetrySample,
        rpms: [i32; lianli_hid::PHYSICAL_FAN_CHANNELS],
        _tray_state: FanTrayState,
        ai: &AiSmartRuntimeDecision,
        hid_ok: bool,
        state: &mut FanLoopState,
    ) {
        let Some(publisher) = self.health_publisher.as_ref() else {
            return;
        };
        let now = Instant::now();
        if state
            .last_health_publish
            .is_some_and(|last| now.saturating_duration_since(last) < HEALTH_INTERVAL)
        {
            return;
        }

        let temperature = valid_temperature(telemetry.celsius);
        let load = if self.adaptive_power.cpu_load_known() {
            let load = self.adaptive_power.load_percent();
            if load.is_finite() && (0.0..=100.0).contains(&load) {
                (load * 10.0).round_ties_even() / 10.0
            } else {
                -1.0
            }
        } else {
            -1.0
        };
        let health = FanAgentHealth {
            updated_utc: DotNetDateTime::utc_now(),
            process_id: process::current_process_id() as i32,
            version: paths::version().to_owned(),
            healthy: hid_ok && temperature.is_some(),
            hid_ok,
            last_hid_success_utc: state.last_hid_success_utc,
            last_error: state.last_hid_error.clone(),
            cpu_temp_c: temperature,
            rpms: rpms.to_vec(),
            auto65: profile.cpu_temp_target_enabled && !profile.motherboard_pwm,
            power_mode: self.adaptive_power.mode_name().to_owned(),
            game_active: self.adaptive_power.game_active(),
            real_idle: self.adaptive_power.real_idle(),
            load_percent: load,
            package_power_w: usable_power(telemetry.package_power_w),
            effective_clock_mhz: usable_clock(telemetry.effective_clock_mhz),
            ai_enabled: ai.enabled,
            ai_mode: ai.mode.clone(),
            ai_anomaly_score: finite_or_zero(ai.anomaly_score),
            ai_confidence: finite_or_zero(ai.confidence),
            ai_predicted_temp_10s: finite_or_zero(ai.predicted_temp_10s),
            ai_prediction: ai.prediction.clone(),
            ai_learned_baseline: ai.learned_baseline.clone(),
            ai_last_action: ai.last_action.clone(),
            ai_game_phase: ai.game_phase.clone(),
        };
        if publisher.publish(health) {
            state.last_health_publish = Some(now);
        }
    }
}

/// Load percent, or NaN while the power service has no reading yet.
fn known_load_percent(adaptive: &AdaptivePowerRuntimeService) -> f64 {
    if adaptive.cpu_load_known() {
        adaptive.load_percent()
    } else {
        f64::NAN
    }
}

pub(super) fn self_optimization_enabled(config: Option<&AiSystemRuntimeConfig>) -> bool {
    config.is_some_and(|config| config.enabled && config.self_optimization_enabled)
}

/// Free RAM in MiB, only while the machine is calm and the sample is finite.
pub(super) fn idle_available_ram_mib(health: Option<&AiSystemSmoothnessHealth>) -> Option<f64> {
    let health = health?;
    if health.state != "Normal" || health.game_active {
        return None;
    }
    let value = health.free_ram_gib * 1024.0;
    value.is_finite().then_some(value)
}

fn sample_smoothness(
    smoothness: &mut AiSystemSmoothnessGuardService,
    load_percent: f64,
    game_active: bool,
    error_log: &mut ErrorLog,
) {
    if let Err(payload) = catch_unwind(AssertUnwindSafe(|| {
        smoothness.sample_if_due(load_percent, game_active)
    })) {
        smoothness.stop_sampling();
        log_ai_panic("AI smoothness sampling panicked", &payload, error_log);
    }
}

fn queue_scheduler_evidence(
    scheduler_evidence: &AiSchedulerAutoEvidenceService,
    enabled: bool,
    load_percent: f64,
    game_active: bool,
    error_log: &mut ErrorLog,
) {
    if let Err(payload) = catch_unwind(AssertUnwindSafe(|| {
        scheduler_evidence.queue_if_due(enabled, load_percent, game_active)
    })) {
        log_ai_panic("AI scheduler evidence queue panicked", &payload, error_log);
    }
}

/// Panic-guarded gate: the safe answer `false` still leaves a reason behind,
/// otherwise a panic turns into silent, permanent refusal without a trace.
pub(super) fn gate_or_false(
    what: &str,
    error_log: &mut ErrorLog,
    probe: impl FnOnce() -> bool,
) -> bool {
    match catch_unwind(AssertUnwindSafe(probe)) {
        Ok(allowed) => allowed,
        Err(payload) => {
            log_ai_panic(what, &payload, error_log);
            false
        }
    }
}
