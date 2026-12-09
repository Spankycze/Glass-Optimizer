use super::*;

pub(super) fn load_profile() -> FanProfile {
    match FanProfile::load(paths::fan_profile_path()) {
        Ok(profile) => profile,
        Err(error) => {
            logging::error(
                "lianli",
                "Fan profile load failed; using normalized defaults",
                Some(&error),
            );
            FanProfile::default()
        }
    }
}

pub(super) fn read_telemetry(
    reader: &HardwareTelemetrySnapshotReader,
    error_log: &mut ErrorLog,
) -> CpuTelemetrySample {
    match hardware_bridge::try_read_fresh(reader, TELEMETRY_MAX_AGE_TICKS, false) {
        Ok(Some(snapshot)) => snapshot.to_sample(),
        Ok(None) => CpuTelemetrySample::unavailable(),
        Err(error) => {
            if error_due(
                error_log,
                &error.to_string(),
                Instant::now(),
                TELEMETRY_ERROR_INTERVAL,
            ) {
                logging::error(
                    "hardware",
                    "Read-only telemetry bridge read failed",
                    Some(&error),
                );
            }
            CpuTelemetrySample::unavailable()
        }
    }
}

pub(super) fn initial_ai_decision() -> AiSmartRuntimeDecision {
    AiSmartRuntimeDecision {
        enabled: false,
        mode: "OFF".to_owned(),
        game_phase: "None".to_owned(),
        anomaly_score: 0.0,
        confidence: 0.0,
        predicted_temp_10s: 0.0,
        prediction: "AI Smart Runtime čeká na první vzorek.".to_owned(),
        learned_baseline: "n=0".to_owned(),
        last_action: "none".to_owned(),
        fan_rpm_bias: 0,
        prefer_performance: false,
        prefer_idle: false,
    }
}

/// Which source drives one physical fan channel.
#[derive(Debug, PartialEq, Eq, Clone, Copy)]
pub(super) enum ChannelMode {
    ChannelCurve,
    ProfileCurve,
    Fixed,
}

pub(super) fn profile_channel_enabled(profile: &FanProfile, channel: usize) -> bool {
    profile
        .channel_curve_enabled
        .get(channel)
        .copied()
        .unwrap_or(false)
}

pub(super) fn any_channel_curve_enabled(profile: &FanProfile) -> bool {
    profile
        .channel_curve_enabled
        .iter()
        .take(lianli_hid::PHYSICAL_FAN_CHANNELS)
        .any(|enabled| *enabled)
}

pub(super) fn channel_mode(profile: &FanProfile, channel: usize) -> ChannelMode {
    if profile_channel_enabled(profile, channel) {
        ChannelMode::ChannelCurve
    } else if profile.auto_curve_enabled {
        ChannelMode::ProfileCurve
    } else {
        ChannelMode::Fixed
    }
}

/// Temperature is only read when a curve or the target-temperature loop needs it.
pub(super) fn needs_temperature_sample(profile: &FanProfile) -> bool {
    !profile.motherboard_pwm
        && (profile.cpu_temp_target_enabled
            || profile.auto_curve_enabled
            || any_channel_curve_enabled(profile))
}

pub(super) fn profile_curve_points(profile: &FanProfile) -> FourPointCurve {
    FourPointCurve {
        temperatures: [
            profile.curve_temp1,
            profile.curve_temp2,
            profile.curve_temp3,
            profile.curve_temp4,
        ],
        rpms: [
            profile.curve_rpm1,
            profile.curve_rpm2,
            profile.curve_rpm3,
            profile.curve_rpm4,
        ],
        fallback: profile.target_rpm,
    }
}

pub(super) fn channel_curve_points(profile: &FanProfile, channel: usize) -> FourPointCurve {
    let value = |values: &[i32], fallback: i32| values.get(channel).copied().unwrap_or(fallback);
    FourPointCurve {
        temperatures: [
            profile.curve_temp1,
            profile.curve_temp2,
            profile.curve_temp3,
            profile.curve_temp4,
        ],
        rpms: [
            value(&profile.channel_curve_rpm1, profile.curve_rpm1),
            value(&profile.channel_curve_rpm2, profile.curve_rpm2),
            value(&profile.channel_curve_rpm3, profile.curve_rpm3),
            value(&profile.channel_curve_rpm4, profile.curve_rpm4),
        ],
        fallback: value(&profile.channel_target_rpms, profile.target_rpm),
    }
}

pub(super) fn native_curve_rpm(
    native: &NativeCore,
    curve: &FourPointCurve,
    temperature: f64,
) -> i32 {
    native.fan_curve_interpolate(
        temperature,
        [
            curve.temperatures[0],
            curve.rpms[0],
            curve.temperatures[1],
            curve.rpms[1],
            curve.temperatures[2],
            curve.rpms[2],
            curve.temperatures[3],
            curve.rpms[3],
        ],
        curve.fallback,
    )
}

pub(super) fn checked_native_rpm(rpm: i32, minimum: i32, operation: &str) -> io::Result<i32> {
    if (minimum..=MAXIMUM_RPM).contains(&rpm) {
        Ok(rpm)
    } else {
        Err(io::Error::new(
            io::ErrorKind::InvalidData,
            format!("NativeCore {operation} returned invalid RPM {rpm}"),
        ))
    }
}

pub(super) fn valid_temperature(value: Option<f64>) -> Option<f64> {
    value.filter(|temperature| temperature.is_finite() && temperature_is_usable(*temperature))
}

pub(super) fn usable_power(value: Option<f64>) -> Option<f64> {
    value.filter(|watts| watts.is_finite() && (0.0..=1000.0).contains(watts))
}

pub(super) fn usable_clock(value: Option<f64>) -> Option<f64> {
    value.filter(|mhz| mhz.is_finite() && *mhz > 0.0 && *mhz <= 10_000.0)
}

pub(super) fn finite_or_zero(value: f64) -> f64 {
    if value.is_finite() {
        value
    } else {
        0.0
    }
}

pub(super) fn rounded_tooltip_rpms(
    rpms: [f64; lianli_hid::PHYSICAL_FAN_CHANNELS],
) -> [i32; lianli_hid::PHYSICAL_FAN_CHANNELS] {
    let mut rounded = [0; lianli_hid::PHYSICAL_FAN_CHANNELS];
    for channel in 0..lianli_hid::PHYSICAL_FAN_CHANNELS {
        let rpm = rpms[channel];
        if rpm.is_finite() && rpm > 0.0 {
            rounded[channel] = ((rpm / 15.0).round_ties_even() * 15.0).clamp(0.0, 6000.0) as i32;
        }
    }
    rounded
}

pub(super) fn loop_delay(
    profile: &FanProfile,
    temperature: Option<f64>,
    ai_only: bool,
    game_active: bool,
    power_mode: &str,
) -> Duration {
    let temp = valid_temperature(temperature);
    if temp.is_some_and(|value| value >= 70.0) {
        return Duration::from_secs(1);
    }
    let dynamic_fan_control = !ai_only
        && !profile.motherboard_pwm
        && (profile.cpu_temp_target_enabled
            || profile.auto_curve_enabled
            || profile
                .channel_curve_enabled
                .iter()
                .take(lianli_hid::PHYSICAL_FAN_CHANNELS)
                .any(|enabled| *enabled));
    if dynamic_fan_control {
        if power_mode.eq_ignore_ascii_case("Idle") && temp.is_some_and(|value| value < 58.0) {
            Duration::from_secs(3)
        } else if game_active && temp.is_some_and(|value| value < 65.0) {
            Duration::from_secs(2)
        } else {
            Duration::from_millis(1500)
        }
    } else if game_active {
        Duration::from_secs(3)
    } else if power_mode.eq_ignore_ascii_case("Idle") {
        Duration::from_secs(6)
    } else {
        Duration::from_secs(3)
    }
}

pub(super) fn try_parse_hex(value: &str) -> Option<(u8, u8, u8)> {
    let text = value.trim().trim_start_matches('#');
    if text.len() != 6 || !text.is_ascii() {
        return None;
    }
    let byte = |text: &str| {
        if text.len() == 2 && text.bytes().all(|value| value.is_ascii_hexdigit()) {
            u8::from_str_radix(text, 16).ok()
        } else {
            None
        }
    };
    Some((
        byte(text.get(0..2)?)?,
        byte(text.get(2..4)?)?,
        byte(text.get(4..6)?)?,
    ))
}

pub(super) fn clip_text(value: &str, maximum_chars: usize) -> String {
    value.chars().take(maximum_chars).collect()
}

pub(super) fn error_due(
    log: &mut ErrorLog,
    message: &str,
    now: Instant,
    interval: Duration,
) -> bool {
    let due = log.as_ref().is_none_or(|(previous, last)| {
        previous != message || now.saturating_duration_since(*last) >= interval
    });
    if due {
        *log = Some((message.to_owned(), now));
    }
    due
}

pub(super) fn log_fan_error(message: &str, error: &io::Error, error_log: &mut ErrorLog) {
    if error_due(
        error_log,
        &error.to_string(),
        Instant::now(),
        FAN_ERROR_INTERVAL,
    ) {
        logging::error("lianli", message, Some(error));
    }
}

pub(super) fn log_ai_panic(
    message: &str,
    payload: &Box<dyn std::any::Any + Send>,
    error_log: &mut ErrorLog,
) {
    let line = format!("{message}: {}", logging::panic_detail_boxed(payload));
    if error_due(error_log, &line, Instant::now(), AI_ERROR_INTERVAL) {
        logging::error("ai-system", line, None);
    }
}

pub(super) fn record_cleanup_error(
    result: io::Result<()>,
    message: &str,
    first_error: &mut Option<io::Error>,
) {
    if let Err(error) = result {
        logging::error("runtime-host", message, Some(&error));
        if first_error.is_none() {
            *first_error = Some(error);
        }
    }
}

pub(super) fn remove_agent_files() {
    for name in ["fan-agent-heartbeat.txt", "fan-agent-health.json"] {
        let path = paths::fan_agent_file(name);
        match fs::remove_file(&path) {
            Ok(()) => {}
            Err(error) if error.kind() == io::ErrorKind::NotFound => {}
            Err(error) => logging::error(
                "lianli",
                format!("Fan agent cleanup could not remove {}", path.display()),
                Some(&error),
            ),
        }
    }
}
