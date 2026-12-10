//! Pure tweak batch history retention, pruning, synthetic-item filtering,
//! restore-state summarization, and overview batch ordering rules.
//!
//! Mirrors the stateless logic in `Services/TweakBatchHistoryService.cs`
//! with zero filesystem, JSON, or registry side effects.

use std::panic::{catch_unwind, AssertUnwindSafe};


use crate::read_bounded_utf16_units;


const MAX_TEXT_UNITS: usize = 4_096;

/// Default maximum retained tweak history batches (`TweakBatchHistoryService.AddAsync`).
pub const TWEAK_HISTORY_MAX_BATCHES: i32 = 120;

#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct TweakBatchSortKey {
    pub original_index: i32,
    pub _reserved: i32,
    pub utc_ticks: i64,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct TweakBatchRestoreSummary {
    pub item_count: i32,
    pub restored_count: i32,
    pub failed_count: i32,
    pub completely_restored: u8,
    pub _reserved: [u8; 3],
}

#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct OverviewCacheProbe {
    pub observed_write_utc_ticks: i64,
    pub cached_overview_write_utc_ticks: i64,
    pub cached_list_write_utc_ticks: i64,
    pub requested_max_recent: i32,
    pub cached_max_recent: i32,
    pub requested_max_batches: i32,
    pub cached_max_batches: i32,
    pub has_overview_cache: u8,
    pub has_list_cache: u8,
    pub _reserved: [u8; 6],
}

mod part1;
mod part2;

#[allow(unused_imports)]
pub(crate) use part1::{
    can_reuse_overview_cache, clamp_limit, effective_state, is_synthetic_item,
    retention_keep_count, summarize_restore_flags,
};
#[allow(unused_imports)]
pub use part1::{spanky_tweak_history_clamp_limit, spanky_tweak_history_retention_keep_count};
#[allow(unused_imports)]
pub use part2::{
    spanky_tweak_history_can_reuse_overview_cache, spanky_tweak_history_effective_state,
    spanky_tweak_history_is_synthetic_item, spanky_tweak_history_order_batches_desc,
    spanky_tweak_history_summarize_restore,
};
#[cfg(test)]
mod tests;
