use super::helpers::*;
use super::runtime::*;
use super::state::*;
use super::*;

impl AgentRuntime {
    pub(super) fn toggle_auto65(&mut self, state: &mut FanLoopState) -> io::Result<()> {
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

    pub(super) fn apply_fixed_rpm(&mut self, rpm: i32, state: &mut FanLoopState) -> io::Result<()> {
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

    pub(super) fn apply_profile_once(
        &self,
        profile: &FanProfile,
        telemetry_error_log: &mut ErrorLog,
    ) -> io::Result<bool> {
        if !lianli_hid::detect(&self.native).present {
            return Ok(false);
        }
        let temperature = self.sample_temperature(profile, telemetry_error_log);
        self.apply_fan_surface(profile, temperature)?;
        self.apply_lighting(profile)?;
        Ok(true)
    }

    /// Reads telemetry only when the selected mode actually needs a temperature.
    fn sample_temperature(
        &self,
        profile: &FanProfile,
        telemetry_error_log: &mut ErrorLog,
    ) -> Option<f64> {
        if !needs_temperature_sample(profile) {
            return None;
        }
        valid_temperature(read_telemetry(&self.telemetry_reader, telemetry_error_log).celsius)
    }

    fn apply_fan_surface(&self, profile: &FanProfile, temperature: Option<f64>) -> io::Result<()> {
        if profile.motherboard_pwm {
            return lianli_hid::set_all_motherboard_pwm(&self.native);
        }
        if profile.cpu_temp_target_enabled {
            let rpm = self.temperature_target_rpm(profile, temperature)?;
            return lianli_hid::set_all_fan_rpm(&self.native, rpm);
        }
        if !profile.auto_curve_enabled && !any_channel_curve_enabled(profile) {
            return lianli_hid::set_all_fan_rpm(&self.native, profile.target_rpm);
        }
        self.apply_channel_fans(profile, temperature)
    }

    fn temperature_target_rpm(
        &self,
        profile: &FanProfile,
        temperature: Option<f64>,
    ) -> io::Result<i32> {
        let current = profile.target_rpm.clamp(700, MAXIMUM_RPM);
        let Some(temperature) = temperature else {
            return Ok(current);
        };
        checked_native_rpm(
            self.native.fan_target_temperature_rpm(
                current,
                temperature,
                profile.cpu_temp_target_c,
                0.0,
            ),
            AUTO65_MINIMUM_RPM,
            "target-temperature RPM",
        )
    }

    fn apply_channel_fans(&self, profile: &FanProfile, temperature: Option<f64>) -> io::Result<()> {
        for channel in 0..lianli_hid::PHYSICAL_FAN_CHANNELS {
            let rpm = self.channel_rpm(profile, channel, temperature)?;
            let calibrated_max = profile
                .channel_max_rpms
                .get(channel)
                .copied()
                .unwrap_or(MAXIMUM_RPM);
            lianli_hid::set_fan_rpm(&self.native, channel as i32, rpm, calibrated_max)?;
        }
        Ok(())
    }

    fn channel_rpm(
        &self,
        profile: &FanProfile,
        channel: usize,
        temperature: Option<f64>,
    ) -> io::Result<i32> {
        let Some(temperature) = temperature else {
            return Ok(profile.target_rpm);
        };
        match channel_mode(profile, channel) {
            ChannelMode::ChannelCurve => checked_native_rpm(
                native_curve_rpm(
                    &self.native,
                    &channel_curve_points(profile, channel),
                    temperature,
                ),
                MINIMUM_SAFE_RPM,
                "channel curve RPM",
            ),
            ChannelMode::ProfileCurve => checked_native_rpm(
                native_curve_rpm(&self.native, &profile_curve_points(profile), temperature),
                MINIMUM_SAFE_RPM,
                "profile curve RPM",
            ),
            ChannelMode::Fixed => Ok(profile.target_rpm),
        }
    }

    fn apply_lighting(&self, profile: &FanProfile) -> io::Result<()> {
        if profile.argb_sync {
            return lianli_hid::set_argb_sync(&self.native, true);
        }
        let Some((red, green, blue)) = try_parse_hex(&profile.hex_color) else {
            return Ok(());
        };
        lianli_hid::set_all_effect(
            &self.native,
            profile.effect_mode,
            profile.effect_speed,
            profile.effect_direction,
            red,
            green,
            blue,
            profile.brightness_percent,
        )
    }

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
}
