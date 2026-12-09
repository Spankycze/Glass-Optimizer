//! RPM clamping, channel smoothing, temperature filtering, hysteresis, loop
//! pacing, under-target self-heal and health telemetry sanitization rules.

use crate::net_semantics::round_digits;

pub(super) const MAX_DATE_TICKS: i64 = 3_155_378_975_999_999_999;

pub(super) const TICKS_PER_SECOND: i64 = 10_000_000;
const MIN_TARGET_MODE_RPM: i32 = 700;
const MIN_AUTO65_BASE_RPM: i32 = 1620;
const ACTIVE_CHANNEL_RPM_THRESHOLD: i32 = 100;
const ZERO_RPM_FAULT_VOTES: i32 = 3;
const MATERIAL_RPM_DELTA: i64 = 75;
const UNDER_TARGET_MARGIN_RPM: i64 = 220;
const UNDER_TARGET_SELF_HEAL_VOTES: i32 = 3;

pub(super) fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

pub(super) fn valid_ticks(value: i64) -> bool {
    (0..=MAX_DATE_TICKS).contains(&value)
}

pub(super) fn clamp_initial_rpms(target_rpm: i32, max_rpm: i32) -> Option<(i32, i32)> {
    if max_rpm < MIN_AUTO65_BASE_RPM {
        return None;
    }
    let target_mode = target_rpm.clamp(MIN_TARGET_MODE_RPM, max_rpm);
    let auto65_base = target_rpm
        .max(MIN_AUTO65_BASE_RPM)
        .clamp(MIN_AUTO65_BASE_RPM, max_rpm);
    Some((target_mode, auto65_base))
}

#[derive(Debug, Clone, Copy, PartialEq)]
pub(super) struct ChannelStepOutcome {
    pub(super) smoothed: f64,
    pub(super) seen_active: bool,
    pub(super) zero_votes: i32,
    pub(super) fault: bool,
}

pub(super) fn step_rpm_channel(
    live_rpm: i32,
    prev_smoothed: f64,
    prev_seen_active: bool,
    prev_zero_votes: i32,
) -> Option<ChannelStepOutcome> {
    if !prev_smoothed.is_finite() || prev_zero_votes < 0 {
        return None;
    }
    let rpm_f = live_rpm as f64;
    let smoothed = if prev_smoothed <= 0.0 {
        rpm_f
    } else {
        prev_smoothed * 0.65 + rpm_f * 0.35
    };
    if live_rpm > ACTIVE_CHANNEL_RPM_THRESHOLD {
        Some(ChannelStepOutcome {
            smoothed,
            seen_active: true,
            zero_votes: 0,
            fault: false,
        })
    } else if prev_seen_active {
        let votes = prev_zero_votes.saturating_add(1);
        Some(ChannelStepOutcome {
            smoothed,
            seen_active: true,
            zero_votes: votes,
            fault: votes >= ZERO_RPM_FAULT_VOTES,
        })
    } else {
        Some(ChannelStepOutcome {
            smoothed,
            seen_active: false,
            zero_votes: prev_zero_votes,
            fault: false,
        })
    }
}

pub(super) fn filter_temperature(
    raw_temp: f64,
    prev_filtered: Option<f64>,
    prev_for_trend: Option<f64>,
) -> Option<Option<(f64, f64)>> {
    if let Some(v) = prev_filtered {
        if !v.is_finite() {
            return None;
        }
    }
    if let Some(v) = prev_for_trend {
        if !v.is_finite() {
            return None;
        }
    }
    if !raw_temp.is_finite() || raw_temp <= 5.0 || raw_temp >= 150.0 {
        return Some(None);
    }
    let filtered = match prev_filtered {
        Some(prev) => prev * 0.72 + raw_temp * 0.28,
        None => raw_temp,
    };
    let trend = match prev_for_trend {
        Some(prev) => filtered - prev,
        None => 0.0,
    };
    Some(Some((filtered, trend)))
}

pub(super) fn should_apply_rpm(
    last_applied_rpm: i32,
    target_rpm: i32,
    last_apply_utc_ticks: i64,
    now_utc_ticks: i64,
    stale_interval_ticks: i64,
) -> Option<bool> {
    if !valid_ticks(last_apply_utc_ticks) || !valid_ticks(now_utc_ticks) {
        return None;
    }
    let materially_changed = last_applied_rpm < 0
        || (target_rpm as i64 - last_applied_rpm as i64).abs() >= MATERIAL_RPM_DELTA;
    if materially_changed {
        return Some(true);
    }
    let stale = last_apply_utc_ticks == 0
        || now_utc_ticks < last_apply_utc_ticks
        || (now_utc_ticks as i128 - last_apply_utc_ticks as i128) >= stale_interval_ticks as i128;
    Some(stale)
}

pub(super) fn evaluate_under_target_self_heal(
    average_readback: f64,
    target_mode_rpm: i32,
    prev_votes: i32,
) -> Option<(i32, bool)> {
    if !average_readback.is_finite() || prev_votes < 0 {
        return None;
    }
    let threshold = (target_mode_rpm as i64 - UNDER_TARGET_MARGIN_RPM) as f64;
    let next_votes = if average_readback < threshold {
        prev_votes.saturating_add(1)
    } else {
        0
    };
    Some((next_votes, next_votes >= UNDER_TARGET_SELF_HEAL_VOTES))
}

pub(super) fn round_tooltip_rpm(smoothed_rpm: f64) -> Option<i32> {
    if !smoothed_rpm.is_finite() {
        return None;
    }
    let scaled = (smoothed_rpm / 15.0).round_ties_even();
    let min_bucket = (i32::MIN / 15) as f64;
    let max_bucket = (i32::MAX / 15) as f64;
    if scaled < min_bucket || scaled > max_bucket {
        return None;
    }
    Some((scaled as i32) * 15)
}

pub(super) fn compute_loop_delay_ms(
    temp_c: Option<f64>,
    dynamic_fan_control: bool,
    game_active: bool,
    is_idle_mode: bool,
) -> i32 {
    if let Some(t) = temp_c {
        if t >= 70.0 {
            return 1000;
        }
    }
    if dynamic_fan_control {
        1500
    } else if game_active {
        2000
    } else if is_idle_mode {
        5000
    } else {
        3000
    }
}

pub(super) fn sanitize_health_telemetry(
    temp_c: Option<f64>,
    load_percent: f64,
) -> (Option<f64>, f64) {
    let valid_temp = temp_c.filter(|&t| t.is_finite() && t > 5.0 && t < 150.0);
    let rounded_load = if load_percent.is_finite() && (0.0..=100.0).contains(&load_percent) {
        round_digits(load_percent, 1)
    } else {
        -1.0
    };
    (valid_temp, rounded_load)
}
