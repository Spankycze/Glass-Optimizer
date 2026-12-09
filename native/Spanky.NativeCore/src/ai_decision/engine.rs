//! The shared decision context compute: confidence, interval, allowance and
//! the reason code that goes with them.

use super::publish::spanky_ai_published_eligible;
use super::{
    valid_workload, KIND_UTC, R_GAME, R_HIGH_LOAD, R_INTERACTIVE, R_INVALID_LOAD,
    R_INVALID_TIMESTAMP, R_ROUNDED_BOUNDARY, R_SELF_PRESSURE, R_SELF_TELEMETRY, R_STABLE,
    R_STABLE_WINDOW, R_UNKNOWN_WORKLOAD, R_USER_ACTIVITY, TICKS_PER_SECOND, WL_GAME,
    WL_INTERACTIVE, WL_UNKNOWN,
};
use crate::net_semantics::round_digits;

/// A trusted self-health sample is at most five minutes older than now.
const MAX_HEALTH_AGE_TICKS: i64 = 300 * TICKS_PER_SECOND;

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
        || !outputs_present(
            out_confidence,
            out_interval,
            out_allow,
            out_rounded_load,
            out_rounded_pressure,
            out_reason,
        )
    {
        return -1;
    }

    let utc_timestamp = has_utc_timestamp(now_ticks, now_kind);
    let health_fresh = health_is_fresh(
        utc_timestamp,
        health_present,
        health_kind,
        health_ticks,
        now_ticks,
    );
    let pressure = fresh_pressure(health_fresh, health_pressure);
    let interval = fresh_interval(health_fresh, health_interval);
    let load_valid = load_percent.is_finite() && (0.0..=100.0).contains(&load_percent);

    let (mut confidence, mut reason) =
        base_decision(workload, game_active, real_idle, load_percent, pressure);
    if let Some(overridden) = zeroed_reason(
        workload,
        load_valid,
        utc_timestamp,
        require_fresh_self_health,
        trusted_overhead,
    ) {
        confidence = 0;
        reason = overridden;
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

    *out_confidence = confidence;
    *out_interval = interval;
    *out_allow = u8::from(allow);
    *out_rounded_load = rounded_load;
    *out_rounded_pressure = rounded_pressure;
    *out_reason = resolved_reason(allow, reason);
    0
}

fn outputs_present(
    out_confidence: *mut i32,
    out_interval: *mut i32,
    out_allow: *mut u8,
    out_rounded_load: *mut f64,
    out_rounded_pressure: *mut f64,
    out_reason: *mut u8,
) -> bool {
    !out_confidence.is_null()
        && !out_interval.is_null()
        && !out_allow.is_null()
        && !out_rounded_load.is_null()
        && !out_rounded_pressure.is_null()
        && !out_reason.is_null()
}

fn has_utc_timestamp(now_ticks: i64, now_kind: u8) -> bool {
    now_kind == KIND_UTC && now_ticks != 0
}

fn health_is_fresh(
    utc_timestamp: bool,
    health_present: u8,
    health_kind: u8,
    health_ticks: i64,
    now_ticks: i64,
) -> bool {
    utc_timestamp
        && health_present != 0
        && health_kind == KIND_UTC
        && health_ticks <= now_ticks
        && now_ticks - health_ticks <= MAX_HEALTH_AGE_TICKS
}

/// An unusable self-health sample contributes no pressure; a fresh sample that
/// is out of range fails closed at the ceiling.
fn fresh_pressure(fresh: bool, health_pressure: f64) -> f64 {
    if !fresh {
        return 0.0;
    }
    if health_pressure.is_finite() && (0.0..=10.0).contains(&health_pressure) {
        health_pressure
    } else {
        10.0
    }
}

/// Without fresh self-health the standard minute cadence applies; a fresh
/// sample outside the supported range falls back to the slowest one.
fn fresh_interval(fresh: bool, health_interval: i32) -> i32 {
    if !fresh {
        return 60;
    }
    if (45..=240).contains(&health_interval) {
        health_interval
    } else {
        240
    }
}

/// Interactive, game and user-activity penalties; the last one that fires
/// decides the reason.
fn activity_penalty(workload: i32, game_active: u8, real_idle: u8) -> (i32, u8) {
    let mut penalty = 0;
    let mut reason = R_STABLE;
    if workload == WL_GAME || workload == WL_INTERACTIVE {
        penalty += 35;
        reason = R_INTERACTIVE;
    }
    if game_active != 0 {
        penalty += 30;
        reason = R_GAME;
    }
    if real_idle == 0 {
        penalty += 15;
        reason = R_USER_ACTIVITY;
    }
    (penalty, reason)
}

fn load_penalty(load_percent: f64) -> (i32, Option<u8>) {
    if load_percent >= 70.0 {
        (20, Some(R_HIGH_LOAD))
    } else if load_percent >= 40.0 {
        (8, None)
    } else {
        (0, None)
    }
}

fn pressure_penalty(pressure: f64) -> (i32, Option<u8>) {
    if pressure >= 1.15 {
        (35, Some(R_SELF_PRESSURE))
    } else if pressure >= 0.70 {
        (10, None)
    } else {
        (0, None)
    }
}

/// Confidence and reason from the workload, activity, load and pressure
/// penalties, before the zeroing overrides.
fn base_decision(
    workload: i32,
    game_active: u8,
    real_idle: u8,
    load_percent: f64,
    pressure: f64,
) -> (i32, u8) {
    let (activity, activity_reason) = activity_penalty(workload, game_active, real_idle);
    let (load, load_reason) = load_penalty(load_percent);
    let (self_pressure, pressure_reason) = pressure_penalty(pressure);
    let confidence = 100 - (activity + load + self_pressure);
    let reason = pressure_reason.or(load_reason).unwrap_or(activity_reason);
    (confidence, reason)
}

/// The first override in this order wins, which is the last one the sequential
/// checks of the managed policy would have applied.
fn zeroed_reason(
    workload: i32,
    load_valid: bool,
    utc_timestamp: bool,
    require_fresh_self_health: u8,
    trusted_overhead: u8,
) -> Option<u8> {
    if require_fresh_self_health != 0 && trusted_overhead == 0 {
        Some(R_SELF_TELEMETRY)
    } else if !utc_timestamp {
        Some(R_INVALID_TIMESTAMP)
    } else if !load_valid {
        Some(R_INVALID_LOAD)
    } else if workload == WL_UNKNOWN {
        Some(R_UNKNOWN_WORKLOAD)
    } else {
        None
    }
}

fn resolved_reason(allow: bool, reason: u8) -> u8 {
    if allow {
        R_STABLE_WINDOW
    } else if reason == R_STABLE {
        R_ROUNDED_BOUNDARY
    } else {
        reason
    }
}
