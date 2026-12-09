//! Phase decisions: the measured-trial gate on a phase and the engine2
//! evaluation that produces the phase, interval and reason.

use super::{
    allows_automation, valid_workload, KIND_UTC, R_EXPERIMENT_ACTIVE, R_FOREGROUND_PROTECTED,
    R_INVALID_METADATA, R_INVALID_TELEMETRY, R_MEASURED_WINDOW, R_PASSTHROUGH, R_STALE_CONTEXT,
    R_SYSTEM_PRESSURE, R_USER_PROTECTED, TICKS_PER_SECOND, WL_GAME, WL_INTERACTIVE,
};

/// A measured trial needs the mutation switch, a confident policy and a
/// workload the policy lets an automated pass act on.
const MIN_MEASURED_CONFIDENCE: i32 = 72;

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
        && confidence >= MIN_MEASURED_CONFIDENCE
        && real_idle != 0
        && game_active == 0
        && allows_automation(workload);
    i32::from(allowed)
}

/// Phase, confidence, interval and reason of one engine2 evaluation.
struct Decision {
    phase: i32,
    confidence: i32,
    interval: i32,
    reason: u8,
}

impl Decision {
    /// The passive phase: no maintenance, no confidence, and a cadence long
    /// enough for the environment to settle before the next sample.
    fn passive(interval: i32, reason: u8) -> Self {
        Self {
            phase: 0,
            confidence: 0,
            interval,
            reason,
        }
    }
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
        || !outputs_present(out_phase, out_confidence, out_interval, out_reason)
    {
        return -1;
    }
    let decision = evaluate(
        context_present,
        context_ticks,
        context_kind,
        now_ticks,
        now_kind,
        workload,
        real_idle,
        game_active,
        load_percent,
        self_pressure,
        maintenance_interval_seconds,
        confidence,
        allow_background_mutation,
        experiment_active,
    );
    *out_phase = decision.phase;
    *out_confidence = decision.confidence;
    *out_interval = decision.interval;
    *out_reason = decision.reason;
    0
}

fn outputs_present(
    out_phase: *mut i32,
    out_confidence: *mut i32,
    out_interval: *mut i32,
    out_reason: *mut u8,
) -> bool {
    !out_phase.is_null()
        && !out_confidence.is_null()
        && !out_interval.is_null()
        && !out_reason.is_null()
}

/// Freshness, metadata and telemetry in the order the managed policy checks
/// them, then the phase precedence.
#[allow(clippy::too_many_arguments)]
fn evaluate(
    context_present: u8,
    context_ticks: i64,
    context_kind: u8,
    now_ticks: i64,
    now_kind: u8,
    workload: i32,
    real_idle: u8,
    game_active: u8,
    load_percent: f64,
    self_pressure: f64,
    maintenance_interval_seconds: i32,
    confidence: i32,
    allow_background_mutation: u8,
    experiment_active: u8,
) -> Decision {
    if context_is_stale(
        context_present,
        context_ticks,
        context_kind,
        now_ticks,
        now_kind,
    ) {
        return Decision::passive(60, R_STALE_CONTEXT);
    }
    if !metadata_is_valid(confidence, maintenance_interval_seconds) {
        return Decision::passive(240, R_INVALID_METADATA);
    }
    if !telemetry_is_valid(load_percent, self_pressure) {
        return Decision::passive(240, R_INVALID_TELEMETRY);
    }
    let (phase, reason) = phase_and_reason(
        workload,
        real_idle,
        game_active,
        load_percent,
        self_pressure,
        confidence,
        allow_background_mutation,
        experiment_active,
    );
    Decision {
        phase,
        confidence,
        interval: maintenance_interval_seconds.clamp(45, 240),
        reason,
    }
}

/// A context older than fifteen seconds, from the future or not UTC cannot
/// describe the current phase.
fn context_is_stale(
    context_present: u8,
    context_ticks: i64,
    context_kind: u8,
    now_ticks: i64,
    now_kind: u8,
) -> bool {
    context_present == 0
        || now_kind != KIND_UTC
        || context_kind != KIND_UTC
        || context_ticks > now_ticks
        || now_ticks - context_ticks > 15 * TICKS_PER_SECOND
}

fn metadata_is_valid(confidence: i32, maintenance_interval_seconds: i32) -> bool {
    (0..=100).contains(&confidence) && (45..=240).contains(&maintenance_interval_seconds)
}

fn telemetry_is_valid(load_percent: f64, self_pressure: f64) -> bool {
    load_percent.is_finite()
        && (0.0..=100.0).contains(&load_percent)
        && self_pressure.is_finite()
        && (0.0..=10.0).contains(&self_pressure)
}

/// The first guard in this order decides the phase and its reason.
#[allow(clippy::too_many_arguments)]
fn phase_and_reason(
    workload: i32,
    real_idle: u8,
    game_active: u8,
    load_percent: f64,
    self_pressure: f64,
    confidence: i32,
    allow_background_mutation: u8,
    experiment_active: u8,
) -> (i32, u8) {
    if system_pressure(load_percent, self_pressure) {
        return (1, R_SYSTEM_PRESSURE);
    }
    if real_idle == 0 {
        return (1, R_USER_PROTECTED);
    }
    if foreground_protected(game_active, workload) {
        return (1, R_FOREGROUND_PROTECTED);
    }
    if experiment_active != 0 {
        return (1, R_EXPERIMENT_ACTIVE);
    }
    if measured_window_allowed(allow_background_mutation, confidence, workload) {
        return (2, R_MEASURED_WINDOW);
    }
    (1, R_PASSTHROUGH)
}

fn system_pressure(load_percent: f64, self_pressure: f64) -> bool {
    self_pressure >= 1.15 || load_percent >= 70.0
}

fn foreground_protected(game_active: u8, workload: i32) -> bool {
    game_active != 0 || workload == WL_GAME || workload == WL_INTERACTIVE
}

fn measured_window_allowed(allow_background_mutation: u8, confidence: i32, workload: i32) -> bool {
    allow_background_mutation != 0
        && confidence >= MIN_MEASURED_CONFIDENCE
        && allows_automation(workload)
}
