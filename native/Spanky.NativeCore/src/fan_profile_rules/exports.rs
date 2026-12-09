//! `#[no_mangle]` C ABI wrappers for the fan profile and watchdog rules.

use std::panic::catch_unwind;

use crate::read_bounded_utf16_units;

use super::heartbeat::{
    is_allowed_agent_process_units, is_heartbeat_evidence_fresh, parse_heartbeat_bytes,
    MAX_HEARTBEAT_BYTES, MAX_PROCESS_NAME_UNITS,
};
use super::rules::{
    clamp_initial_rpms, compute_loop_delay_ms, evaluate_under_target_self_heal, filter_temperature,
    flag, round_tooltip_rpm, sanitize_health_telemetry, should_apply_rpm, step_rpm_channel,
};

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
