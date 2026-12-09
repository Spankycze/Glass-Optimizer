use super::workload::allows_automation;
use super::*;

/// Everything measured before the phase decision, gathered once so each rule is
/// a plain predicate over one argument.
pub(super) struct EngineInput {
    pub(super) context_present: u8,
    pub(super) context_ticks: i64,
    pub(super) context_kind: u8,
    pub(super) workload: i32,
    pub(super) real_idle: u8,
    pub(super) game_active: u8,
    pub(super) load_percent: f64,
    pub(super) self_pressure: f64,
    pub(super) maintenance_interval_seconds: i32,
    pub(super) confidence: i32,
    pub(super) allow_background_mutation: u8,
    pub(super) now_ticks: i64,
    pub(super) now_kind: u8,
    pub(super) experiment_active: u8,
}

pub(super) struct PhaseOutcome {
    pub(super) phase: i32,
    pub(super) confidence: i32,
    pub(super) interval: i32,
    pub(super) reason: u8,
}

impl PhaseOutcome {
    fn refused(interval: i32, reason: u8) -> PhaseOutcome {
        PhaseOutcome {
            phase: 0,
            confidence: 0,
            interval,
            reason,
        }
    }
}

type PhaseRule = fn(&EngineInput) -> Option<(i32, u8)>;

/// Ordered protection rules; the first match wins and every match blocks
/// automation with phase 1 except the measured window.
const PHASE_RULES: [PhaseRule; 5] = [
    system_pressure_rule,
    user_protected_rule,
    foreground_protected_rule,
    experiment_rule,
    measured_window_rule,
];

pub(super) fn engine_outputs_ok(
    out_phase: *mut i32,
    out_confidence: *mut i32,
    out_interval: *mut i32,
    out_reason: *mut u8,
) -> bool {
    !(out_phase.is_null()
        || out_confidence.is_null()
        || out_interval.is_null()
        || out_reason.is_null())
}

pub(super) fn engine_outcome(input: &EngineInput) -> PhaseOutcome {
    if context_is_stale(input) {
        return PhaseOutcome::refused(60, R_STALE_CONTEXT);
    }
    if !metadata_valid(input) {
        return PhaseOutcome::refused(240, R_INVALID_METADATA);
    }
    if !telemetry_valid(input) {
        return PhaseOutcome::refused(240, R_INVALID_TELEMETRY);
    }
    let (phase, reason) = engine_phase(input);
    PhaseOutcome {
        phase,
        confidence: input.confidence,
        interval: input.maintenance_interval_seconds.clamp(45, 240),
        reason,
    }
}

fn context_is_stale(input: &EngineInput) -> bool {
    input.context_present == 0
        || input.now_kind != KIND_UTC
        || input.context_kind != KIND_UTC
        || input.context_ticks > input.now_ticks
        || input.now_ticks - input.context_ticks > 15 * TICKS_PER_SECOND
}

fn metadata_valid(input: &EngineInput) -> bool {
    (0..=100).contains(&input.confidence)
        && (45..=240).contains(&input.maintenance_interval_seconds)
}

fn telemetry_valid(input: &EngineInput) -> bool {
    input.load_percent.is_finite()
        && (0.0..=100.0).contains(&input.load_percent)
        && input.self_pressure.is_finite()
        && (0.0..=10.0).contains(&input.self_pressure)
}

fn engine_phase(input: &EngineInput) -> (i32, u8) {
    for rule in PHASE_RULES {
        if let Some(verdict) = rule(input) {
            return verdict;
        }
    }
    (1, R_PASSTHROUGH)
}

fn system_pressure_rule(input: &EngineInput) -> Option<(i32, u8)> {
    let pressured = input.self_pressure >= 1.15 || input.load_percent >= 70.0;
    pressured.then_some((1, R_SYSTEM_PRESSURE))
}

fn user_protected_rule(input: &EngineInput) -> Option<(i32, u8)> {
    (input.real_idle == 0).then_some((1, R_USER_PROTECTED))
}

fn foreground_protected_rule(input: &EngineInput) -> Option<(i32, u8)> {
    let blocked =
        input.game_active != 0 || input.workload == WL_GAME || input.workload == WL_INTERACTIVE;
    blocked.then_some((1, R_FOREGROUND_PROTECTED))
}

fn experiment_rule(input: &EngineInput) -> Option<(i32, u8)> {
    (input.experiment_active != 0).then_some((1, R_EXPERIMENT_ACTIVE))
}

fn measured_window_rule(input: &EngineInput) -> Option<(i32, u8)> {
    let measured = input.allow_background_mutation != 0
        && input.confidence >= 72
        && allows_automation(input.workload);
    measured.then_some((2, R_MEASURED_WINDOW))
}
