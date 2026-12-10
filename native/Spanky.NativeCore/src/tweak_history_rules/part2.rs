use super::*;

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
