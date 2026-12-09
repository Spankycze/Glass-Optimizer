use std::io;
use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::cancel::{CancellationToken, WaitOutcome};
use crate::fan_curve::{AUTO65_MINIMUM_RPM, MAXIMUM_RPM, MINIMUM_SAFE_RPM};
use crate::fan_profile::FanProfile;
use crate::lianli_hid;
use crate::logging;
use crate::telemetry::CpuTelemetrySample;

use super::helpers::{
    channel_curve_points, checked_native_rpm, load_profile, native_curve_rpm, profile_curve_points,
    read_telemetry, try_parse_hex, valid_temperature,
};
use super::runtime::AgentRuntime;
use super::{ErrorLog, PROFILE_APPLY_ATTEMPTS, PROFILE_APPLY_BACKOFF};

impl AgentRuntime {
    pub(super) fn apply_saved_profile(&self, cancellation: &CancellationToken) {
        let profile = load_profile();
        let mut telemetry_error_log = None;

        for attempt in 0..PROFILE_APPLY_ATTEMPTS {
            if cancellation.is_cancelled() {
                return;
            }
            let result = catch_unwind(AssertUnwindSafe(|| {
                self.apply_profile_once(&profile, &mut telemetry_error_log)
            }));
            match result {
                Ok(Ok(true)) => {
                    logging::info("lianli", "FAN_PROFILE_APPLIED");
                    return;
                }
                Ok(Ok(false)) => {
                    if cancellation.sleep(PROFILE_APPLY_BACKOFF) == WaitOutcome::Cancelled {
                        return;
                    }
                }
                Ok(Err(error)) => {
                    logging::error(
                        "lianli",
                        format!("Fan agent apply attempt {} failed", attempt + 1),
                        Some(&error),
                    );
                    if attempt + 1 < PROFILE_APPLY_ATTEMPTS
                        && cancellation.sleep(PROFILE_APPLY_BACKOFF) == WaitOutcome::Cancelled
                    {
                        return;
                    }
                }
                Err(payload) => {
                    logging::panic_report(
                        "lianli",
                        &format!("Fan agent apply attempt {} panicked", attempt + 1),
                        &payload,
                    );
                    if attempt + 1 < PROFILE_APPLY_ATTEMPTS
                        && cancellation.sleep(PROFILE_APPLY_BACKOFF) == WaitOutcome::Cancelled
                    {
                        return;
                    }
                }
            }
        }
    }

    fn apply_profile_once(
        &self,
        profile: &FanProfile,
        telemetry_error_log: &mut ErrorLog,
    ) -> io::Result<bool> {
        if !lianli_hid::detect(&self.native).present {
            return Ok(false);
        }

        let needs_temperature = !profile.motherboard_pwm
            && (profile.cpu_temp_target_enabled
                || profile.auto_curve_enabled
                || profile
                    .channel_curve_enabled
                    .iter()
                    .take(lianli_hid::PHYSICAL_FAN_CHANNELS)
                    .any(|enabled| *enabled));
        let telemetry = if needs_temperature {
            read_telemetry(&self.telemetry_reader, telemetry_error_log)
        } else {
            CpuTelemetrySample::unavailable()
        };
        let temperature = valid_temperature(telemetry.celsius);

        if profile.motherboard_pwm {
            lianli_hid::set_all_motherboard_pwm(&self.native)?;
        } else if profile.cpu_temp_target_enabled {
            let current = profile.target_rpm.clamp(700, MAXIMUM_RPM);
            let rpm = if let Some(temperature) = temperature {
                checked_native_rpm(
                    self.native.fan_target_temperature_rpm(
                        current,
                        temperature,
                        profile.cpu_temp_target_c,
                        0.0,
                    ),
                    AUTO65_MINIMUM_RPM,
                    "target-temperature RPM",
                )?
            } else {
                current
            };
            lianli_hid::set_all_fan_rpm(&self.native, rpm)?;
        } else {
            let any_channel_curve = profile
                .channel_curve_enabled
                .iter()
                .take(lianli_hid::PHYSICAL_FAN_CHANNELS)
                .any(|enabled| *enabled);
            if !profile.auto_curve_enabled && !any_channel_curve {
                lianli_hid::set_all_fan_rpm(&self.native, profile.target_rpm)?;
            } else {
                for channel in 0..lianli_hid::PHYSICAL_FAN_CHANNELS {
                    let channel_curve = profile
                        .channel_curve_enabled
                        .get(channel)
                        .copied()
                        .unwrap_or(false);
                    let rpm = if channel_curve {
                        if let Some(temperature) = temperature {
                            checked_native_rpm(
                                native_curve_rpm(
                                    &self.native,
                                    &channel_curve_points(profile, channel),
                                    temperature,
                                ),
                                MINIMUM_SAFE_RPM,
                                "channel curve RPM",
                            )?
                        } else {
                            profile.target_rpm
                        }
                    } else if profile.auto_curve_enabled {
                        if let Some(temperature) = temperature {
                            checked_native_rpm(
                                native_curve_rpm(
                                    &self.native,
                                    &profile_curve_points(profile),
                                    temperature,
                                ),
                                MINIMUM_SAFE_RPM,
                                "profile curve RPM",
                            )?
                        } else {
                            profile.target_rpm
                        }
                    } else {
                        profile.target_rpm
                    };
                    let calibrated_max = profile
                        .channel_max_rpms
                        .get(channel)
                        .copied()
                        .unwrap_or(MAXIMUM_RPM);
                    lianli_hid::set_fan_rpm(&self.native, channel as i32, rpm, calibrated_max)?;
                }
            }
        }

        if profile.argb_sync {
            lianli_hid::set_argb_sync(&self.native, true)?;
        } else if let Some((red, green, blue)) = try_parse_hex(&profile.hex_color) {
            lianli_hid::set_all_effect(
                &self.native,
                profile.effect_mode,
                profile.effect_speed,
                profile.effect_direction,
                red,
                green,
                blue,
                profile.brightness_percent,
            )?;
        }
        Ok(true)
    }
}
