use super::*;
use crate::net_semantics::round_digits;

/// Inputs the published-decision tally looks at, gathered once so that each
/// signal stays a plain predicate over one argument.
pub(super) struct DecisionFrame {
    pub(super) workload: i32,
    pub(super) real_idle: u8,
    pub(super) game_active: u8,
    pub(super) load_percent: f64,
    pub(super) pressure: f64,
    pub(super) load_valid: bool,
    pub(super) utc_timestamp: bool,
    pub(super) require_fresh_self_health: u8,
    pub(super) trusted_overhead: u8,
}

struct Adjustment {
    penalty: i32,
    reason: Option<u8>,
}

type Signal = fn(&DecisionFrame) -> Option<Adjustment>;

/// Independent confidence penalties, applied in the order the managed policy
/// applies them; a later signal wins the reason code.
const SIGNALS: [Signal; 5] = [
    interactive_signal,
    game_signal,
    activity_signal,
    load_signal,
    pressure_signal,
];

const fn penalty(penalty: i32, reason: Option<u8>) -> Option<Adjustment> {
    Some(Adjustment { penalty, reason })
}

fn interactive_signal(frame: &DecisionFrame) -> Option<Adjustment> {
    if frame.workload == WL_GAME || frame.workload == WL_INTERACTIVE {
        return penalty(35, Some(R_INTERACTIVE));
    }
    None
}

fn game_signal(frame: &DecisionFrame) -> Option<Adjustment> {
    if frame.game_active != 0 {
        return penalty(30, Some(R_GAME));
    }
    None
}

fn activity_signal(frame: &DecisionFrame) -> Option<Adjustment> {
    if frame.real_idle == 0 {
        return penalty(15, Some(R_USER_ACTIVITY));
    }
    None
}

fn load_signal(frame: &DecisionFrame) -> Option<Adjustment> {
    if frame.load_percent >= 70.0 {
        return penalty(20, Some(R_HIGH_LOAD));
    }
    if frame.load_percent >= 40.0 {
        return penalty(8, None);
    }
    None
}

fn pressure_signal(frame: &DecisionFrame) -> Option<Adjustment> {
    if frame.pressure >= 1.15 {
        return penalty(35, Some(R_SELF_PRESSURE));
    }
    if frame.pressure >= 0.70 {
        return penalty(10, None);
    }
    None
}

/// Forced resets, highest precedence first: the managed policy assigns these in
/// the opposite order, so the last assignment there is the first check here.
fn forced_reason(frame: &DecisionFrame) -> Option<u8> {
    if frame.require_fresh_self_health != 0 && frame.trusted_overhead == 0 {
        return Some(R_SELF_TELEMETRY);
    }
    if !frame.utc_timestamp {
        return Some(R_INVALID_TIMESTAMP);
    }
    if !frame.load_valid {
        return Some(R_INVALID_LOAD);
    }
    if frame.workload == WL_UNKNOWN {
        return Some(R_UNKNOWN_WORKLOAD);
    }
    None
}

pub(super) fn decision_tally(frame: &DecisionFrame) -> (i32, u8) {
    let mut confidence: i32 = 100;
    let mut reason = R_STABLE;
    for signal in SIGNALS {
        let Some(adjustment) = signal(frame) else {
            continue;
        };
        confidence -= adjustment.penalty;
        if let Some(next) = adjustment.reason {
            reason = next;
        }
    }
    if let Some(forced) = forced_reason(frame) {
        confidence = 0;
        reason = forced;
    }
    (confidence.clamp(0, 100), reason)
}

pub(super) fn health_sample_fresh(
    now_ticks: i64,
    utc_timestamp: bool,
    health_present: u8,
    health_ticks: i64,
    health_kind: u8,
) -> bool {
    utc_timestamp
        && health_present != 0
        && health_kind == KIND_UTC
        && health_ticks <= now_ticks
        && now_ticks - health_ticks <= 300 * TICKS_PER_SECOND
}

pub(super) fn normalized_pressure(health_fresh: bool, health_pressure: f64) -> f64 {
    let pressure = if health_fresh { health_pressure } else { 0.0 };
    if pressure.is_finite() && (0.0..=10.0).contains(&pressure) {
        return pressure;
    }
    10.0
}

pub(super) fn normalized_interval(health_fresh: bool, health_interval: i32) -> i32 {
    if !health_fresh {
        return 60;
    }
    if (45..=240).contains(&health_interval) {
        return health_interval;
    }
    240
}

pub(super) fn decision_rounded_load(load_valid: bool, load_percent: f64) -> f64 {
    if load_valid {
        return round_digits(load_percent, 1);
    }
    -1.0
}

pub(super) fn decision_reason(allow: bool, reason: u8) -> u8 {
    if allow {
        return R_STABLE_WINDOW;
    }
    if reason == R_STABLE {
        return R_ROUNDED_BOUNDARY;
    }
    reason
}
