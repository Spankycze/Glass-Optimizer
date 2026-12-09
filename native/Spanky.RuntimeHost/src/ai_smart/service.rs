use super::baseline::*;
use super::datetime::*;
use super::model::*;
use super::prediction::*;
use super::*;

impl AiSmartRuntimeService {
    /// Načte a sanitizuje model; při nesprávném nebo nedostupném JSON použije prázdný model.
    pub fn new(native: Arc<NativeCore>) -> Self {
        let model = load_model(&native);
        Self {
            native,
            model,
            model_generation: 0,
            global_baseline_generation: None,
            global_baseline_cache: None,
            baseline_label_cache: None,
            last_persist_utc: SmartDateTime::MIN_VALUE,
            last_persist_failure_utc: SmartDateTime::MIN_VALUE,
            last_model_sample_utc: SmartDateTime::MIN_VALUE,
            last_model_sample_workload: AiWorkloadClass::Unknown,
            model_dirty: false,
            previous_temp: None,
            previous_temp_utc: SmartDateTime::MIN_VALUE,
            smoothed_trend: 0.0,
            smoothed_anomaly: 0.0,
            high_anomaly_votes: 0,
            last_anomaly_evidence_utc: SmartDateTime::MIN_VALUE,
            last_confidence_workload: AiWorkloadClass::Unknown,
            workload_stable_samples: 0,
            last_confidence_sample_utc: SmartDateTime::MIN_VALUE,
            last_action: ActionCode(0),
            last_action_utc: SmartDateTime::MIN_VALUE,
            last_action_log_utc: SmartDateTime::MIN_VALUE,
            last_logged_action: String::new(),
            numbers: CurrentCultureNumbers::new(),
        }
    }

    /// Zpracuje jednu sériovou vzorku a vrátí kompletní rozhodnutí pro FanAgent.
    #[expect(
        clippy::too_many_arguments,
        reason = "Signatura odpovídá sériovému ticku C# AiSmartRuntimeService."
    )]
    pub fn tick(
        &mut self,
        enabled: bool,
        telemetry: &CpuTelemetrySample,
        live_rpms: Option<[i32; 4]>,
        target_mode_rpm: i32,
        hid_ok: bool,
        game_active: bool,
        real_idle: bool,
        load_percent: f64,
        blocker: &str,
        workload: AiWorkloadClass,
    ) -> AiSmartRuntimeDecision {
        let now = SmartDateTime::utc_now();
        let baseline = if enabled {
            self.resolve_baseline(workload, now)
        } else {
            SmartBaseline::default()
        };
        let mut state = SmartState {
            previous_temp: self.previous_temp.unwrap_or_default(),
            previous_present: i32::from(self.previous_temp.is_some()),
            previous_ticks: self.previous_temp_utc.ticks(),
            previous_kind: self.previous_temp_utc.kind_code(),
            trend: self.smoothed_trend,
            anomaly: self.smoothed_anomaly,
            anomaly_votes: self.high_anomaly_votes,
            anomaly_ticks: self.last_anomaly_evidence_utc.ticks(),
            anomaly_kind: self.last_anomaly_evidence_utc.kind_code(),
            confidence_workload: self.last_confidence_workload as i32,
            stable_samples: self.workload_stable_samples,
            confidence_ticks: self.last_confidence_sample_utc.ticks(),
            confidence_kind: self.last_confidence_sample_utc.kind_code(),
            ..SmartState::default()
        };
        let rpm_values: &[i32] = live_rpms.as_ref().map_or(&[], |values| values.as_slice());
        let average_rpm = if enabled {
            self.native.smart_average_rpm(rpm_values)
        } else {
            0.0
        };
        let mut input = SmartInput {
            baseline,
            now: now.ticks(),
            last_model_ticks: self.last_model_sample_utc.ticks(),
            last_model_workload: self.last_model_sample_workload as i32,
            temp: telemetry.celsius.unwrap_or(f64::NAN),
            power: telemetry.package_power_w.unwrap_or(f64::NAN),
            clock: telemetry.effective_clock_mhz.unwrap_or(f64::NAN),
            load: load_percent,
            rpm: average_rpm,
            target: target_mode_rpm,
            workload: workload as i32,
            enabled: i32::from(enabled),
            hid: i32::from(hid_ok),
            game: i32::from(game_active),
            idle: i32::from(real_idle),
            ..SmartInput::default()
        };
        let Some(result) = native_or_none(
            self.native
                .smart_tick(&mut state, &mut input, Some(blocker)),
            "Smart tick",
        ) else {
            return self.degraded_decision(workload, now);
        };
        self.absorb_state(state);
        let game_phase = phase_text(result.phase);

        if !enabled {
            self.persist_model_if_due(workload, now, true);
            return AiSmartRuntimeDecision {
                enabled: false,
                mode: "OFF".to_owned(),
                game_phase: game_phase.to_owned(),
                anomaly_score: 0.0,
                confidence: 0.0,
                predicted_temp_10s: result.predicted,
                prediction: "AI Smart Runtime je vypnutý.".to_owned(),
                learned_baseline: self.baseline_text(workload, now),
                last_action: self.last_action.text().to_owned(),
                fan_rpm_bias: 0,
                prefer_performance: false,
                prefer_idle: false,
            };
        }

        if result.learn != 0 {
            self.update_model(&result, input.rpm, workload, now);
        }
        let prediction = build_prediction(&self.native, &result, game_phase, &self.numbers);
        self.maybe_set_action(
            result.anomaly,
            result.bias,
            hid_ok,
            result.temperature_available != 0,
            input.rpm,
            target_mode_rpm,
            result.phase,
            now,
        );
        self.persist_model_if_due(workload, now, false);

        AiSmartRuntimeDecision {
            enabled: true,
            mode: mode_text(result.mode).to_owned(),
            game_phase: game_phase.to_owned(),
            anomaly_score: result.rounded_anomaly,
            confidence: result.rounded_confidence,
            predicted_temp_10s: result.rounded_predicted,
            prediction,
            learned_baseline: self.baseline_text(workload, now),
            last_action: self.last_action.text().to_owned(),
            fan_rpm_bias: result.bias,
            prefer_performance: result.performance != 0,
            prefer_idle: result.idle != 0,
        }
    }

    /// Rozhodnutí pro tick, ve kterém NativeCore vrací verdikt mimo ABI: drží
    /// naposledy známý stav a navenek se chová jako vypnutá vrstva, tedy žádná
    /// změna režimu ani biasu.
    pub(super) fn degraded_decision(
        &mut self,
        workload: AiWorkloadClass,
        now: SmartDateTime,
    ) -> AiSmartRuntimeDecision {
        AiSmartRuntimeDecision {
            enabled: false,
            mode: "OFF".to_owned(),
            game_phase: "None".to_owned(),
            anomaly_score: 0.0,
            confidence: 0.0,
            predicted_temp_10s: 0.0,
            prediction: "Rozhodnutí AI Smart není k dispozici.".to_owned(),
            learned_baseline: self.baseline_text(workload, now),
            last_action: self.last_action.text().to_owned(),
            fan_rpm_bias: 0,
            prefer_performance: false,
            prefer_idle: false,
        }
    }

    /// Aplikuje bias a bezpečnostní strop přes stejný NativeCore export jako C#.
    pub fn adjust_auto65_target(&self, base_rpm: i32, decision: &AiSmartRuntimeDecision) -> i32 {
        self.native.smart_adjust_target(
            base_rpm,
            decision.enabled,
            decision.fan_rpm_bias,
            decision.anomaly_score,
            MAXIMUM_RPM,
        )
    }

    pub(super) fn absorb_state(&mut self, state: SmartState) {
        self.previous_temp = (state.previous_present != 0).then_some(state.previous_temp);
        self.previous_temp_utc = SmartDateTime::from_abi(state.previous_ticks, state.previous_kind);
        self.smoothed_trend = state.trend;
        self.smoothed_anomaly = state.anomaly;
        self.high_anomaly_votes = state.anomaly_votes;
        self.last_anomaly_evidence_utc =
            SmartDateTime::from_abi(state.anomaly_ticks, state.anomaly_kind);
        self.last_confidence_workload = AiWorkloadClass::from_code(state.confidence_workload);
        self.workload_stable_samples = state.stable_samples;
        self.last_confidence_sample_utc =
            SmartDateTime::from_abi(state.confidence_ticks, state.confidence_kind);
    }

    pub(super) fn baseline_eligible(&self, samples: i32, updated: i64, now: SmartDateTime) -> bool {
        native_or_none(
            self.native
                .smart_baseline_eligible(samples, updated, now.ticks()),
            "Smart baseline eligibility",
        )
        .unwrap_or(false)
    }

    pub(super) fn workload_baseline_fresh(
        &self,
        baseline: AiSmartWorkloadBaseline,
        now: SmartDateTime,
    ) -> bool {
        self.baseline_eligible(baseline.samples.max(20), baseline.updated_utc.ticks(), now)
    }

    pub(super) fn resolve_baseline(
        &mut self,
        workload: AiWorkloadClass,
        now: SmartDateTime,
    ) -> SmartBaseline {
        if workload != AiWorkloadClass::Unknown {
            let specialized = self.model.workloads.as_ref().and_then(|workloads| {
                workloads.get(workload).and_then(|baseline| {
                    self.baseline_eligible(baseline.samples, baseline.updated_utc.ticks(), now)
                        .then_some(baseline.to_abi())
                })
            });
            if let Some(baseline) = specialized {
                return baseline;
            }
        }

        if self.global_baseline_generation != Some(self.model_generation) {
            self.global_baseline_cache = Some(self.model.global_baseline());
            self.global_baseline_generation = Some(self.model_generation);
        }
        self.global_baseline_cache
            .unwrap_or_else(|| self.model.global_baseline())
    }

    pub(super) fn baseline_text(
        &mut self,
        workload: AiWorkloadClass,
        now: SmartDateTime,
    ) -> String {
        let (baseline, source) = if workload != AiWorkloadClass::Unknown {
            match self.model.workloads.as_ref().and_then(|workloads| {
                workloads.get(workload).and_then(|baseline| {
                    self.baseline_eligible(baseline.samples, baseline.updated_utc.ticks(), now)
                        .then_some(baseline.to_abi())
                })
            }) {
                Some(baseline) => (baseline, workload.key()),
                None => (self.resolve_baseline(workload, now), "global"),
            }
        } else {
            (self.resolve_baseline(workload, now), "global")
        };

        if let Some(cache) = self
            .baseline_label_cache
            .as_ref()
            .filter(|cache| cache.source == source && smart_baseline_eq(cache.baseline, baseline))
        {
            return cache.text.clone();
        }

        let text = format!(
            "{source} n={} • {}°C • {}W • {}% • {}RPM",
            baseline.samples,
            self.numbers.format(baseline.temp, 1),
            self.numbers.format(baseline.power, 0),
            self.numbers.format(baseline.load, 0),
            self.numbers.format(baseline.rpm, 0)
        );
        self.baseline_label_cache = Some(BaselineLabelCache {
            source,
            baseline,
            text: text.clone(),
        });
        text
    }

    pub(super) fn update_model(
        &mut self,
        result: &SmartOutput,
        rpm: f64,
        workload: AiWorkloadClass,
        now: SmartDateTime,
    ) {
        let current = if workload == AiWorkloadClass::Unknown {
            None
        } else {
            self.model
                .workloads
                .as_ref()
                .and_then(|workloads| workloads.get(workload))
                .copied()
        };
        let current_present =
            current.is_some_and(|baseline| self.workload_baseline_fresh(baseline, now));
        let mut global = self.model.global_baseline();
        let mut learned =
            current.map_or_else(SmartBaseline::default, AiSmartWorkloadBaseline::to_abi);
        let sample = SmartBaseline {
            temp: result.temp,
            power: result.power,
            load: result.load,
            rpm,
            clock: result.clock,
            updated: now.ticks(),
            samples: 0,
            reserved: 0,
        };
        self.native
            .smart_model_update(&mut global, &mut learned, current_present, sample);

        self.model.samples = global.samples;
        self.model.avg_temp_c = global.temp;
        self.model.avg_power_w = global.power;
        self.model.avg_load_percent = global.load;
        self.model.avg_rpm = global.rpm;
        self.model.avg_clock_mhz = global.clock;
        self.model.updated_utc = now;
        self.last_model_sample_utc = now;
        self.last_model_sample_workload = workload;
        self.model_generation = self.model_generation.wrapping_add(1);
        self.model_dirty = true;

        if workload == AiWorkloadClass::Unknown {
            return;
        }
        let baseline = AiSmartWorkloadBaseline::from_abi(learned, now);
        self.model
            .workloads
            .get_or_insert_with(WorkloadBaselines::default)
            .insert(workload.key().to_owned(), baseline);
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "Argumenty odpovídají ABI rozhodnutí SmartAction."
    )]
    pub(super) fn maybe_set_action(
        &mut self,
        anomaly: f64,
        fan_bias: i32,
        hid_ok: bool,
        temperature_available: bool,
        avg_rpm: f64,
        target_rpm: i32,
        game_phase: i32,
        now: SmartDateTime,
    ) {
        let Some(Some(code)) = native_or_none(
            self.native.smart_action(
                anomaly,
                fan_bias,
                hid_ok,
                temperature_available,
                avg_rpm,
                target_rpm,
                game_phase,
                self.last_action.0,
                self.last_action_utc.ticks(),
                now.ticks(),
            ),
            "Smart action",
        ) else {
            return;
        };
        let action = ActionCode::from_code(code);
        self.last_action = action;
        self.last_action_utc = now;

        if native_or_none(
            self.native.smart_log_due(
                Some(action.text()),
                Some(&self.last_logged_action),
                self.last_action_log_utc.ticks(),
                now.ticks(),
            ),
            "Smart log cadence",
        )
        .unwrap_or(false)
        {
            self.last_logged_action = action.text().to_owned();
            self.last_action_log_utc = now;
            logging::info(
                "hardware",
                format!(
                    "AI_SMART action={} anomaly={} bias={}",
                    action.text(),
                    self.numbers.format(anomaly, 1),
                    self.numbers.format(f64::from(fan_bias), 0)
                ),
            );
        }
    }

    pub(super) fn persist_model_if_due(
        &mut self,
        workload: AiWorkloadClass,
        now: SmartDateTime,
        force_due: bool,
    ) {
        if !native_or_none(
            self.native.smart_persist_due(
                self.model_dirty,
                self.last_persist_failure_utc.ticks(),
                self.last_persist_utc.ticks(),
                workload as i32,
                now.ticks(),
                force_due,
            ),
            "Smart persist cadence",
        )
        .unwrap_or(false)
        {
            return;
        }

        let result = (|| -> io::Result<()> {
            let sanitized = sanitize_model(&self.native, self.model.clone(), now)?;
            self.model = sanitized;
            self.model_generation = self.model_generation.wrapping_add(1);
            let json = serde_json::to_string(&self.model).map_err(io::Error::other)?;
            write_text_atomic(&paths::ai_smart_model_path(), &json)
        })();
        match result {
            Ok(()) => {
                self.last_persist_utc = now;
                self.last_persist_failure_utc = SmartDateTime::MIN_VALUE;
                self.model_dirty = false;
            }
            Err(error) => {
                self.last_persist_failure_utc = now;
                logging::error("hardware", "AI Smart model persist failed", Some(&error));
            }
        }
    }
}
