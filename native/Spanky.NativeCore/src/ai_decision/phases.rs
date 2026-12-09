//! Phase decisions: the measured-trial gate on a phase and the engine2
//! evaluation that produces the phase, interval and reason.

use super::{
    KIND_UTC, R_EXPERIMENT_ACTIVE, R_FOREGROUND_PROTECTED, R_INVALID_METADATA,
    R_INVALID_TELEMETRY, R_MEASURED_WINDOW, R_PASSTHROUGH, R_STALE_CONTEXT, R_SYSTEM_PRESSURE,
    R_USER_PROTECTED, TICKS_PER_SECOND, WL_GAME, WL_INTERACTIVE, allows_automation, valid_workload,
};

/// AiMaintenanceOpportunityPolicy.AllowsMeasuredTrial conjunction.
#[no_mangle]
pub extern "C" fn spanky_ai_allows_measured_trial(
    phase: i32,
    allow_background_mutation: u8,
    confidence: i32,
    real_idle: u8,
    game_active: u8,
    workload: i32,
) -> i32 {
    if !valid_workload(workload) || !(0..=2).contains(&phase) {
        return -1;
    }
    let allowed = phase == 2
        && allow_background_mutation != 0
        && confidence >= 72
        && real_idle != 0
        && game_active == 0
        && allows_automation(workload);
    i32::from(allowed)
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
        || out_phase.is_null()
        || out_confidence.is_null()
        || out_interval.is_null()
        || out_reason.is_null()
    {
        return -1;
    }
    let phase;
    let mut out_conf;
    let mut out_int;
    let reason;
    if context_present == 0
        || now_kind != KIND_UTC
        || context_kind != KIND_UTC
        || context_ticks > now_ticks
        || now_ticks - context_ticks > 15 * TICKS_PER_SECOND
    {
        phase = 0;
        reason = R_STALE_CONTEXT;
        out_conf = 0;
        out_int = 60;
    } else if !(0..=100).contains(&confidence)
        || !(45..=240).contains(&maintenance_interval_seconds)
    {
        phase = 0;
        reason = R_INVALID_METADATA;
        out_conf = 0;
        out_int = 240;
    } else {
        let interval = maintenance_interval_seconds.clamp(45, 240);
        out_conf = confidence;
        out_int = interval;
        if !load_percent.is_finite()
            || !(0.0..=100.0).contains(&load_percent)
            || !self_pressure.is_finite()
            || !(0.0..=10.0).contains(&self_pressure)
        {
            phase = 0;
            reason = R_INVALID_TELEMETRY;
            out_conf = 0;
            out_int = 240;
        } else if self_pressure >= 1.15 || load_percent >= 70.0 {
            phase = 1;
            reason = R_SYSTEM_PRESSURE;
        } else if real_idle == 0 {
            phase = 1;
            reason = R_USER_PROTECTED;
        } else if game_active != 0 || workload == WL_GAME || workload == WL_INTERACTIVE {
            phase = 1;
            reason = R_FOREGROUND_PROTECTED;
        } else if experiment_active != 0 {
            phase = 1;
            reason = R_EXPERIMENT_ACTIVE;
        } else if allow_background_mutation != 0 && confidence >= 72 && allows_automation(workload)
        {
            phase = 2;
            reason = R_MEASURED_WINDOW;
        } else {
            phase = 1;
            reason = R_PASSTHROUGH;
        }
    }
    *out_phase = phase;
    *out_confidence = out_conf;
    *out_interval = out_int;
    *out_reason = reason;
    0
}
