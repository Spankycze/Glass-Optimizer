use super::foreground::*;
use super::metrics::*;
use super::*;

mod phases;
mod phases_epp;

impl AdaptivePowerRuntimeService {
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
        let Some(process_sample) = self.tick_process_sample(reuse, foreground, snapshot_now, cancellation)? else { return Ok(()); };
        self.cached_process_sample = process_sample.clone();

        let (cpu_load_known, raw_load, load, workload, real_idle, observed_workload) = self.tick_load_and_workload(telemetry, user_input_idle, had_process_baseline, reuse, &process_sample, previous_cpu_load_known)?;

        let power_managed = self.tick_power_gate(cancellation)?;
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
        let (now_stamp, verify_due, plan, _tuner_plan_active, actual_tuner_epp, tuner_epp_known, _stable_balanced, learned_epp, adaptive_transition) = self.tick_epp_tuner(telemetry, ai_smart_enabled, smoothness_allows_experiment, cancellation, &process_sample, load, real_idle, power_managed, desired)?;
        let active_plan = if power_managed { plan.as_ref() } else { None };
        let (scheme_may_have_changed, transition_boost_known, transition_boost) = self.tick_transition_and_heal(cancellation, &process_sample, raw_load, load, desired, now_stamp, verify_due, active_plan, actual_tuner_epp, tuner_epp_known, learned_epp, adaptive_transition)?;

        let (status_guid, current_epp, current_boost) = self.tick_status_reads(plan, actual_tuner_epp, tuner_epp_known, scheme_may_have_changed, transition_boost_known, transition_boost)?;

        let mode_text = if !power_managed {
            "Observation (AI off)"
        } else if status_guid.is_none() {
            "Observation (no Spanky plan)"
        } else if self.mode == RuntimeMode::Unknown {
            "Observation (EPP unverified)"
        } else {
            self.mode.name()
        };
        let status = AdaptivePowerRuntimeStatus {
            updated_utc: DotNetDateTime::utc_now(),
            mode: mode_text.to_owned(),
            load_percent: round_to(load, 1),
            blocker: self.last_blocker.clone(),
            temperature_c: telemetry.celsius,
            clock_mhz: telemetry.effective_clock_mhz,
            package_power_w: telemetry.package_power_w,
            real_idle,
            game_active: process_sample.game_active,
            epp: current_epp,
            boost: current_boost,
            workload: workload.name().to_owned(),
            epp_evidence: self.epp_tuner.status_text(),
            top_cpu_process: process_sample.top_process.clone(),
            top_cpu_process_percent: round_to(process_sample.top_percent, 2),
            foreground_process: process_sample.foreground_process.clone(),
            one_drive_cpu_percent: process_sample.one_drive.cpu(),
            dropbox_cpu_percent: process_sample.dropbox.cpu(),
            one_drive_instance_count: process_sample.one_drive.instances,
            dropbox_instance_count: process_sample.dropbox.instances,
            search_indexer_cpu_percent: process_sample.search_indexer.cpu(),
            search_protocol_host_cpu_percent: process_sample.search_protocol_host.cpu(),
            search_filter_host_cpu_percent: process_sample.search_filter_host.cpu(),
            search_indexer_instance_count: process_sample.search_indexer.instances,
            search_protocol_host_instance_count: process_sample.search_protocol_host.instances,
            search_filter_host_instance_count: process_sample.search_filter_host.instances,
            foreground_process_id: process_sample.foreground_pid,
            one_drive_process_id: process_sample.one_drive.pid().unwrap_or(0),
            dropbox_process_id: process_sample.dropbox.pid().unwrap_or(0),
            search_indexer_process_id: process_sample.search_indexer.pid().unwrap_or(0),
            search_protocol_host_process_id: process_sample.search_protocol_host.pid().unwrap_or(0),
            search_filter_host_process_id: process_sample.search_filter_host.pid().unwrap_or(0),
            one_drive_working_set_mib: process_sample.one_drive_working_set_mib,
            dropbox_working_set_mib: process_sample.dropbox_working_set_mib,
            search_indexer_working_set_mib: process_sample.search_indexer_working_set_mib,
            search_protocol_host_working_set_mib: process_sample
                .search_protocol_host_working_set_mib,
            search_filter_host_working_set_mib: process_sample.search_filter_host_working_set_mib,
            working_set_observed_utc: process_sample
                .working_set_observed_utc
                .unwrap_or(DotNetDateTime::MIN_VALUE),
            sampler_summary: self.sampler_summary.clone(),
            process_cpu_observed_utc: self.last_process_sample_utc,
            foreground_window_handle: self.last_sampled_foreground.window,
            verified_power_setting_transitions_this_session: self.verified_transitions,
            deferred_ordinary_transition_evaluations_this_session: self
                .power_state
                .deferred_transitions,
            epp_trial_opportunity_status: self.epp_tuner.opportunity_status().to_owned(),
            q_bittorrent_cpu_percent: process_sample.q_bittorrent.cpu(),
            q_bittorrent_instance_count: process_sample.q_bittorrent.instances,
            q_bittorrent_process_id: process_sample.q_bittorrent.pid().unwrap_or(0),
            q_bittorrent_working_set_mib: process_sample.q_bittorrent_working_set_mib,
        };
        self.maybe_write_status(&status)?;

        let log_now = DotNetDateTime::utc_now();
        // Obě brány dosud počítaly prostý rozdíl stěnových časů, kdežto zbytek
        // souboru používá `power_wall_clock_due`. Zadní skok hodin (korekce NTP,
        // ruční oprava data) dal záporný rozdíl a stopa ztichla po celou dobu
        // korekce; helper má pro `now < previous` větev „ihned“.
        if self.native.power_wall_clock_due(
            log_now.ticks(),
            self.last_log_utc.ticks(),
            STATUS_RETRY_TICKS,
            false,
        )? {
            logging::info(
                "hardware",
                format!(
                    "CPU_RUNTIME temp={:?}C load={load:.1}% raw={raw_load:.1}% clock={:?}MHz power={:?}W realIdle={real_idle} workload={} observed={} mode={} blocker={}",
                    telemetry.celsius,
                    telemetry.effective_clock_mhz,
                    telemetry.package_power_w,
                    workload.name(),
                    observed_workload.name(),
                    self.mode.name(),
                    self.last_blocker
                ),
            );
            self.last_log_utc = log_now;
        }
        if auto65_enabled {
            if let (Some(celsius), Some(max_fan)) = (
                telemetry.celsius.filter(|&temperature| temperature >= 68.0),
                fan_rpms
                    .and_then(|rpms| rpms.iter().copied().max())
                    .filter(|&rpm| rpm >= 1850),
            ) {
                if self.native.power_wall_clock_due(
                    log_now.ticks(),
                    self.last_cooling_limit_log_utc.ticks(),
                    2 * 60 * TICKS_PER_SECOND,
                    false,
                )? {
                    logging::info(
                        "lianli",
                        format!(
                            "AUTO65_COOLING_LIMIT temp={celsius:.1}C maxFan={max_fan}rpm cpuPerfUncapped=true"
                        ),
                    );
                    self.last_cooling_limit_log_utc = log_now;
                }
            }
        }
        Ok(())
    }
}
