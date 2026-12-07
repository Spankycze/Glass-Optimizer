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

#[inline]
fn to_ascii_lower(unit: u16) -> u16 {
    if (b'A' as u16..=b'Z' as u16).contains(&unit) {
        unit + 32
    } else {
        unit
    }
}

fn equals_ascii_ignore_case(units: &[u16], needle: &str) -> bool {
    units.len() == needle.len()
        && units
            .iter()
            .zip(needle.bytes())
            .all(|(&u, b)| to_ascii_lower(u) == u16::from(b))
}

fn starts_with_ascii_ignore_case(units: &[u16], prefix: &str) -> bool {
    units.len() >= prefix.len()
        && units[..prefix.len()]
            .iter()
            .zip(prefix.bytes())
            .all(|(&u, b)| to_ascii_lower(u) == u16::from(b))
}

pub(crate) fn clamp_limit(requested: i32) -> i32 {
    requested.max(1)
}

pub(crate) fn retention_keep_count(total_count: i32, max_batches: i32) -> i32 {
    if total_count <= 0 {
        return 0;
    }
    let cap = if max_batches <= 0 {
        TWEAK_HISTORY_MAX_BATCHES
    } else {
        max_batches
    };
    total_count.min(cap)
}

/// Classifies whether a tweak history item is synthetic/smoke and must be
/// excluded from overview projections and sanitized out of stored history.
///
/// Mirrors:
/// `item.Section.Equals("smoke", OrdinalIgnoreCase) || item.Id.StartsWith("smoke.", OrdinalIgnoreCase)`.
///
/// Returns `None` when non-ASCII units appear in the checked positions so the
/// caller can fall back to CLR `OrdinalIgnoreCase`.
pub(crate) fn is_synthetic_item(section: &[u16], id: &[u16]) -> Option<bool> {
    if section.len() == 5 {
        if !section.iter().all(|&u| u < 0x0080) {
            return None;
        }
        if equals_ascii_ignore_case(section, "smoke") {
            return Some(true);
        }
    }

    if id.len() >= 6 {
        if !id[..6].iter().all(|&u| u < 0x0080) {
            return None;
        }
        if starts_with_ascii_ignore_case(id, "smoke.") {
            return Some(true);
        }
    }

    Some(false)
}

pub(crate) fn effective_state(
    batch_restored: bool,
    item_restored: bool,
    previous: bool,
    applied: bool,
) -> bool {
    if batch_restored || item_restored {
        previous
    } else {
        applied
    }
}

pub(crate) fn summarize_restore_flags(flags: &[u8]) -> Option<TweakBatchRestoreSummary> {
    let item_count = i32::try_from(flags.len()).ok()?;
    let mut restored_count = 0i32;
    let mut failed_count = 0i32;
    for &flag in flags {
        if flag != 0 {
            restored_count = restored_count.checked_add(1)?;
        } else {
            failed_count = failed_count.checked_add(1)?;
        }
    }
    Some(TweakBatchRestoreSummary {
        item_count,
        restored_count,
        failed_count,
        completely_restored: u8::from(failed_count == 0),
        _reserved: [0; 3],
    })
}

pub(crate) fn can_reuse_overview_cache(probe: &OverviewCacheProbe) -> bool {
    probe.has_overview_cache != 0
        && probe.has_list_cache != 0
        && probe.observed_write_utc_ticks == probe.cached_overview_write_utc_ticks
        && probe.observed_write_utc_ticks == probe.cached_list_write_utc_ticks
        && probe.requested_max_recent == probe.cached_max_recent
        && probe.requested_max_batches == probe.cached_max_batches
}

/// Clamps a requested history batch or recent-item limit to at least `1`.
#[no_mangle]
pub extern "C" fn spanky_tweak_history_clamp_limit(requested: i32) -> i32 {
    catch_unwind(|| clamp_limit(requested)).unwrap_or(1)
}

/// Returns how many leading batches to keep after inserting a new batch.
/// When `max_batches <= 0`, defaults to `TWEAK_HISTORY_MAX_BATCHES` (120).
#[no_mangle]
pub extern "C" fn spanky_tweak_history_retention_keep_count(
    total_count: i32,
    max_batches: i32,
) -> i32 {
    catch_unwind(|| retention_keep_count(total_count, max_batches)).unwrap_or(-1)
}

/// Evaluates whether a tweak batch item is synthetic/smoke (`section == "smoke"`
/// or `id` starts with `"smoke."`, ASCII case-insensitive).
///
/// Returns `1` (synthetic), `0` (real), or `-1` (invalid input / fallback).
///
/// # Safety
/// `section` and `id` must point to NUL-terminated UTF-16 strings.
#[no_mangle]
pub unsafe extern "C" fn spanky_tweak_history_is_synthetic_item(
    section: *const u16,
    id: *const u16,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let (Some(sec), Some(item_id)) = (
            read_bounded_utf16_units(section, MAX_TEXT_UNITS),
            read_bounded_utf16_units(id, MAX_TEXT_UNITS),
        ) else {
            return -1;
        };
        match is_synthetic_item(&sec, &item_id) {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        }
    }))
    .unwrap_or(-1)
}

/// Computes the expected effective boolean state of a tweak batch item:
/// `(batch_restored || item_restored) ? previous : applied`.
///
/// Returns `1` (enabled) or `0` (disabled).
#[no_mangle]
pub extern "C" fn spanky_tweak_history_effective_state(
    batch_restored: u8,
    item_restored: u8,
    previous: u8,
    applied: u8,
) -> i32 {
    catch_unwind(|| {
        i32::from(effective_state(
            batch_restored != 0,
            item_restored != 0,
            previous != 0,
            applied != 0,
        ))
    })
    .unwrap_or(-1)
}

/// Summarizes per-item restore verification flags for a tweak batch.
///
/// Returns `1` on success, `-1` on invalid arguments or panic.
///
/// # Safety
/// `verified_flags`, when `count > 0`, must be readable for `count` bytes.
/// `out_summary` must be a valid writable pointer.
#[no_mangle]
pub unsafe extern "C" fn spanky_tweak_history_summarize_restore(
    verified_flags: *const u8,
    count: usize,
    out_summary: *mut TweakBatchRestoreSummary,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if out_summary.is_null() {
            return -1;
        }
        let slice: &[u8] = if count == 0 {
            &[]
        } else {
            if verified_flags.is_null() {
                return -1;
            }
            std::slice::from_raw_parts(verified_flags, count)
        };
        let Some(summary) = summarize_restore_flags(slice) else {
            return -1;
        };
        *out_summary = summary;
        1
    }))
    .unwrap_or(-1)
}

/// Takes up to `max_batches.max(1)` leading batch keys and stably orders them
/// descending by `utc_ticks`, writing their `original_index` values into `out_indices`.
///
/// Mirrors `all.Take(maxBatches).OrderByDescending(x => x.Time)`.
///
/// Returns the number of indices written (`>= 0`), or `-1` on invalid arguments / panic.
///
/// # Safety
/// `keys`, when `count > 0`, must be readable for `count` elements.
/// `out_indices`, when `out_cap > 0`, must be writable for `out_cap` elements.
#[no_mangle]
pub unsafe extern "C" fn spanky_tweak_history_order_batches_desc(
    keys: *const TweakBatchSortKey,
    count: usize,
    max_batches: i32,
    out_indices: *mut i32,
    out_cap: usize,
) -> isize {
    catch_unwind(AssertUnwindSafe(|| {
        let cap_limit = usize::try_from(clamp_limit(max_batches)).unwrap_or(1);
        let take_count = count.min(cap_limit);
        if take_count == 0 {
            return 0;
        }
        if keys.is_null() || out_indices.is_null() || out_cap < take_count {
            return -1;
        }
        let slice = std::slice::from_raw_parts(keys, take_count);
        let mut work = slice.to_vec();
        work.sort_by_key(|a| std::cmp::Reverse(a.utc_ticks));
        for (i, item) in work.iter().enumerate() {
            *out_indices.add(i) = item.original_index;
        }
        isize::try_from(take_count).unwrap_or(-1)
    }))
    .unwrap_or(-1)
}

/// Evaluates whether the cached overview snapshot can be reused without re-reading
/// or re-projecting history.
///
/// Returns `1` (reusable), `0` (must rebuild), or `-1` (null pointer / panic).
///
/// # Safety
/// `probe` must be a valid readable pointer.
#[no_mangle]
pub unsafe extern "C" fn spanky_tweak_history_can_reuse_overview_cache(
    probe: *const OverviewCacheProbe,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if probe.is_null() {
            return -1;
        }
        i32::from(can_reuse_overview_cache(&*probe))
    }))
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn to_utf16z(s: &str) -> Vec<u16> {
        s.encode_utf16().chain(std::iter::once(0)).collect()
    }

    #[test]
    fn repr_c_struct_sizes_match_abi() {
        assert_eq!(std::mem::size_of::<TweakBatchSortKey>(), 16);
        assert_eq!(std::mem::size_of::<TweakBatchRestoreSummary>(), 16);
        assert_eq!(std::mem::size_of::<OverviewCacheProbe>(), 48);
    }

    #[test]
    fn clamp_limit_and_retention_cap() {
        assert_eq!(spanky_tweak_history_clamp_limit(-5), 1);
        assert_eq!(spanky_tweak_history_clamp_limit(0), 1);
        assert_eq!(spanky_tweak_history_clamp_limit(4), 4);
        assert_eq!(spanky_tweak_history_clamp_limit(120), 120);

        assert_eq!(spanky_tweak_history_retention_keep_count(0, 120), 0);
        assert_eq!(spanky_tweak_history_retention_keep_count(-3, 120), 0);
        assert_eq!(spanky_tweak_history_retention_keep_count(50, 120), 50);
        assert_eq!(spanky_tweak_history_retention_keep_count(120, 120), 120);
        assert_eq!(spanky_tweak_history_retention_keep_count(121, 120), 120);
        assert_eq!(spanky_tweak_history_retention_keep_count(200, 0), 120);
        assert_eq!(spanky_tweak_history_retention_keep_count(200, 40), 40);
    }

    #[test]
    fn synthetic_item_classification() {
        let smoke = to_utf16z("SMOKE");
        let system = to_utf16z("system");
        let smoke_id = to_utf16z("Smoke.Test.1");
        let real_id = to_utf16z("sys.rdp");
        let short_id = to_utf16z("smoke");
        let unicode_sec = to_utf16z("smoké");

        unsafe {
            assert_eq!(
                spanky_tweak_history_is_synthetic_item(smoke.as_ptr(), real_id.as_ptr()),
                1
            );
            assert_eq!(
                spanky_tweak_history_is_synthetic_item(system.as_ptr(), smoke_id.as_ptr()),
                1
            );
            assert_eq!(
                spanky_tweak_history_is_synthetic_item(system.as_ptr(), real_id.as_ptr()),
                0
            );
            assert_eq!(
                spanky_tweak_history_is_synthetic_item(system.as_ptr(), short_id.as_ptr()),
                0
            );
            assert_eq!(
                spanky_tweak_history_is_synthetic_item(unicode_sec.as_ptr(), real_id.as_ptr()),
                -1
            );
            assert_eq!(
                spanky_tweak_history_is_synthetic_item(std::ptr::null(), real_id.as_ptr()),
                -1
            );
        }
    }

    #[test]
    fn effective_state_projection() {
        // Not restored -> Applied
        assert_eq!(spanky_tweak_history_effective_state(0, 0, 1, 0), 0);
        assert_eq!(spanky_tweak_history_effective_state(0, 0, 0, 1), 1);
        // Item restored -> Previous
        assert_eq!(spanky_tweak_history_effective_state(0, 1, 1, 0), 1);
        assert_eq!(spanky_tweak_history_effective_state(0, 1, 0, 1), 0);
        // Batch restored -> Previous
        assert_eq!(spanky_tweak_history_effective_state(1, 0, 1, 0), 1);
        assert_eq!(spanky_tweak_history_effective_state(1, 1, 0, 1), 0);
    }

    #[test]
    fn restore_summary_partial_complete_failed_and_empty() {
        let mut summary = TweakBatchRestoreSummary {
            item_count: 0,
            restored_count: 0,
            failed_count: 0,
            completely_restored: 0,
            _reserved: [0; 3],
        };
        unsafe {
            // Partial
            let partial = [1u8, 0u8, 1u8];
            assert_eq!(
                spanky_tweak_history_summarize_restore(
                    partial.as_ptr(),
                    partial.len(),
                    &mut summary
                ),
                1
            );
            assert_eq!(summary.item_count, 3);
            assert_eq!(summary.restored_count, 2);
            assert_eq!(summary.failed_count, 1);
            assert_eq!(summary.completely_restored, 0);

            // Complete
            let complete = [1u8, 1u8, 1u8];
            assert_eq!(
                spanky_tweak_history_summarize_restore(
                    complete.as_ptr(),
                    complete.len(),
                    &mut summary
                ),
                1
            );
            assert_eq!(summary.completely_restored, 1);
            assert_eq!(summary.restored_count, 3);
            assert_eq!(summary.failed_count, 0);

            // Empty
            assert_eq!(
                spanky_tweak_history_summarize_restore(std::ptr::null(), 0, &mut summary),
                1
            );
            assert_eq!(summary.completely_restored, 1);
            assert_eq!(summary.item_count, 0);

            // Invalid pointers
            assert_eq!(
                spanky_tweak_history_summarize_restore(partial.as_ptr(), 3, std::ptr::null_mut()),
                -1
            );
            assert_eq!(
                spanky_tweak_history_summarize_restore(std::ptr::null(), 3, &mut summary),
                -1
            );
        }
    }

    #[test]
    fn order_batches_desc_is_stable_and_caps_before_sorting() {
        let keys = [
            TweakBatchSortKey {
                original_index: 0,
                _reserved: 0,
                utc_ticks: 100,
            },
            TweakBatchSortKey {
                original_index: 1,
                _reserved: 0,
                utc_ticks: 300,
            },
            TweakBatchSortKey {
                original_index: 2,
                _reserved: 0,
                utc_ticks: 300,
            },
            TweakBatchSortKey {
                original_index: 3,
                _reserved: 0,
                utc_ticks: 999,
            },
        ];
        let mut out = [0i32; 4];
        unsafe {
            // Cap to 3 BEFORE sorting: index 3 (ticks=999) is excluded, matching all.Take(3).OrderByDescending(...)
            let n = spanky_tweak_history_order_batches_desc(
                keys.as_ptr(),
                keys.len(),
                3,
                out.as_mut_ptr(),
                out.len(),
            );
            assert_eq!(n, 3);
            assert_eq!(&out[..3], &[1, 2, 0]);

            // All 4
            let n4 = spanky_tweak_history_order_batches_desc(
                keys.as_ptr(),
                keys.len(),
                120,
                out.as_mut_ptr(),
                out.len(),
            );
            assert_eq!(n4, 4);
            assert_eq!(&out[..4], &[3, 1, 2, 0]);

            // Insufficient output capacity
            assert_eq!(
                spanky_tweak_history_order_batches_desc(
                    keys.as_ptr(),
                    keys.len(),
                    4,
                    out.as_mut_ptr(),
                    2,
                ),
                -1
            );
        }
    }

    #[test]
    fn overview_cache_reuse_rules() {
        let base = OverviewCacheProbe {
            observed_write_utc_ticks: 42,
            cached_overview_write_utc_ticks: 42,
            cached_list_write_utc_ticks: 42,
            requested_max_recent: 4,
            cached_max_recent: 4,
            requested_max_batches: 120,
            cached_max_batches: 120,
            has_overview_cache: 1,
            has_list_cache: 1,
            _reserved: [0; 6],
        };
        unsafe {
            assert_eq!(spanky_tweak_history_can_reuse_overview_cache(&base), 1);
            assert_eq!(
                spanky_tweak_history_can_reuse_overview_cache(&OverviewCacheProbe {
                    requested_max_recent: 5,
                    ..base
                }),
                0
            );
            assert_eq!(
                spanky_tweak_history_can_reuse_overview_cache(&OverviewCacheProbe {
                    observed_write_utc_ticks: 43,
                    ..base
                }),
                0
            );
            assert_eq!(
                spanky_tweak_history_can_reuse_overview_cache(&OverviewCacheProbe {
                    has_overview_cache: 0,
                    ..base
                }),
                0
            );
            assert_eq!(
                spanky_tweak_history_can_reuse_overview_cache(std::ptr::null()),
                -1
            );
        }
    }
}
