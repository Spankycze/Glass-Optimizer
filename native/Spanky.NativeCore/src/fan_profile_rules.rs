//! Pure fan profile validation, smoothing, hysteresis, pacing, and watchdog
//! decision rules for `FanProfileService.Core.cs` and `FanProfileService.Watchdog.cs`
//! (Wave 9, ABI `0x000D8D00`).
//!
//! Curve interpolation and target-temperature stepping live in `fan_curve.rs`;
//! primitive periodic/timestamp watchdog checks live in `fan_watchdog_service_start.rs`.

use std::panic::catch_unwind;

use crate::net_semantics::{fold_unit, round_digits};
use crate::read_bounded_utf16_units;

const MAX_DATE_TICKS: i64 = 3_155_378_975_999_999_999;
const CLOCK_SKEW_TICKS: i64 = 20_000_000; // 2 seconds in 100ns ticks
const TICKS_PER_SECOND: i64 = 10_000_000;
const TICKS_PER_DAY: i64 = 864_000_000_000;

const MIN_TARGET_MODE_RPM: i32 = 700;
const MIN_AUTO65_BASE_RPM: i32 = 1620;
const ACTIVE_CHANNEL_RPM_THRESHOLD: i32 = 100;
const ZERO_RPM_FAULT_VOTES: i32 = 3;
const MATERIAL_RPM_DELTA: i64 = 75;
const UNDER_TARGET_MARGIN_RPM: i64 = 220;
const UNDER_TARGET_SELF_HEAL_VOTES: i32 = 3;
const MAX_HEARTBEAT_BYTES: usize = 96;
const MAX_PROCESS_NAME_UNITS: usize = 256;

const ALLOWED_PROCESS_RUNTIME_HOST: &str = "SpankyhoOptimizer.RuntimeHost";
const ALLOWED_PROCESS_MAIN: &str = "SpankyhoOptimizer";

fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

fn valid_ticks(value: i64) -> bool {
    (0..=MAX_DATE_TICKS).contains(&value)
}

fn clamp_initial_rpms(target_rpm: i32, max_rpm: i32) -> Option<(i32, i32)> {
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
struct ChannelStepOutcome {
    smoothed: f64,
    seen_active: bool,
    zero_votes: i32,
    fault: bool,
}

fn step_rpm_channel(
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

fn filter_temperature(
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

fn should_apply_rpm(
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

fn evaluate_under_target_self_heal(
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

fn round_tooltip_rpm(smoothed_rpm: f64) -> Option<i32> {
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

fn compute_loop_delay_ms(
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

fn is_leap_year(year: i32) -> bool {
    (year % 4 == 0 && year % 100 != 0) || (year % 400 == 0)
}

fn days_in_month(year: i32, month: u32) -> Option<u32> {
    match month {
        1 | 3 | 5 | 7 | 8 | 10 | 12 => Some(31),
        4 | 6 | 9 | 11 => Some(30),
        2 => Some(if is_leap_year(year) { 29 } else { 28 }),
        _ => None,
    }
}

fn parse_ascii_u32(bytes: &[u8]) -> Option<u32> {
    if bytes.is_empty() {
        return None;
    }
    let mut acc = 0u32;
    for &b in bytes {
        if !b.is_ascii_digit() {
            return None;
        }
        acc = acc.checked_mul(10)?.checked_add((b - b'0') as u32)?;
    }
    Some(acc)
}

fn parse_ascii_i32_positive(bytes: &[u8]) -> Option<i32> {
    if bytes.is_empty() {
        return None;
    }
    let mut acc = 0i32;
    for &b in bytes {
        if !b.is_ascii_digit() {
            return None;
        }
        acc = acc.checked_mul(10)?.checked_add((b - b'0') as i32)?;
    }
    if acc > 0 {
        Some(acc)
    } else {
        None
    }
}

/// Parses an exact .NET round-trip ("O") UTC timestamp `YYYY-MM-DDTHH:MM:SS.fffffffZ`
/// into .NET `DateTime.Ticks` (`100ns` intervals since `0001-01-01T00:00:00Z`).
fn parse_iso8601_o_utc_ticks(bytes: &[u8]) -> Option<i64> {
    if bytes.len() != 28 {
        return None;
    }
    if bytes[4] != b'-'
        || bytes[7] != b'-'
        || bytes[10] != b'T'
        || bytes[13] != b':'
        || bytes[16] != b':'
        || bytes[19] != b'.'
        || bytes[27] != b'Z'
    {
        return None;
    }
    let year = parse_ascii_u32(&bytes[0..4])? as i32;
    let month = parse_ascii_u32(&bytes[5..7])?;
    let day = parse_ascii_u32(&bytes[8..10])?;
    let hour = parse_ascii_u32(&bytes[11..13])?;
    let minute = parse_ascii_u32(&bytes[14..16])?;
    let second = parse_ascii_u32(&bytes[17..19])?;
    let frac = parse_ascii_u32(&bytes[20..27])? as i64;

    if !(1..=9999).contains(&year) || hour > 23 || minute > 59 || second > 59 {
        return None;
    }
    let max_day = days_in_month(year, month)?;
    if day < 1 || day > max_day {
        return None;
    }

    const CUMULATIVE_DAYS_NORMAL: [i64; 12] =
        [0, 31, 59, 90, 120, 151, 181, 212, 243, 273, 304, 334];
    const CUMULATIVE_DAYS_LEAP: [i64; 12] = [0, 31, 60, 91, 121, 152, 182, 213, 244, 274, 305, 335];

    let y = (year - 1) as i64;
    let days_before_year = y * 365 + y / 4 - y / 100 + y / 400;
    let days_before_month = if is_leap_year(year) {
        CUMULATIVE_DAYS_LEAP[(month - 1) as usize]
    } else {
        CUMULATIVE_DAYS_NORMAL[(month - 1) as usize]
    };
    let total_days = days_before_year + days_before_month + (day - 1) as i64;
    let time_seconds = (hour as i64) * 3600 + (minute as i64) * 60 + (second as i64);
    let ticks = total_days
        .checked_mul(TICKS_PER_DAY)?
        .checked_add(time_seconds.checked_mul(TICKS_PER_SECOND)?)?
        .checked_add(frac)?;
    if ticks > 0 && ticks <= MAX_DATE_TICKS {
        Some(ticks)
    } else {
        None
    }
}

fn parse_heartbeat_bytes(bytes: &[u8]) -> Option<(i32, i64)> {
    if bytes.is_empty() || bytes.len() > MAX_HEARTBEAT_BYTES {
        return None;
    }
    if bytes.iter().any(|&b| !(0x20..=0x7E).contains(&b)) {
        return None;
    }
    let sep = bytes.iter().position(|&b| b == b'|')?;
    if sep == 0 || sep + 1 >= bytes.len() {
        return None;
    }
    if bytes[sep + 1..].contains(&b'|') {
        return None;
    }
    let pid = parse_ascii_i32_positive(&bytes[..sep])?;
    let ticks = parse_iso8601_o_utc_ticks(&bytes[sep + 1..])?;
    Some((pid, ticks))
}

fn is_heartbeat_evidence_fresh(
    file_write_utc_ticks: i64,
    reported_utc_ticks: i64,
    now_utc_ticks: i64,
    max_age_ticks: i64,
) -> Option<bool> {
    if !valid_ticks(file_write_utc_ticks)
        || !valid_ticks(reported_utc_ticks)
        || !valid_ticks(now_utc_ticks)
    {
        return None;
    }
    if file_write_utc_ticks == 0 || reported_utc_ticks == 0 || max_age_ticks <= 0 {
        return Some(false);
    }
    if now_utc_ticks > MAX_DATE_TICKS - CLOCK_SKEW_TICKS
        || file_write_utc_ticks > MAX_DATE_TICKS - CLOCK_SKEW_TICKS
    {
        return None;
    }
    let now = now_utc_ticks as i128;
    let file = file_write_utc_ticks as i128;
    let reported = reported_utc_ticks as i128;
    let skew = CLOCK_SKEW_TICKS as i128;
    let max_age = max_age_ticks as i128;

    let file_fresh = file <= now + skew && (now - file) <= max_age;
    let reported_fresh = reported <= now + skew && (now - reported) <= max_age;
    let not_touched_stale = reported <= file + skew;
    Some(file_fresh && reported_fresh && not_touched_stale)
}

fn eq_ascii_ordinal_ignore_case(units: &[u16], expected: &str) -> bool {
    let bytes = expected.as_bytes();
    if units.len() != bytes.len() {
        return false;
    }
    units
        .iter()
        .copied()
        .zip(bytes.iter().copied())
        .all(|(u, b)| fold_unit(u) == u16::from(b.to_ascii_uppercase()))
}

fn is_allowed_agent_process_units(units: &[u16]) -> bool {
    eq_ascii_ordinal_ignore_case(units, ALLOWED_PROCESS_RUNTIME_HOST)
        || eq_ascii_ordinal_ignore_case(units, ALLOWED_PROCESS_MAIN)
}

fn sanitize_health_telemetry(temp_c: Option<f64>, load_percent: f64) -> (Option<f64>, f64) {
    let valid_temp = temp_c.filter(|&t| t.is_finite() && t > 5.0 && t < 150.0);
    let rounded_load = if load_percent.is_finite() && (0.0..=100.0).contains(&load_percent) {
        round_digits(load_percent, 1)
    } else {
        -1.0
    };
    (valid_temp, rounded_load)
}

#[no_mangle]
pub extern "C" fn spanky_fan_profile_clamp_initial_rpms(
    target_rpm: i32,
    max_rpm: i32,
    out_target_mode_rpm: *mut i32,
    out_auto65_base_rpm: *mut i32,
) -> i32 {
    catch_unwind(|| {
        if out_target_mode_rpm.is_null() || out_auto65_base_rpm.is_null() {
            return -1;
        }
        let Some((target_mode, auto65_base)) = clamp_initial_rpms(target_rpm, max_rpm) else {
            return -1;
        };
        unsafe {
            *out_target_mode_rpm = target_mode;
            *out_auto65_base_rpm = auto65_base;
        }
        1
    })
    .unwrap_or(-1)
}

#[allow(clippy::too_many_arguments)]
#[no_mangle]
pub extern "C" fn spanky_fan_profile_step_rpm_channel(
    live_rpm: i32,
    prev_smoothed: f64,
    prev_seen_active: u8,
    prev_zero_votes: i32,
    out_smoothed: *mut f64,
    out_seen_active: *mut u8,
    out_zero_votes: *mut i32,
    out_fault: *mut u8,
) -> i32 {
    catch_unwind(|| {
        if out_smoothed.is_null()
            || out_seen_active.is_null()
            || out_zero_votes.is_null()
            || out_fault.is_null()
        {
            return -1;
        }
        let Some(seen_active) = flag(prev_seen_active) else {
            return -1;
        };
        let Some(outcome) = step_rpm_channel(live_rpm, prev_smoothed, seen_active, prev_zero_votes)
        else {
            return -1;
        };
        unsafe {
            *out_smoothed = outcome.smoothed;
            *out_seen_active = u8::from(outcome.seen_active);
            *out_zero_votes = outcome.zero_votes;
            *out_fault = u8::from(outcome.fault);
        }
        1
    })
    .unwrap_or(-1)
}

#[allow(clippy::too_many_arguments)]
#[no_mangle]
pub extern "C" fn spanky_fan_profile_filter_temperature(
    raw_temp: f64,
    has_filtered: u8,
    prev_filtered: f64,
    has_prev_filtered: u8,
    prev_for_trend: f64,
    out_filtered: *mut f64,
    out_trend: *mut f64,
) -> i32 {
    catch_unwind(|| {
        if out_filtered.is_null() || out_trend.is_null() {
            return -1;
        }
        let Some(has_f) = flag(has_filtered) else {
            return -1;
        };
        let Some(has_p) = flag(has_prev_filtered) else {
            return -1;
        };
        let Some(result) = filter_temperature(
            raw_temp,
            if has_f { Some(prev_filtered) } else { None },
            if has_p { Some(prev_for_trend) } else { None },
        ) else {
            return -1;
        };
        match result {
            Some((filtered, trend)) => {
                unsafe {
                    *out_filtered = filtered;
                    *out_trend = trend;
                }
                1
            }
            None => 0,
        }
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_fan_profile_should_apply_rpm(
    last_applied_rpm: i32,
    target_rpm: i32,
    last_apply_utc_ticks: i64,
    now_utc_ticks: i64,
    stale_interval_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        should_apply_rpm(
            last_applied_rpm,
            target_rpm,
            last_apply_utc_ticks,
            now_utc_ticks,
            stale_interval_ticks,
        )
        .map_or(-1, i32::from)
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_fan_profile_evaluate_under_target_self_heal(
    average_readback: f64,
    target_mode_rpm: i32,
    prev_votes: i32,
    out_next_votes: *mut i32,
) -> i32 {
    catch_unwind(|| {
        if out_next_votes.is_null() {
            return -1;
        }
        let Some((next_votes, should_heal)) =
            evaluate_under_target_self_heal(average_readback, target_mode_rpm, prev_votes)
        else {
            return -1;
        };
        unsafe {
            *out_next_votes = next_votes;
        }
        i32::from(should_heal)
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_fan_profile_round_tooltip_rpm(
    smoothed_rpm: f64,
    out_rpm: *mut i32,
) -> i32 {
    catch_unwind(|| {
        if out_rpm.is_null() {
            return -1;
        }
        let Some(rounded) = round_tooltip_rpm(smoothed_rpm) else {
            return -1;
        };
        unsafe {
            *out_rpm = rounded;
        }
        1
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_fan_profile_compute_loop_delay_ms(
    has_temp: u8,
    temp_c: f64,
    dynamic_fan_control: u8,
    game_active: u8,
    is_idle_mode: u8,
) -> i32 {
    catch_unwind(|| {
        let Some(has_t) = flag(has_temp) else {
            return -1;
        };
        let Some(dynamic) = flag(dynamic_fan_control) else {
            return -1;
        };
        let Some(game) = flag(game_active) else {
            return -1;
        };
        let Some(idle) = flag(is_idle_mode) else {
            return -1;
        };
        compute_loop_delay_ms(if has_t { Some(temp_c) } else { None }, dynamic, game, idle)
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_fan_watchdog_parse_heartbeat_bytes(
    bytes: *const u8,
    len: usize,
    out_pid: *mut i32,
    out_reported_utc_ticks: *mut i64,
) -> i32 {
    catch_unwind(|| {
        if out_pid.is_null() || out_reported_utc_ticks.is_null() {
            return -1;
        }
        if bytes.is_null() || len == 0 || len > MAX_HEARTBEAT_BYTES {
            return 0;
        }
        let slice = unsafe { std::slice::from_raw_parts(bytes, len) };
        match parse_heartbeat_bytes(slice) {
            Some((pid, ticks)) => {
                unsafe {
                    *out_pid = pid;
                    *out_reported_utc_ticks = ticks;
                }
                1
            }
            None => 0,
        }
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_fan_watchdog_is_heartbeat_evidence_fresh(
    file_write_utc_ticks: i64,
    reported_utc_ticks: i64,
    now_utc_ticks: i64,
    max_age_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        is_heartbeat_evidence_fresh(
            file_write_utc_ticks,
            reported_utc_ticks,
            now_utc_ticks,
            max_age_ticks,
        )
        .map_or(-1, i32::from)
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_fan_watchdog_is_allowed_agent_process_name(name: *const u16) -> i32 {
    catch_unwind(|| {
        if name.is_null() {
            return 0;
        }
        let Some(units) = (unsafe { read_bounded_utf16_units(name, MAX_PROCESS_NAME_UNITS) })
        else {
            return 0;
        };
        i32::from(is_allowed_agent_process_units(&units))
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_fan_watchdog_sanitize_health_telemetry(
    has_temp: u8,
    temp_c: f64,
    load_percent: f64,
    out_temp_valid: *mut u8,
    out_valid_temp: *mut f64,
    out_rounded_load: *mut f64,
) -> i32 {
    catch_unwind(|| {
        if out_temp_valid.is_null() || out_valid_temp.is_null() || out_rounded_load.is_null() {
            return -1;
        }
        let Some(has_t) = flag(has_temp) else {
            return -1;
        };
        let (valid_temp, rounded_load) =
            sanitize_health_telemetry(if has_t { Some(temp_c) } else { None }, load_percent);
        unsafe {
            match valid_temp {
                Some(t) => {
                    *out_temp_valid = 1;
                    *out_valid_temp = t;
                }
                None => {
                    *out_temp_valid = 0;
                    *out_valid_temp = 0.0;
                }
            }
            *out_rounded_load = rounded_load;
        }
        1
    })
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn initial_rpm_clamping_respects_bounds_and_auto65_floor() {
        assert_eq!(clamp_initial_rpms(500, 2100), Some((700, 1620)));
        assert_eq!(clamp_initial_rpms(1100, 2100), Some((1100, 1620)));
        assert_eq!(clamp_initial_rpms(1800, 2100), Some((1800, 1800)));
        assert_eq!(clamp_initial_rpms(3000, 2100), Some((2100, 2100)));
        assert_eq!(clamp_initial_rpms(1100, 1500), None);
    }

    #[test]
    fn channel_step_smooths_and_detects_active_zero_rpm_fault() {
        // First sample initializes smoothed RPM directly.
        let s1 = step_rpm_channel(1200, 0.0, false, 0).expect("valid");
        assert_eq!(s1.smoothed, 1200.0);
        assert!(s1.seen_active);
        assert_eq!(s1.zero_votes, 0);
        assert!(!s1.fault);

        // Second sample applies 0.65/0.35 EMA.
        let s2 = step_rpm_channel(1000, s1.smoothed, s1.seen_active, s1.zero_votes).expect("valid");
        assert!((s2.smoothed - (1200.0 * 0.65 + 1000.0 * 0.35)).abs() < 1e-9);
        assert!(s2.seen_active);
        assert_eq!(s2.zero_votes, 0);
        assert!(!s2.fault);

        // Three consecutive <=100 RPM readings on an active channel trigger fault.
        let z1 = step_rpm_channel(0, s2.smoothed, true, 0).expect("valid");
        assert_eq!(z1.zero_votes, 1);
        assert!(!z1.fault);
        let z2 = step_rpm_channel(100, z1.smoothed, true, z1.zero_votes).expect("valid");
        assert_eq!(z2.zero_votes, 2);
        assert!(!z2.fault);
        let z3 = step_rpm_channel(0, z2.smoothed, true, z2.zero_votes).expect("valid");
        assert_eq!(z3.zero_votes, 3);
        assert!(z3.fault);

        // Inactive channel at 0 RPM never faults.
        let idle = step_rpm_channel(0, 0.0, false, 0).expect("valid");
        assert!(!idle.seen_active);
        assert_eq!(idle.zero_votes, 0);
        assert!(!idle.fault);

        // Recovery >100 RPM clears votes.
        let rec = step_rpm_channel(101, z3.smoothed, true, z3.zero_votes).expect("valid");
        assert!(rec.seen_active);
        assert_eq!(rec.zero_votes, 0);
        assert!(!rec.fault);
    }

    #[test]
    fn temperature_filter_rejects_out_of_range_and_computes_trend() {
        assert_eq!(filter_temperature(5.0, None, None), Some(None));
        assert_eq!(filter_temperature(150.0, None, None), Some(None));
        assert_eq!(filter_temperature(f64::NAN, None, None), Some(None));
        assert_eq!(filter_temperature(f64::INFINITY, None, None), Some(None));

        let first = filter_temperature(60.0, None, None)
            .expect("valid")
            .expect("in range");
        assert_eq!(first, (60.0, 0.0));

        let second = filter_temperature(70.0, Some(60.0), Some(60.0))
            .expect("valid")
            .expect("in range");
        let expected_filtered = 60.0 * 0.72 + 70.0 * 0.28;
        assert!((second.0 - expected_filtered).abs() < 1e-9);
        assert!((second.1 - (expected_filtered - 60.0)).abs() < 1e-9);
    }

    #[test]
    fn should_apply_rpm_enforces_hysteresis_and_stale_window() {
        let base = 639_000_000_000_000_000i64;
        let twenty_sec = 20 * TICKS_PER_SECOND;
        // First apply (last_applied_rpm < 0) always applies.
        assert_eq!(
            should_apply_rpm(-1, 1100, base, base + TICKS_PER_SECOND, twenty_sec),
            Some(true)
        );
        // Delta < 75 within 20s does not apply.
        assert_eq!(
            should_apply_rpm(1100, 1174, base, base + 10 * TICKS_PER_SECOND, twenty_sec),
            Some(false)
        );
        // Delta >= 75 applies immediately.
        assert_eq!(
            should_apply_rpm(1100, 1175, base, base + TICKS_PER_SECOND, twenty_sec),
            Some(true)
        );
        assert_eq!(
            should_apply_rpm(1175, 1100, base, base + TICKS_PER_SECOND, twenty_sec),
            Some(true)
        );
        // Stale >= 20s applies even with zero delta.
        assert_eq!(
            should_apply_rpm(1100, 1100, base, base + twenty_sec, twenty_sec),
            Some(true)
        );
        // Backwards clock jump triggers stale apply.
        assert_eq!(
            should_apply_rpm(1100, 1100, base, base - TICKS_PER_SECOND, twenty_sec),
            Some(true)
        );
        // Invalid ticks return None.
        assert_eq!(should_apply_rpm(1100, 1100, -1, base, twenty_sec), None);
    }

    #[test]
    fn under_target_self_heal_requires_three_consecutive_votes() {
        // Exactly at margin (target - 220) is NOT strictly less.
        assert_eq!(
            evaluate_under_target_self_heal(1400.0, 1620, 2),
            Some((0, false))
        );
        assert_eq!(
            evaluate_under_target_self_heal(1399.9, 1620, 0),
            Some((1, false))
        );
        assert_eq!(
            evaluate_under_target_self_heal(1399.9, 1620, 1),
            Some((2, false))
        );
        assert_eq!(
            evaluate_under_target_self_heal(1399.9, 1620, 2),
            Some((3, true))
        );
        assert_eq!(evaluate_under_target_self_heal(f64::NAN, 1620, 0), None);
    }

    #[test]
    fn tooltip_rpm_rounds_to_nearest_15_with_ties_to_even() {
        assert_eq!(round_tooltip_rpm(0.0), Some(0));
        // 7.5 / 15 = 0.5 -> ties to even -> 0
        assert_eq!(round_tooltip_rpm(7.5), Some(0));
        // 22.5 / 15 = 1.5 -> ties to even -> 2 * 15 = 30
        assert_eq!(round_tooltip_rpm(22.5), Some(30));
        // 1620 -> 1620
        assert_eq!(round_tooltip_rpm(1620.0), Some(1620));
        assert_eq!(round_tooltip_rpm(f64::NAN), None);
    }

    #[test]
    fn loop_delay_follows_exact_priority_order() {
        assert_eq!(compute_loop_delay_ms(Some(70.0), false, false, true), 1000);
        assert_eq!(compute_loop_delay_ms(Some(69.9), true, false, true), 1500);
        assert_eq!(compute_loop_delay_ms(None, true, true, true), 1500);
        assert_eq!(compute_loop_delay_ms(None, false, true, true), 2000);
        assert_eq!(compute_loop_delay_ms(None, false, false, true), 5000);
        assert_eq!(compute_loop_delay_ms(None, false, false, false), 3000);
    }

    #[test]
    fn heartbeat_parser_matches_dotnet_o_utc_ticks_and_rejects_malformed() {
        // 2026-10-26T21:00:00.0000000Z in .NET DateTime.Ticks:
        // Verify via known epoch: 1970-01-01T00:00:00.0000000Z = 621_355_968_000_000_000
        let (pid_epoch, ticks_epoch) =
            parse_heartbeat_bytes(b"42|1970-01-01T00:00:00.0000000Z").expect("epoch valid");
        assert_eq!(pid_epoch, 42);
        assert_eq!(ticks_epoch, 621_355_968_000_000_000);

        // Leap day 2024-02-29 valid; non-leap 2025-02-29 invalid.
        assert!(parse_heartbeat_bytes(b"123|2024-02-29T12:34:56.1234567Z").is_some());
        assert!(parse_heartbeat_bytes(b"123|2025-02-29T12:34:56.1234567Z").is_none());

        // Matches RunFanHeartbeatInputSmoke invalid fixtures.
        let invalid_cases: &[&[u8]] = &[
            b"12345",
            b"0|2026-10-26T21:00:00.0000000Z",
            b"-1|2026-10-26T21:00:00.0000000Z",
            b"not-a-pid|2026-10-26T21:00:00.0000000Z",
            b"12345|not-a-date",
            b"12345|2026-10-26T21:00:00.0000000Z|injected",
            b"12345|2026-10-26T21:00:00.0000000Z\n",
            b"12345|2026-10-26T21:00:00.0000000+00:00",
            b"12345|0001-01-01T00:00:00.0000000Z",
            &[0xFF, 0xFE, 0x00],
            &[b'7'; 97],
        ];
        for case in invalid_cases {
            assert_eq!(
                parse_heartbeat_bytes(case),
                None,
                "should reject {:?}",
                case
            );
        }
    }

    #[test]
    fn heartbeat_evidence_freshness_rejects_touched_stale_and_future() {
        let base = parse_iso8601_o_utc_ticks(b"2026-10-26T21:00:00.0000000Z").expect("valid");
        let max_age = 30 * TICKS_PER_SECOND;

        // Valid fresh evidence.
        assert_eq!(
            is_heartbeat_evidence_fresh(
                base + TICKS_PER_SECOND,
                base,
                base + 10 * TICKS_PER_SECOND,
                max_age
            ),
            Some(true)
        );
        // Touched file with 5-minute-old payload must be rejected.
        assert_eq!(
            is_heartbeat_evidence_fresh(
                base + TICKS_PER_SECOND,
                base - 300 * TICKS_PER_SECOND,
                base + 10 * TICKS_PER_SECOND,
                max_age
            ),
            Some(false)
        );
        // Future embedded timestamp must be rejected.
        assert_eq!(
            is_heartbeat_evidence_fresh(
                base + TICKS_PER_SECOND,
                base + 120 * TICKS_PER_SECOND,
                base + 10 * TICKS_PER_SECOND,
                max_age
            ),
            Some(false)
        );
        // Reported slightly ahead of file write within 2s tolerance is allowed; >2s rejected.
        assert_eq!(
            is_heartbeat_evidence_fresh(
                base,
                base + 2 * TICKS_PER_SECOND,
                base + 2 * TICKS_PER_SECOND,
                max_age
            ),
            Some(true)
        );
        assert_eq!(
            is_heartbeat_evidence_fresh(
                base,
                base + 2 * TICKS_PER_SECOND + 1,
                base + 3 * TICKS_PER_SECOND,
                max_age
            ),
            Some(false)
        );
    }

    #[test]
    fn allowed_agent_process_name_matches_case_insensitively() {
        let to_u16 = |s: &str| -> Vec<u16> { s.encode_utf16().collect() };
        assert!(is_allowed_agent_process_units(&to_u16(
            "SpankyhoOptimizer.RuntimeHost"
        )));
        assert!(is_allowed_agent_process_units(&to_u16(
            "spankyhooptimizer.runtimehost"
        )));
        assert!(is_allowed_agent_process_units(&to_u16("SpankyhoOptimizer")));
        assert!(is_allowed_agent_process_units(&to_u16("SPANKYHOOPTIMIZER")));
        assert!(!is_allowed_agent_process_units(&to_u16("notepad")));
        assert!(!is_allowed_agent_process_units(&to_u16(
            "SpankyhoOptimizer.exe"
        )));
    }

    #[test]
    fn health_telemetry_sanitization_matches_csharp_rules() {
        assert_eq!(
            sanitize_health_telemetry(Some(55.4), 42.25),
            (Some(55.4), 42.2)
        );
        assert_eq!(sanitize_health_telemetry(Some(5.0), 100.0), (None, 100.0));
        assert_eq!(sanitize_health_telemetry(Some(150.0), -0.1), (None, -1.0));
        assert_eq!(
            sanitize_health_telemetry(Some(f64::NAN), 100.1),
            (None, -1.0)
        );
        assert_eq!(sanitize_health_telemetry(None, f64::NAN), (None, -1.0));
    }

    #[test]
    fn ffi_entry_points_handle_null_and_invalid_flags_safely() {
        assert_eq!(
            spanky_fan_profile_clamp_initial_rpms(
                1100,
                2100,
                std::ptr::null_mut(),
                std::ptr::null_mut()
            ),
            -1
        );
        assert_eq!(
            spanky_fan_profile_compute_loop_delay_ms(2, 50.0, 0, 0, 0),
            -1
        );
        assert_eq!(
            spanky_fan_watchdog_parse_heartbeat_bytes(
                std::ptr::null(),
                10,
                std::ptr::null_mut(),
                std::ptr::null_mut()
            ),
            -1
        );
        assert_eq!(
            spanky_fan_watchdog_is_allowed_agent_process_name(std::ptr::null()),
            0
        );
    }
}
