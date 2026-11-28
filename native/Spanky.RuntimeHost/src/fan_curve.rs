use std::cmp::Ordering;
use std::time::{Duration, Instant};

use crate::fan_profile::FanProfile;

pub const MINIMUM_SAFE_RPM: i32 = 500;
pub const MAXIMUM_RPM: i32 = 2100;
pub const AUTO65_MINIMUM_RPM: i32 = 1620;
pub const AUTO65_SELF_HEAL_MARGIN_RPM: i32 = 220;
pub const RPM_REFRESH_INTERVAL: Duration = Duration::from_secs(20);

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct FourPointCurve {
    pub temperatures: [i32; 4],
    pub rpms: [i32; 4],
    pub fallback: i32,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum FanControlMode {
    MotherboardPwm,
    Auto65,
    AutoCurve,
    FixedRpm,
}

pub fn interpolate_segment(
    temperature: f64,
    from_t: i32,
    from_r: i32,
    to_t: i32,
    to_r: i32,
) -> i32 {
    // C# integer subtraction is unchecked on the supported x64 target.
    let span = to_t.wrapping_sub(from_t).max(1) as f64;
    let ratio = (temperature - from_t as f64) / span;
    let value = from_r as f64 + to_r.wrapping_sub(from_r) as f64 * ratio;
    (value.round_ties_even() as i32).clamp(MINIMUM_SAFE_RPM, MAXIMUM_RPM)
}

pub fn interpolate_curve(temperature: f64, curve: &FourPointCurve) -> i32 {
    if temperature <= curve.temperatures[0] as f64 {
        return curve.rpms[0];
    }
    if temperature >= curve.temperatures[3] as f64 {
        return curve.rpms[3];
    }
    if !matches!(
        temperature.partial_cmp(&(curve.temperatures[1] as f64)),
        Some(Ordering::Greater)
    ) {
        return interpolate_segment(
            temperature,
            curve.temperatures[0],
            curve.rpms[0],
            curve.temperatures[1],
            curve.rpms[1],
        );
    }
    if !matches!(
        temperature.partial_cmp(&(curve.temperatures[2] as f64)),
        Some(Ordering::Greater)
    ) {
        return interpolate_segment(
            temperature,
            curve.temperatures[1],
            curve.rpms[1],
            curve.temperatures[2],
            curve.rpms[2],
        );
    }
    if !matches!(
        temperature.partial_cmp(&(curve.temperatures[3] as f64)),
        Some(Ordering::Greater)
    ) {
        return interpolate_segment(
            temperature,
            curve.temperatures[2],
            curve.rpms[2],
            curve.temperatures[3],
            curve.rpms[3],
        );
    }
    curve.fallback
}

pub fn target_temperature_rpm(
    current_rpm: i32,
    temperature: f64,
    target_c: i32,
    trend_per_tick: f64,
) -> i32 {
    let target_c = target_c.clamp(50, 85);
    let current_rpm = current_rpm.clamp(AUTO65_MINIMUM_RPM, MAXIMUM_RPM);
    let delta = temperature - target_c as f64;
    let mut step = match delta {
        value if value >= 6.0 => 350,
        value if value >= 3.0 => 250,
        value if value >= 1.0 => 150,
        value if value >= 0.0 => 100,
        value if value <= -10.0 => -120,
        value if value <= -7.0 => -100,
        value if value <= -4.0 => -75,
        _ => 0,
    };

    if trend_per_tick >= 0.8 {
        step += 150;
    } else if trend_per_tick >= 0.4 {
        step += 75;
    } else if trend_per_tick <= -0.8 && step < 0 {
        step = (step as f64 * 0.5).ceil() as i32;
    }

    (current_rpm + step).clamp(AUTO65_MINIMUM_RPM, MAXIMUM_RPM)
}

pub fn profile_curve(profile: &FanProfile) -> FourPointCurve {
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

pub fn channel_curve(profile: &FanProfile, channel: i32) -> FourPointCurve {
    let channel = normalized_channel_index(channel);
    FourPointCurve {
        temperatures: [
            profile.curve_temp1,
            profile.curve_temp2,
            profile.curve_temp3,
            profile.curve_temp4,
        ],
        rpms: [
            channel_value(&profile.channel_curve_rpm1, channel, profile.curve_rpm1),
            channel_value(&profile.channel_curve_rpm2, channel, profile.curve_rpm2),
            channel_value(&profile.channel_curve_rpm3, channel, profile.curve_rpm3),
            channel_value(&profile.channel_curve_rpm4, channel, profile.curve_rpm4),
        ],
        fallback: channel_value(&profile.channel_target_rpms, channel, profile.target_rpm),
    }
}

pub fn curve_rpm(profile: &FanProfile, temperature: f64) -> i32 {
    interpolate_curve(temperature, &profile_curve(profile))
}

pub fn channel_curve_rpm(profile: &FanProfile, channel: i32, temperature: f64) -> i32 {
    interpolate_curve(temperature, &channel_curve(profile, channel))
}

pub fn profile_channel_rpm(profile: &FanProfile, channel: i32, temperature: Option<f64>) -> i32 {
    let channel = normalized_channel_index(channel);
    if profile
        .channel_curve_enabled
        .get(channel)
        .copied()
        .unwrap_or(false)
    {
        if let Some(temperature) = temperature {
            return channel_curve_rpm(profile, channel as i32, temperature);
        }
    }

    if profile.auto_curve_enabled {
        if let Some(temperature) = temperature {
            return curve_rpm(profile, temperature);
        }
    }

    channel_value(&profile.channel_target_rpms, channel, profile.target_rpm)
}

pub fn control_mode(profile: &FanProfile) -> FanControlMode {
    if profile.motherboard_pwm {
        FanControlMode::MotherboardPwm
    } else if profile.cpu_temp_target_enabled {
        FanControlMode::Auto65
    } else if profile.auto_curve_enabled
        || profile.channel_curve_enabled.iter().any(|enabled| *enabled)
    {
        FanControlMode::AutoCurve
    } else {
        FanControlMode::FixedRpm
    }
}

pub fn temperature_is_usable(temperature: f64) -> bool {
    temperature > 5.0 && temperature < 150.0
}

pub fn rpm_change_is_material(previous_rpm: i32, next_rpm: i32) -> bool {
    previous_rpm < 0 || (next_rpm as i64 - previous_rpm as i64).abs() >= 75
}

pub fn rpm_refresh_is_due(last_applied: Instant, now: Instant) -> bool {
    now.saturating_duration_since(last_applied) >= RPM_REFRESH_INTERVAL
}

pub fn auto65_self_heal_is_required(target_rpm: i32, rpms: [i32; 4]) -> bool {
    let mut active_count = 0i64;
    let mut total_rpm = 0i64;
    for rpm in rpms {
        if rpm > 100 {
            active_count += 1;
            total_rpm += i64::from(rpm);
        }
    }
    if active_count == 0 {
        return false;
    }

    let average = total_rpm / active_count;
    average + i64::from(AUTO65_SELF_HEAL_MARGIN_RPM) < i64::from(target_rpm)
}

fn normalized_channel_index(channel: i32) -> usize {
    channel.clamp(0, 3) as usize
}

fn channel_value(values: &[i32], channel: usize, fallback: i32) -> i32 {
    values.get(channel).copied().unwrap_or(fallback)
}
