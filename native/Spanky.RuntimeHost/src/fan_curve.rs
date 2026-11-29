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
