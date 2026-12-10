//! Pure orchestration, freshness, classification, and state-transition rules
//! for TweakEngine.cs and TweakEngine.Part03.cs (Wave 12, ABI 0x000D9000).
//!
//! Kept strictly disjoint from `tweak_engine_rules.rs` (Part02).

use std::panic::catch_unwind;


use crate::bounded_utf16_or_empty;


const MAX_DATE_TICKS: i64 = 3_155_378_975_999_999_999;

const MAX_MESSAGE_UNITS: usize = 4_096;

const MAX_REASON_UNITS: usize = 256;

/// Mirrors `SpankyhoOptimizer.Models.TweakExecutionState`.
pub(crate) const CORE_EXEC_UNSUPPORTED: i32 = 0;

pub(crate) const CORE_EXEC_NOT_APPLIED: i32 = 1;

pub(crate) const CORE_EXEC_APPLIED: i32 = 2;

pub(crate) const CORE_EXEC_FAILED: i32 = 3;

pub(crate) const CORE_EXEC_REQUIRES_RESTART: i32 = 4;

pub(crate) const CORE_EXEC_REQUIRES_ELEVATION: i32 = 5;

pub(crate) const INVALIDATE_UNSUPPORTED: i32 = 0;

pub(crate) const INVALIDATE_REQUIRES_ELEVATION: i32 = 1;

pub(crate) const INVALIDATE_FAILED: i32 = 2;

pub(crate) const ROLLBACK_FLAG_MATCHED_PREVIOUS: i32 = 1 << 0;

pub(crate) const ROLLBACK_FLAG_SYNC_PENDING: i32 = 1 << 1;

pub(crate) const RESTORE_RESYNC_FLAG_USER_RESTAGED: i32 = 1 << 0;

pub(crate) const RESTORE_RESYNC_FLAG_SYNC_PENDING: i32 = 1 << 1;

pub(crate) const RESTORE_RESYNC_FLAG_CANCELLED_STATUS: i32 = 1 << 2;

const VERIFY_RETRY_DELAYS_MS: [i32; 4] = [0, 220, 650, 1450];

mod part1;
mod part2;

#[allow(unused_imports)]
pub use part1::{
    spanky_tweak_core_classify_detect_transition, spanky_tweak_core_classify_invalidation,
    spanky_tweak_core_command_parallelism, spanky_tweak_core_is_detection_fresh,
    spanky_tweak_core_is_elevation_error,
};
#[allow(unused_imports)]
pub use part2::{
    spanky_tweak_core_apply_intent_is_current, spanky_tweak_core_classify_restore_resync,
    spanky_tweak_core_classify_rollback_outcome,
    spanky_tweak_core_should_sync_pending_on_actual_resync,
    spanky_tweak_core_should_use_elevated_worker, spanky_tweak_core_verify_retry_delay_ms,
};
#[cfg(test)]
mod tests;
