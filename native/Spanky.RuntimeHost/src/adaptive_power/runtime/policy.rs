use std::io;

use super::AdaptivePowerRuntimeService;
use crate::adaptive_power_types::{PowerModeInput, RuntimeMode};
use crate::ai_smart::AiSmartRuntimeDecision;
use crate::native::AiWorkloadClass;
use crate::time::DotNetDateTime;

impl AdaptivePowerRuntimeService {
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
}
