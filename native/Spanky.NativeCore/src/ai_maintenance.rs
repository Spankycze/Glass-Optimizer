//! AI maintenance/opportunity policy core (NativeCore-only, fail-closed).
//!
//! Pure decision logic ported 1:1 from the managed maintenance policy layer.
//! Journal/dictionary data access stays in the C# facade; every ranking,
//! admission, cooldown and classification decision lives here. DateTime
//! values cross the ABI as (ticks, kind); kind 255 means a null nullable.
//! Reason/status strings are stable codes mapped back to text by C#.

const TPS: i64 = 10_000_000;
const MAX_ITEMS: u32 = 4096;
const ORDER_STACK_ITEMS: usize = 64;
const MAX_TEXT_UNITS: usize = 4096;
const KIND_NULL: u8 = 255;
const KIND_UTC: u8 = 1;

const MAX_QUIET_LOAD: f64 = 5.0;
const MIN_SAMPLE_GAP: i64 = 20 * TPS;
const MAX_SAMPLE_GAP: i64 = 300 * TPS;
const PROVEN_LIFETIME: i64 = 7 * 24 * 3600 * TPS;
const RECENT_USE_WINDOW: i64 = 24 * 3600 * TPS;
const MIN_PROVEN_BENEFIT: f64 = 0.20;
const STANDARD_OBSERVATION: i32 = 180;
const REQUIRED_PHASE_SAMPLES: i32 = 3;
const MAX_PHASE_SPREAD: f64 = 64.0;
const MAX_BASELINE_DRIFT: f64 = 128.0;
const MIN_OBSERVED_DIFF: f64 = 128.0;
const MIN_CONFIRMED_REGRESSION: f64 = 256.0;
const MAX_HISTORICAL_RAM: f64 = 16_777_216.0;
const OBS_SAMPLE_INTERVAL: i64 = 10 * 60 * TPS;
const OBS_MAX_GAP: i64 = 30 * 60 * TPS;
const OBS_LONG_WINDOW: i64 = 6 * 3600 * TPS;
const PROBE_MIN_INTERVAL: i64 = 2 * 60 * TPS;

const USAGE_IN_USE: i32 = 1;
const USAGE_CANDIDATE: i32 = 2;

// AiRuntimeBlockedSummaryPolicy.Category
const CAT_NONE: i32 = 0;
const CAT_UNAVAILABLE: i32 = 1;
const CAT_UNREADABLE: i32 = 2;
const CAT_PROTECTED: i32 = 3;
const CAT_OTHER: i32 = 4;

mod blocked;
mod cooldown;
mod danger;
mod evidence;
mod feedback;
mod measured;
mod observation;
mod observation_state;
mod ordering;
mod policy;
mod ram;
mod workload;

#[cfg(test)]
mod tests;
