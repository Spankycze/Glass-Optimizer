use super::phases::{engine_outcome, engine_outputs_ok, EngineInput};
use super::publish::spanky_ai_published_eligible;
use super::signals::{
    decision_reason, decision_rounded_load, decision_tally, health_sample_fresh,
    normalized_interval, normalized_pressure, DecisionFrame,
};
use super::workload::valid_workload;
use super::*;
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
        || !decision_outputs_ok(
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
    let utc_timestamp = now_kind == KIND_UTC && now_ticks != 0;
    let load_valid = load_percent.is_finite() && (0.0..=100.0).contains(&load_percent);
    let health_fresh = health_sample_fresh(
        now_ticks,
        utc_timestamp,
        health_present,
        health_ticks,
        health_kind,
    );
    let pressure = normalized_pressure(health_fresh, health_pressure);
    let interval = normalized_interval(health_fresh, health_interval);
    let frame = DecisionFrame {
        workload,
        real_idle,
        game_active,
        load_percent,
        pressure,
        load_valid,
        utc_timestamp,
        require_fresh_self_health,
        trusted_overhead,
    };
    let (confidence, reason) = decision_tally(&frame);
    let rounded_load = decision_rounded_load(load_valid, load_percent);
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
    *out_reason = decision_reason(allow, reason);
    0
}

fn decision_outputs_ok(
    out_confidence: *mut i32,
    out_interval: *mut i32,
    out_allow: *mut u8,
    out_rounded_load: *mut f64,
    out_rounded_pressure: *mut f64,
    out_reason: *mut u8,
) -> bool {
    !(out_confidence.is_null()
        || out_interval.is_null()
        || out_allow.is_null()
        || out_rounded_load.is_null()
        || out_rounded_pressure.is_null()
        || out_reason.is_null())
}

/// AiEngine2DecisionPolicy.Evaluate. The experiment-coordinator flag is passed
/// in; reason code 255 tells the facade to pass through context.Reason.
/// 0 success, -1 invalid arguments.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_engine2_evaluate(
    context_present: u8,
    context_ticks: i64,
    context_kind: u8,
    workload: i32,
    real_idle: u8,
    game_active: u8,
    load_percent: f64,
    self_pressure: f64,
    maintenance_interval_seconds: i32,
    confidence: i32,
    allow_background_mutation: u8,
    now_ticks: i64,
    now_kind: u8,
    experiment_active: u8,
    out_phase: *mut i32,
    out_confidence: *mut i32,
    out_interval: *mut i32,
    out_reason: *mut u8,
) -> i32 {
    if !valid_workload(workload)
        || !engine_outputs_ok(out_phase, out_confidence, out_interval, out_reason)
    {
        return -1;
    }
    let input = EngineInput {
        context_present,
        context_ticks,
        context_kind,
        workload,
        real_idle,
        game_active,
        load_percent,
        self_pressure,
        maintenance_interval_seconds,
        confidence,
        allow_background_mutation,
        now_ticks,
        now_kind,
        experiment_active,
    };
    let outcome = engine_outcome(&input);
    *out_phase = outcome.phase;
    *out_confidence = outcome.confidence;
    *out_interval = outcome.interval;
    *out_reason = outcome.reason;
    0
}
