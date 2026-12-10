use super::*;

impl AdaptivePowerRuntimeService {


    pub(super) fn tick_process_sample(&mut self, reuse: bool, foreground: ForegroundIdentity, snapshot_now: DotNetDateTime, cancellation: &CancellationToken) -> io::Result<Option<ProcessSample>> {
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
                return Ok(None);
            }
            self.last_sampled_foreground = foreground;
            sample
        };
        Ok(Some(process_sample))
    }

    pub(super) fn tick_load_and_workload(&mut self, telemetry: &CpuTelemetrySample, user_input_idle: bool, had_process_baseline: bool, reuse: bool, process_sample: &ProcessSample, previous_cpu_load_known: bool) -> io::Result<(bool, f64, f64, AiWorkloadClass, bool, AiWorkloadClass)> {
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
        Ok((cpu_load_known, raw_load, load, workload, real_idle, observed_workload))
    }

    pub(super) fn tick_power_gate(&mut self, cancellation: &CancellationToken) -> io::Result<bool> {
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
        Ok(power_managed)
    }
}

