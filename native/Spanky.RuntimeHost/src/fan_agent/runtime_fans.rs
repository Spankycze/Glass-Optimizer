use std::io;
use std::panic::{catch_unwind, AssertUnwindSafe};
use std::time::Instant;

use crate::ai_smart::AiSmartRuntimeDecision;
use crate::fan_curve::{
    control_mode, rpm_change_is_material, rpm_refresh_is_due, FanControlMode, AUTO65_MINIMUM_RPM,
    AUTO65_SELF_HEAL_MARGIN_RPM, MAXIMUM_RPM, MINIMUM_SAFE_RPM,
};
use crate::fan_profile::FanProfile;
use crate::lianli_hid;
use crate::logging;
use crate::telemetry::CpuTelemetrySample;
use crate::time::DotNetDateTime;
use crate::tray::FanTrayState;

use super::helpers::{
    channel_curve_points, checked_native_rpm, clip_text, error_due, log_fan_error,
    native_curve_rpm, profile_curve_points, valid_temperature,
};
use super::runtime::AgentRuntime;
use super::state::FanLoopState;
use super::HID_ERROR_INTERVAL;

impl AgentRuntime {
    pub(super) fn read_hid_rpms(
        &self,
        state: &mut FanLoopState,
        tray_state: &mut FanTrayState,
    ) -> Option<[i32; lianli_hid::PHYSICAL_FAN_CHANNELS]> {
        match lianli_hid::read_fan_rpms(&self.native) {
            Ok(rpms) => {
                state.last_hid_success_utc = Some(DotNetDateTime::utc_now());
                state.last_hid_error = None;
                if state.hid_was_faulted {
                    state.hid_was_faulted = false;
                    state.hid_error_log = None;
                    logging::info("lianli", "FAN_HID_RECOVERED");
                }
                for channel in 0..lianli_hid::PHYSICAL_FAN_CHANNELS {
                    let rpm = rpms[channel];
                    state.smoothed_rpms[channel] = if state.smoothed_rpms[channel] <= 0.0 {
                        f64::from(rpm)
                    } else {
                        state.smoothed_rpms[channel] * 0.65 + f64::from(rpm) * 0.35
                    };
                    if rpm > 100 {
                        state.seen_active_channel[channel] = true;
                        state.zero_rpm_votes[channel] = 0;
                    } else if state.seen_active_channel[channel] {
                        state.zero_rpm_votes[channel] =
                            state.zero_rpm_votes[channel].saturating_add(1);
                        if state.zero_rpm_votes[channel] >= 3 {
                            *tray_state = FanTrayState::Error;
                        }
                    }
                }
                Some(rpms)
            }
            Err(error) => {
                *tray_state = FanTrayState::Warning;
                state.last_hid_error = Some(clip_text(&error.to_string(), 512));
                state.hid_was_faulted = true;
                if error_due(
                    &mut state.hid_error_log,
                    &error.to_string(),
                    Instant::now(),
                    HID_ERROR_INTERVAL,
                ) {
                    logging::error("lianli", "Fan tray RPM read failed", Some(&error));
                }
                None
            }
        }
    }

    pub(super) fn control_fans(
        &mut self,
        profile: &FanProfile,
        telemetry: &CpuTelemetrySample,
        live_rpms: Option<[i32; lianli_hid::PHYSICAL_FAN_CHANNELS]>,
        ai_decision: &AiSmartRuntimeDecision,
        state: &mut FanLoopState,
        tray_state: &mut FanTrayState,
    ) {
        let temperature = valid_temperature(telemetry.celsius);
        let mut temperature_trend = 0.0;
        if let Some(temperature) = temperature {
            state.filtered_temp = Some(match state.filtered_temp {
                Some(previous) => previous * 0.72 + temperature * 0.28,
                None => temperature,
            });
            temperature_trend = state.previous_filtered_temp.map_or(0.0, |previous| {
                state.filtered_temp.unwrap_or(previous) - previous
            });
            state.previous_filtered_temp = state.filtered_temp;
        }

        let mode = control_mode(profile);
        let now = Instant::now();
        if state.last_control_mode != Some(mode) {
            match mode {
                FanControlMode::MotherboardPwm => {
                    match lianli_hid::set_all_motherboard_pwm(&self.native) {
                        Ok(()) => state.last_control_mode = Some(mode),
                        Err(error) => {
                            log_fan_error(
                                "Motherboard PWM apply failed",
                                &error,
                                &mut state.fan_error_log,
                            );
                            *tray_state = FanTrayState::Error;
                            return;
                        }
                    }
                }
                FanControlMode::FixedRpm => {
                    match lianli_hid::set_all_fan_rpm(&self.native, profile.target_rpm) {
                        Ok(()) => {
                            state.last_control_mode = Some(mode);
                            state.last_fixed_applied_rpm = Some(profile.target_rpm);
                            state.target_mode_rpm = profile.target_rpm;
                        }
                        Err(error) => {
                            log_fan_error(
                                "Fixed RPM apply failed",
                                &error,
                                &mut state.fan_error_log,
                            );
                            *tray_state = FanTrayState::Error;
                            return;
                        }
                    }
                }
                FanControlMode::Auto65 | FanControlMode::AutoCurve => {
                    state.last_control_mode = Some(mode);
                    state.last_applied_rpm = [-1; lianli_hid::PHYSICAL_FAN_CHANNELS];
                    state.last_apply = [None; lianli_hid::PHYSICAL_FAN_CHANNELS];
                    state.rpm_under_target_votes = 0;
                }
            }
        }

        if mode == FanControlMode::FixedRpm
            && state.last_fixed_applied_rpm != Some(profile.target_rpm)
        {
            match lianli_hid::set_all_fan_rpm(&self.native, profile.target_rpm) {
                Ok(()) => {
                    state.last_fixed_applied_rpm = Some(profile.target_rpm);
                    state.target_mode_rpm = profile.target_rpm;
                }
                Err(error) => {
                    log_fan_error(
                        "Fixed RPM profile refresh failed",
                        &error,
                        &mut state.fan_error_log,
                    );
                    *tray_state = FanTrayState::Error;
                }
            }
        }

        let Some(filtered_temperature) = state.filtered_temp else {
            if *tray_state != FanTrayState::Error {
                *tray_state = FanTrayState::Warning;
            }
            return;
        };
        let Some(raw_temperature) = temperature else {
            if *tray_state != FanTrayState::Error {
                *tray_state = FanTrayState::Warning;
            }
            return;
        };

        match mode {
            FanControlMode::MotherboardPwm | FanControlMode::FixedRpm => {}
            FanControlMode::Auto65 => self.control_auto65(
                profile,
                raw_temperature,
                filtered_temperature,
                temperature_trend,
                live_rpms,
                ai_decision,
                state,
                tray_state,
                now,
            ),
            FanControlMode::AutoCurve => {
                self.control_curves(profile, filtered_temperature, state, tray_state, now)
            }
        }
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "kontext jednoho regulačního ticku; struktura by jen přesouvala stejná pole"
    )]
    fn control_auto65(
        &self,
        profile: &FanProfile,
        raw_temperature: f64,
        filtered_temperature: f64,
        temperature_trend: f64,
        live_rpms: Option<[i32; lianli_hid::PHYSICAL_FAN_CHANNELS]>,
        ai_decision: &AiSmartRuntimeDecision,
        state: &mut FanLoopState,
        tray_state: &mut FanTrayState,
        now: Instant,
    ) {
        let base_rpm = match checked_native_rpm(
            self.native.fan_target_temperature_rpm(
                state.auto65_base_rpm,
                filtered_temperature,
                profile.cpu_temp_target_c,
                temperature_trend,
            ),
            AUTO65_MINIMUM_RPM,
            "target-temperature RPM",
        ) {
            Ok(rpm) => rpm,
            Err(error) => {
                log_fan_error(
                    "Native target-temperature policy failed",
                    &error,
                    &mut state.fan_error_log,
                );
                *tray_state = FanTrayState::Error;
                return;
            }
        };
        state.auto65_base_rpm = base_rpm;

        let requested_rpm = if profile.ai_smart_runtime_enabled {
            let adjusted = catch_unwind(AssertUnwindSafe(|| {
                self.ai_smart.adjust_auto65_target(base_rpm, ai_decision)
            }));
            match adjusted {
                Ok(rpm) if (AUTO65_MINIMUM_RPM..=MAXIMUM_RPM).contains(&rpm) => rpm,
                Ok(_) => {
                    log_fan_error(
                        "Native AI target adjustment returned invalid RPM",
                        &io::Error::new(
                            io::ErrorKind::InvalidData,
                            "AI target adjustment RPM is outside the safe range",
                        ),
                        &mut state.fan_error_log,
                    );
                    base_rpm
                }
                Err(payload) => {
                    // Deduplikace `log_fan_error` jde za textem chyby, proto musí
                    // důvod paniky sedět v ní – jinak druhá, jiná panika vypadá
                    // jako opakovaná ta první a zmizí.
                    let detail = io::Error::other(format!(
                        "AI target adjustment panicked: {}",
                        logging::panic_detail_boxed(&payload)
                    ));
                    log_fan_error(
                        "Native AI target adjustment panicked",
                        &detail,
                        &mut state.fan_error_log,
                    );
                    base_rpm
                }
            }
        } else {
            base_rpm
        };

        let mut target_rpm = requested_rpm;
        if profile.ai_smart_runtime_enabled {
            let stabilized = self.native.ai_fan_target(
                state.last_applied_rpm[0],
                requested_rpm,
                raw_temperature,
                ai_decision.predicted_temp_10s,
                ai_decision.anomaly_score,
                ai_decision.confidence,
                self.adaptive_power.workload() as i32,
            );
            if (MINIMUM_SAFE_RPM..=MAXIMUM_RPM).contains(&stabilized) {
                target_rpm = stabilized;
            } else {
                log_fan_error(
                    "Native AI fan stabilization returned invalid RPM",
                    &io::Error::new(
                        io::ErrorKind::InvalidData,
                        "AI fan stabilization RPM is outside the safe range",
                    ),
                    &mut state.fan_error_log,
                );
            }
        }
        state.target_mode_rpm = target_rpm;

        let materially_changed = rpm_change_is_material(state.last_applied_rpm[0], target_rpm);
        let stale = state.last_apply[0].is_none_or(|last| rpm_refresh_is_due(last, now));
        if materially_changed || stale {
            match lianli_hid::set_all_fan_rpm(&self.native, target_rpm) {
                Ok(()) => {
                    state.last_applied_rpm = [target_rpm; lianli_hid::PHYSICAL_FAN_CHANNELS];
                    state.last_apply = [Some(now); lianli_hid::PHYSICAL_FAN_CHANNELS];
                    state.fan_error_log = None;
                }
                Err(error) => {
                    log_fan_error(
                        "CPU target temperature fan control failed",
                        &error,
                        &mut state.fan_error_log,
                    );
                    *tray_state = FanTrayState::Error;
                }
            }
        }

        let Some(rpms) = live_rpms else {
            state.rpm_under_target_votes = 0;
            return;
        };
        let average = match self.native.ai_fan_average_active(&rpms) {
            Ok(average) if average.is_finite() && average >= 0.0 => average,
            Ok(_) => {
                log_fan_error(
                    "Native fan readback average is invalid",
                    &io::Error::new(io::ErrorKind::InvalidData, "Invalid native fan average"),
                    &mut state.fan_error_log,
                );
                state.rpm_under_target_votes = 0;
                return;
            }
            Err(error) => {
                log_fan_error(
                    "Native fan readback average failed",
                    &error,
                    &mut state.fan_error_log,
                );
                state.rpm_under_target_votes = 0;
                return;
            }
        };
        if average < f64::from(target_rpm - AUTO65_SELF_HEAL_MARGIN_RPM) {
            state.rpm_under_target_votes = state.rpm_under_target_votes.saturating_add(1);
        } else {
            state.rpm_under_target_votes = 0;
        }
        if state.rpm_under_target_votes >= 3 {
            match lianli_hid::set_all_fan_rpm(&self.native, target_rpm) {
                Ok(()) => {
                    state.rpm_under_target_votes = 0;
                    state.last_apply[0] = Some(now);
                    logging::info(
                        "lianli",
                        format!("AUTO65_RPM_SELF_HEAL target={target_rpm} avg={average:.0}"),
                    );
                }
                Err(error) => {
                    log_fan_error(
                        "AUTO65 RPM self-heal failed",
                        &error,
                        &mut state.fan_error_log,
                    );
                    *tray_state = FanTrayState::Error;
                }
            }
        }
    }

    fn control_curves(
        &self,
        profile: &FanProfile,
        temperature: f64,
        state: &mut FanLoopState,
        tray_state: &mut FanTrayState,
        now: Instant,
    ) {
        for channel in 0..lianli_hid::PHYSICAL_FAN_CHANNELS {
            let channel_enabled = profile
                .channel_curve_enabled
                .get(channel)
                .copied()
                .unwrap_or(false);
            if !profile.auto_curve_enabled && !channel_enabled {
                continue;
            }
            let curve = if channel_enabled {
                channel_curve_points(profile, channel)
            } else {
                profile_curve_points(profile)
            };
            let rpm = match checked_native_rpm(
                native_curve_rpm(&self.native, &curve, temperature),
                MINIMUM_SAFE_RPM,
                "fan curve RPM",
            ) {
                Ok(rpm) => rpm,
                Err(error) => {
                    log_fan_error(
                        &format!("Native fan curve failed channel={}", channel + 1),
                        &error,
                        &mut state.fan_error_log,
                    );
                    *tray_state = FanTrayState::Error;
                    continue;
                }
            };
            let materially_changed = rpm_change_is_material(state.last_applied_rpm[channel], rpm);
            let stale = state.last_apply[channel].is_none_or(|last| rpm_refresh_is_due(last, now));
            if !materially_changed && !stale {
                continue;
            }
            let calibrated_max = profile
                .channel_max_rpms
                .get(channel)
                .copied()
                .unwrap_or(MAXIMUM_RPM);
            match lianli_hid::set_fan_rpm(&self.native, channel as i32, rpm, calibrated_max) {
                Ok(()) => {
                    state.last_applied_rpm[channel] = rpm;
                    state.last_apply[channel] = Some(now);
                    state.fan_error_log = None;
                }
                Err(error) => {
                    log_fan_error(
                        &format!("Fan curve apply failed channel={}", channel + 1),
                        &error,
                        &mut state.fan_error_log,
                    );
                    *tray_state = FanTrayState::Error;
                }
            }
        }
    }
}
