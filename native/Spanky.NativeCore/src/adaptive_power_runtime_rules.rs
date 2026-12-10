//! Pure decision, state-transition, status-classification and telemetry-scoring rules
//! for AdaptivePowerRuntimeService.
//! Power-mode hysteresis, EPP/Boost values, ownership commit/mutation checks and refresh
//! cadences remain in `ai_power.rs`.

use std::panic::catch_unwind;


const MAX_FAN_COUNT: usize = 256;

const COOLING_LIMIT_TEMP_C: f64 = 68.0;

const COOLING_LIMIT_MAX_FAN_RPM: i32 = 1850;

const COOLING_LIMIT_COOLDOWN_TICKS: i64 = 1_200_000_000; // 2 minutes in 100ns ticks
const DIAGNOSTICS_LOG_INTERVAL_TICKS: i64 = 300_000_000; // 30 seconds in 100ns ticks

const MODE_UNKNOWN: i32 = 0;

const MODE_IDLE: i32 = 1;

const MODE_BALANCED: i32 = 2;

const MODE_PERFORMANCE: i32 = 3;

pub(crate) const BLOCKER_KEEP_EXISTING: i32 = 0;

pub(crate) const BLOCKER_CPU_EVIDENCE_UNAVAILABLE: i32 = 1;

pub(crate) const BLOCKER_NONE: i32 = 2;

pub(crate) const BLOCKER_FORMAT_TOP_PROCESS: i32 = 3;

pub(crate) const TRANSITION_FLAG_ADAPTIVE: i32 = 1 << 0;

pub(crate) const TRANSITION_FLAG_SHOULD_ENTER: i32 = 1 << 1;

pub(crate) const TRANSITION_FLAG_MODE_CHANGING: i32 = 1 << 2;

pub(crate) const READBACK_FLAG_TARGET_EPP_CONFIRMED: i32 = 1 << 0;

pub(crate) const READBACK_FLAG_NATIVE_TRANSITION_VERIFIED: i32 = 1 << 1;

pub(crate) const STATUS_MODE_OBSERVATION_AI_OFF: i32 = 0;

pub(crate) const STATUS_MODE_OBSERVATION_NO_PLAN: i32 = 1;

pub(crate) const STATUS_MODE_OBSERVATION_EPP_UNVERIFIED: i32 = 2;

pub(crate) const STATUS_MODE_IDLE: i32 = 3;

pub(crate) const STATUS_MODE_BALANCED: i32 = 4;

pub(crate) const STATUS_MODE_PERFORMANCE: i32 = 5;

mod part1;
mod part2;

#[allow(unused_imports)]
pub use part1::{
    spanky_adaptive_power_classify_blocker, spanky_adaptive_power_evaluate_transition_gate,
};
#[allow(unused_imports)]
pub use part2::{
    spanky_adaptive_power_classify_apply_readback, spanky_adaptive_power_classify_status_mode,
    spanky_adaptive_power_evaluate_cooling_limit, spanky_adaptive_power_needs_ownership_check,
    spanky_adaptive_power_should_log_runtime_diagnostics,
};
#[cfg(test)]
mod tests;
