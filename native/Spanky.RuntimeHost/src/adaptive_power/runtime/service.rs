use super::metrics::*;
use super::*;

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

    pub(super) fn user_input_idle(&self) -> bool {
        let Some(last_input) = self.native.read_last_input_tick().ok().flatten() else {
            return false;
        };
        // SAFETY: GetTickCount je čistý dotaz bez argumentů.
        let now = unsafe { GetTickCount() };
        self.native
            .input_idle_confirmed(now, last_input, 60_000.0)
            .unwrap_or(false)
    }

    pub(super) fn sample_process_load(
        &mut self,
        foreground_pid: i32,
        now: DotNetDateTime,
        cancellation: &CancellationToken,
    ) -> io::Result<ProcessSample> {
        let Some(sampler) = self.sampler.as_mut() else {
            return Ok(ProcessSample::default());
        };
        let metric_due = self.last_sample_metric_utc == DotNetDateTime::MIN_VALUE
            || now < self.last_sample_metric_utc
            || now.ticks() - self.last_sample_metric_utc.ticks() >= SAMPLE_METRIC_INTERVAL_TICKS;
        let started = Instant::now();
        let sample = sampler.sample(foreground_pid, cancellation)?;
        self.last_process_sample_utc = sampler.last_process_sample_utc();
        self.sample_metrics.add(&sample, started.elapsed());
        if metric_due {
            self.last_sample_metric_utc = now;
            self.sampler_summary = self.sample_metrics.take_summary(
                self.last_process_sample_utc != DotNetDateTime::MIN_VALUE,
                sample.representative_coverage,
            );
        }
        Ok(sample)
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "Argumenty odpovídají PowerModeInput politice."
    )]
    pub(super) fn choose_mode(
        &mut self,
        load: f64,
        raw_load: f64,
        real_idle: bool,
        user_input_idle: bool,
        game_active: bool,
        ai_smart_enabled: bool,
        ai_decision: &AiSmartRuntimeDecision,
        package_power_w: Option<f64>,
        clock_mhz: Option<f64>,
        workload: AiWorkloadClass,
    ) -> io::Result<RuntimeMode> {
        let now = DotNetDateTime::utc_now();
        let input = PowerModeInput {
            load,
            raw_load,
            package_power: package_power_w.unwrap_or(0.0),
            clock: clock_mhz.unwrap_or(f64::NAN),
            predicted_temperature: ai_decision.predicted_temp_10s,
            confidence: ai_decision.confidence,
            anomaly: ai_decision.anomaly_score,
            last_idle_exit_ticks: self.last_idle_exit_utc.ticks(),
            last_transition_ticks: self.last_mode_transition_utc.ticks(),
            now_ticks: now.ticks(),
            workload: workload.ordinal(),
            mode: self.mode.ordinal(),
            game_active: u8::from(game_active),
            real_idle: u8::from(real_idle),
            user_input_idle: u8::from(user_input_idle),
            smart_enabled: u8::from(ai_smart_enabled),
            prefer_idle: u8::from(ai_decision.prefer_idle),
            package_power_present: u8::from(package_power_w.is_some()),
            last_idle_exit_kind: u8::from(self.last_idle_exit_utc != DotNetDateTime::MIN_VALUE),
            last_transition_kind: u8::from(
                self.last_mode_transition_utc != DotNetDateTime::MIN_VALUE,
            ),
            now_kind: 1,
        };
        let mode = self
            .native
            .choose_power_mode(&input, &mut self.power_state)?;
        RuntimeMode::from_ordinal(mode)
            .ok_or_else(|| io::Error::new(io::ErrorKind::InvalidData, "Neplatný power režim"))
    }

    pub(super) fn maybe_write_status(
        &mut self,
        status: &AdaptivePowerRuntimeStatus,
    ) -> io::Result<()> {
        let key = StatusCriticalKey::from_status(status);
        let now = DotNetDateTime::utc_now();
        let changed = self
            .last_critical_status_key
            .as_ref()
            .is_none_or(|previous| previous != &key);
        if !self.native.power_status_write_due(
            changed,
            self.last_status_write_utc.ticks(),
            now.ticks(),
        )? {
            return Ok(());
        }
        if !self.native.power_wall_clock_due(
            now.ticks(),
            self.last_status_failure_utc.ticks(),
            STATUS_RETRY_TICKS,
            false,
        )? {
            return Ok(());
        }
        let bytes = serde_json::to_vec(status)
            .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))?;
        if let Err(error) =
            atomic_file::write_bytes_atomic(&paths::adaptive_power_runtime_path(), &bytes)
        {
            self.last_status_failure_utc = now;
            if self.native.power_wall_clock_due(
                now.ticks(),
                self.last_status_error_log_utc.ticks(),
                STATUS_ERROR_LOG_TICKS,
                false,
            )? {
                self.last_status_error_log_utc = now;
                logging::error(
                    "power",
                    "Adaptive runtime status write failed",
                    Some(&error),
                );
            }
            return Ok(());
        }
        self.last_status_write_utc = now;
        self.last_status_failure_utc = DotNetDateTime::MIN_VALUE;
        self.last_critical_status_key = Some(key);
        Ok(())
    }
}
