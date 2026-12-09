//! The shared decision context compute: confidence, interval, allowance and
//! the reason code that goes with them.

use super::publish::spanky_ai_published_eligible;
use super::{
    KIND_UTC, R_GAME, R_HIGH_LOAD, R_INTERACTIVE, R_INVALID_LOAD, R_INVALID_TIMESTAMP,
    R_ROUNDED_BOUNDARY, R_SELF_PRESSURE, R_SELF_TELEMETRY, R_STABLE, R_STABLE_WINDOW,
    R_UNKNOWN_WORKLOAD, R_USER_ACTIVITY, TICKS_PER_SECOND, WL_GAME, WL_INTERACTIVE, WL_UNKNOWN,
    valid_workload,
};
use crate::net_semantics::round_digits;

/// Pure computation of AiSharedDecisionContextService.Update. Publication/CAS
/// ordering stays managed. Writes confidence, interval, allow, rounded load,
/// rounded pressure and a reason code. 0 success, -1 invalid arguments.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_decision_compute(
    workload: i32,
    real_idle: u8,
    game_active: u8,
    load_percent: f64,
    now_ticks: i64,
    now_kind: u8,
    health_present: u8,
    health_ticks: i64,
    health_kind: u8,
    health_pressure: f64,
    health_interval: i32,
    require_fresh_self_health: u8,
    trusted_overhead: u8,
    out_confidence: *mut i32,
    out_interval: *mut i32,
    out_allow: *mut u8,
    out_rounded_load: *mut f64,
    out_rounded_pressure: *mut f64,
    out_reason: *mut u8,
) -> i32 {
    if !valid_workload(workload)
        || out_confidence.is_null()
        || out_interval.is_null()
        || out_allow.is_null()
        || out_rounded_load.is_null()
        || out_rounded_pressure.is_null()
        || out_reason.is_null()
    {
        return -1;
    }
    let utc_timestamp = now_kind == KIND_UTC && now_ticks != 0;
    let health_fresh = utc_timestamp
        && health_present != 0
        && health_kind == KIND_UTC
        && health_ticks <= now_ticks
        && now_ticks - health_ticks <= 300 * TICKS_PER_SECOND;
    let mut pressure = if health_fresh { health_pressure } else { 0.0 };
    if !pressure.is_finite() || !(0.0..=10.0).contains(&pressure) {
        pressure = 10.0;
    }
    let mut interval = if health_fresh { health_interval } else { 60 };
    if health_fresh && !(45..=240).contains(&interval) {
        interval = 240;
    }
    let mut confidence: i32 = 100;
    let mut reason = R_STABLE;
    let load_valid = load_percent.is_finite() && (0.0..=100.0).contains(&load_percent);

    if workload == WL_GAME || workload == WL_INTERACTIVE {
        confidence -= 35;
        reason = R_INTERACTIVE;
    }
    if game_active != 0 {
        confidence -= 30;
        reason = R_GAME;
    }
    if real_idle == 0 {
        confidence -= 15;
        reason = R_USER_ACTIVITY;
    }
    if load_percent >= 70.0 {
        confidence -= 20;
        reason = R_HIGH_LOAD;
    } else if load_percent >= 40.0 {
        confidence -= 8;
    }
    if pressure >= 1.15 {
        confidence -= 35;
        reason = R_SELF_PRESSURE;
    } else if pressure >= 0.70 {
        confidence -= 10;
    }
    if workload == WL_UNKNOWN {
        confidence = 0;
        reason = R_UNKNOWN_WORKLOAD;
    }
    if !load_valid {
        confidence = 0;
        reason = R_INVALID_LOAD;
    }
    if !utc_timestamp {
        confidence = 0;
        reason = R_INVALID_TIMESTAMP;
    }
    if require_fresh_self_health != 0 && trusted_overhead == 0 {
        confidence = 0;
        reason = R_SELF_TELEMETRY;
    }
    confidence = confidence.clamp(0, 100);

    let rounded_load = if load_valid {
        round_digits(load_percent, 1)
    } else {
        -1.0
    };
    let rounded_pressure = round_digits(pressure, 1);
    let allow = spanky_ai_published_eligible(
        workload,
        confidence,
        real_idle,
        game_active,
        rounded_load,
        rounded_pressure,
    ) == 1;
    let resolved_reason = if allow {
        R_STABLE_WINDOW
    } else if reason == R_STABLE {
        R_ROUNDED_BOUNDARY
    } else {
        reason
    };

    *out_confidence = confidence;
    *out_interval = interval;
    *out_allow = u8::from(allow);
    *out_rounded_load = rounded_load;
    *out_rounded_pressure = rounded_pressure;
    *out_reason = resolved_reason;
    0
}
