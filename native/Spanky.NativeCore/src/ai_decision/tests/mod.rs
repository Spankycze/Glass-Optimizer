//! Unit tests for the AI decision core, one module per production seam they
//! cover; the shared ABI fixtures live here.

use super::engine::spanky_ai_decision_compute;
use super::phases::spanky_ai_engine2_evaluate;
use super::*;

mod compute;
mod phases;

const SECOND: i64 = TICKS_PER_SECOND;
const NOW: i64 = 1_000 * SECOND;

#[derive(Clone, Copy)]
struct Inputs {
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
}

#[derive(Debug, PartialEq)]
struct Outputs {
    confidence: i32,
    interval: i32,
    allow: u8,
    rounded_load: f64,
    rounded_pressure: f64,
    reason: u8,
}

impl Inputs {
    /// An idle workload with a fresh, in-range self-health sample.
    fn healthy() -> Self {
        Self {
            workload: WL_IDLE,
            real_idle: 1,
            game_active: 0,
            load_percent: 10.0,
            now_ticks: NOW,
            now_kind: KIND_UTC,
            health_present: 1,
            health_ticks: NOW - SECOND,
            health_kind: KIND_UTC,
            health_pressure: 0.2,
            health_interval: 60,
            require_fresh_self_health: 0,
            trusted_overhead: 0,
        }
    }

    fn run(self) -> (i32, Outputs) {
        let mut out = Outputs {
            confidence: -1,
            interval: -1,
            allow: 255,
            rounded_load: -2.0,
            rounded_pressure: -2.0,
            reason: 255,
        };
        let code = unsafe {
            spanky_ai_decision_compute(
                self.workload,
                self.real_idle,
                self.game_active,
                self.load_percent,
                self.now_ticks,
                self.now_kind,
                self.health_present,
                self.health_ticks,
                self.health_kind,
                self.health_pressure,
                self.health_interval,
                self.require_fresh_self_health,
                self.trusted_overhead,
                &mut out.confidence,
                &mut out.interval,
                &mut out.allow,
                &mut out.rounded_load,
                &mut out.rounded_pressure,
                &mut out.reason,
            )
        };
        (code, out)
    }
}

#[derive(Clone, Copy)]
struct PhaseInputs {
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
}

#[derive(Debug, PartialEq)]
struct PhaseOutputs {
    phase: i32,
    confidence: i32,
    interval: i32,
    reason: u8,
}

impl PhaseInputs {
    /// A quiet background workload with a fresh context and a confident policy.
    fn quiet() -> Self {
        Self {
            context_present: 1,
            context_ticks: NOW - SECOND,
            context_kind: KIND_UTC,
            workload: WL_BACKGROUND,
            real_idle: 1,
            game_active: 0,
            load_percent: 10.0,
            self_pressure: 0.2,
            maintenance_interval_seconds: 60,
            confidence: 80,
            allow_background_mutation: 1,
            now_ticks: NOW,
            now_kind: KIND_UTC,
            experiment_active: 0,
        }
    }

    fn run(self) -> (i32, PhaseOutputs) {
        let mut out = PhaseOutputs {
            phase: -1,
            confidence: -1,
            interval: -1,
            reason: 255,
        };
        let code = unsafe {
            spanky_ai_engine2_evaluate(
                self.context_present,
                self.context_ticks,
                self.context_kind,
                self.workload,
                self.real_idle,
                self.game_active,
                self.load_percent,
                self.self_pressure,
                self.maintenance_interval_seconds,
                self.confidence,
                self.allow_background_mutation,
                self.now_ticks,
                self.now_kind,
                self.experiment_active,
                &mut out.phase,
                &mut out.confidence,
                &mut out.interval,
                &mut out.reason,
            )
        };
        (code, out)
    }
}
