use std::io;
use std::sync::mpsc;
use std::time::Instant;

use crate::ai_smart::AiSmartRuntimeDecision;
use crate::cancel::CancellationToken;
use crate::fan_curve::{FanControlMode, AUTO65_MINIMUM_RPM};
use crate::fan_profile::FanProfile;
use crate::lianli_hid;
use crate::logging;
use crate::paths;
use crate::tray::{self, FanTrayState, TrayCommand, TrayHandle, TrayUpdate};

use super::helpers::{error_due, load_profile, valid_temperature};
use super::runtime::AgentRuntime;
use super::state::FanLoopState;
use super::{TrayLoopAction, TOOLTIP_INTERVAL, TRAY_RETRY};

impl AgentRuntime {
    pub(super) fn try_start_tray(&mut self) -> bool {
        if self.tray.is_some() {
            return true;
        }
        self.tray_commands = None;
        let (sender, receiver) = mpsc::channel();
        match TrayHandle::start(sender) {
            Ok(handle) => {
                self.tray = Some(handle);
                self.tray_commands = Some(receiver);
                true
            }
            Err(error) => {
                if error_due(
                    &mut self.tray_error_log,
                    &error.to_string(),
                    Instant::now(),
                    TRAY_RETRY,
                ) {
                    logging::error("lianli", "Fan tray icon startup failed", Some(&error));
                }
                false
            }
        }
    }

    pub(super) fn ensure_tray(&mut self, state: &mut FanLoopState) {
        if self.ai_only || self.tray.is_some() {
            return;
        }
        let now = Instant::now();
        if self.next_tray_retry.is_some_and(|retry| now < retry) {
            return;
        }
        if self.try_start_tray() {
            state.last_tooltip_update = None;
            state.last_tooltip_state = None;
            self.next_tray_retry = None;
            logging::info("lianli", "FAN_TRAY_RECOVERED");
        } else {
            self.next_tray_retry = Some(now + TRAY_RETRY);
        }
    }

    fn drop_tray(&mut self) {
        self.tray_commands = None;
        if let Some(tray) = self.tray.take() {
            if let Err(error) = tray.shutdown() {
                logging::error(
                    "lianli",
                    "Fan tray shutdown after failure failed",
                    Some(&error),
                );
            }
        }
    }

    pub(super) fn process_tray_commands(
        &mut self,
        cancellation: &CancellationToken,
        state: &mut FanLoopState,
    ) -> TrayLoopAction {
        loop {
            let command = {
                let Some(receiver) = self.tray_commands.as_ref() else {
                    return TrayLoopAction::Continue;
                };
                match receiver.try_recv() {
                    Ok(command) => command,
                    Err(mpsc::TryRecvError::Empty) => return TrayLoopAction::Continue,
                    Err(mpsc::TryRecvError::Disconnected) => {
                        self.drop_tray();
                        self.next_tray_retry = Some(Instant::now() + TRAY_RETRY);
                        return TrayLoopAction::Continue;
                    }
                }
            };

            match command {
                TrayCommand::ToggleAuto65 => {
                    if let Err(error) = self.toggle_auto65(state) {
                        logging::error("lianli", "Fan tray AUTO65 toggle failed", Some(&error));
                    }
                }
                TrayCommand::FixedRpm(rpm) => {
                    if let Err(error) = self.apply_fixed_rpm(rpm, state) {
                        logging::error(
                            "lianli",
                            format!("Fan tray fixed RPM {rpm} failed"),
                            Some(&error),
                        );
                    }
                }
                TrayCommand::OpenFans => {
                    if let Err(error) = tray::open_fans() {
                        logging::error("lianli", "Open Fans from tray failed", Some(&error));
                    }
                }
                TrayCommand::RestartAgent => return TrayLoopAction::Restart,
                TrayCommand::Exit => {
                    cancellation.cancel();
                    return TrayLoopAction::Exit;
                }
            }
        }
    }

    fn toggle_auto65(&mut self, state: &mut FanLoopState) -> io::Result<()> {
        let mut profile = load_profile();
        let enabled = !profile.cpu_temp_target_enabled;
        profile.cpu_temp_target_enabled = enabled;
        profile.cpu_temp_target_c = 65;
        profile.motherboard_pwm = false;
        profile.auto_curve_enabled = false;
        profile.channel_curve_enabled = vec![false; lianli_hid::PHYSICAL_FAN_CHANNELS];
        profile.save(paths::fan_profile_path())?;
        state.cached_profile.invalidate();

        if enabled {
            lianli_hid::set_all_fan_rpm(&self.native, AUTO65_MINIMUM_RPM)?;
            let now = Instant::now();
            state.target_mode_rpm = AUTO65_MINIMUM_RPM;
            state.auto65_base_rpm = AUTO65_MINIMUM_RPM;
            state.last_applied_rpm = [AUTO65_MINIMUM_RPM; lianli_hid::PHYSICAL_FAN_CHANNELS];
            state.last_apply = [Some(now); lianli_hid::PHYSICAL_FAN_CHANNELS];
            state.last_control_mode = Some(FanControlMode::Auto65);
            state.rpm_under_target_votes = 0;
        }
        Ok(())
    }

    fn apply_fixed_rpm(&mut self, rpm: i32, state: &mut FanLoopState) -> io::Result<()> {
        if !matches!(rpm, 700 | 1100 | 1620 | 2100) {
            return Err(io::Error::new(
                io::ErrorKind::InvalidInput,
                "Unsupported fixed fan RPM",
            ));
        }
        let mut profile = load_profile();
        profile.target_rpm = rpm;
        profile.cpu_temp_target_enabled = false;
        profile.auto_curve_enabled = false;
        profile.channel_curve_enabled = vec![false; lianli_hid::PHYSICAL_FAN_CHANNELS];
        profile.motherboard_pwm = false;
        profile.save(paths::fan_profile_path())?;
        state.cached_profile.invalidate();
        lianli_hid::set_all_fan_rpm(&self.native, rpm)?;

        let now = Instant::now();
        state.target_mode_rpm = rpm;
        state.last_applied_rpm = [rpm; lianli_hid::PHYSICAL_FAN_CHANNELS];
        state.last_apply = [Some(now); lianli_hid::PHYSICAL_FAN_CHANNELS];
        state.last_control_mode = Some(FanControlMode::FixedRpm);
        state.last_fixed_applied_rpm = Some(rpm);
        Ok(())
    }

    pub(super) fn update_tray(
        &mut self,
        profile: &FanProfile,
        cpu_temp_c: Option<f64>,
        rpms: [i32; lianli_hid::PHYSICAL_FAN_CHANNELS],
        tray_state: FanTrayState,
        ai_decision: &AiSmartRuntimeDecision,
        state: &mut FanLoopState,
    ) {
        let Some(tray_handle) = self.tray.as_ref() else {
            return;
        };
        let now = Instant::now();
        let due = state.last_tooltip_state != Some(tray_state)
            || state
                .last_tooltip_update
                .is_none_or(|last| now.saturating_duration_since(last) >= TOOLTIP_INTERVAL);
        if !due {
            return;
        }
        let game_active = self.adaptive_power.game_active();
        let update = TrayUpdate {
            profile: profile.clone(),
            cpu_temp_c: valid_temperature(cpu_temp_c),
            rpms,
            active: tray_state == FanTrayState::Ok,
            state: tray_state,
            power_mode: self.adaptive_power.mode_name().to_owned(),
            game_active,
            ai_enabled: ai_decision.enabled,
            ai_anomaly_score: ai_decision
                .enabled
                .then(|| (ai_decision.anomaly_score.round_ties_even() as i32).clamp(0, 100)),
        };
        match tray_handle.update(update) {
            Ok(()) => {
                state.last_tooltip_update = Some(now);
                state.last_tooltip_state = Some(tray_state);
            }
            Err(error) => {
                logging::error("lianli", "Fan tray update failed", Some(&error));
                self.drop_tray();
                self.next_tray_retry = Some(Instant::now() + TRAY_RETRY);
                state.last_tooltip_update = None;
                state.last_tooltip_state = None;
            }
        }
    }
}
