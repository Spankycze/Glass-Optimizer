//! Background-app preference bitset and binary startup-locator comparison.

use std::panic::{catch_unwind, AssertUnwindSafe};

use super::units::{flag, MAX_LOCATOR_BYTES};

/// `BackgroundAppPreference` numeric values.
pub const BG_PREF_UNKNOWN: i32 = 0;
pub const BG_PREF_KEEP: i32 = 1;
pub const BG_PREF_UNUSED: i32 = 2;

fn bg_preference_from_flags(flags: u64, slot: i32, def_count: i32) -> Option<i32> {
    if slot < 0 || def_count <= 0 || slot >= def_count || def_count > 32 {
        return None;
    }
    let keep_bit = 1u64 << (slot as u32);
    if (flags & keep_bit) != 0 {
        return Some(BG_PREF_KEEP);
    }
    let unused_bit = 1u64 << ((slot + def_count) as u32);
    if (flags & unused_bit) != 0 {
        Some(BG_PREF_UNUSED)
    } else {
        Some(BG_PREF_UNKNOWN)
    }
}

/// Compares two binary-encoded startup locators:
/// `[i32 hive][i32 view][opt_str id][opt_str name][opt_str run_path][opt_str source_kind][opt_str source_id]`.
/// Abstains (`None`) on non-ASCII strings so C# `OrdinalIgnoreCase` handles Unicode folding.
fn read_u32_le(buf: &[u8], cursor: &mut usize) -> Option<u32> {
    let end = cursor.checked_add(4)?;
    let bytes: [u8; 4] = buf.get(*cursor..end)?.try_into().ok()?;
    *cursor = end;
    Some(u32::from_le_bytes(bytes))
}

fn read_opt_str<'a>(buf: &'a [u8], cursor: &mut usize) -> Option<Option<&'a str>> {
    let raw = read_u32_le(buf, cursor)?;
    if raw == u32::MAX {
        return Some(None);
    }
    let len = raw as usize;
    let end = cursor.checked_add(len)?;
    let slice = buf.get(*cursor..end)?;
    *cursor = end;
    Some(Some(std::str::from_utf8(slice).ok()?))
}

fn eq_opt_ascii_ci(a: Option<&str>, b: Option<&str>) -> Option<bool> {
    match (a, b) {
        (None, None) => Some(true),
        (Some(x), Some(y)) => {
            if !x.is_ascii() || !y.is_ascii() {
                return None;
            }
            Some(x.eq_ignore_ascii_case(y))
        }
        _ => Some(false),
    }
}

fn compare_startup_locators(expected: &[u8], current: &[u8]) -> Option<bool> {
    let mut ec = 0usize;
    let mut cc = 0usize;

    let e_hive = read_u32_le(expected, &mut ec)?;
    let e_view = read_u32_le(expected, &mut ec)?;
    let c_hive = read_u32_le(current, &mut cc)?;
    let c_view = read_u32_le(current, &mut cc)?;

    let e_id = read_opt_str(expected, &mut ec)?;
    let e_name = read_opt_str(expected, &mut ec)?;
    let e_run = read_opt_str(expected, &mut ec)?;
    let e_kind = read_opt_str(expected, &mut ec)?;
    let e_src = read_opt_str(expected, &mut ec)?;

    let c_id = read_opt_str(current, &mut cc)?;
    let c_name = read_opt_str(current, &mut cc)?;
    let c_run = read_opt_str(current, &mut cc)?;
    let c_kind = read_opt_str(current, &mut cc)?;
    let c_src = read_opt_str(current, &mut cc)?;

    if ec != expected.len() || cc != current.len() {
        return None;
    }

    if e_hive != c_hive || e_view != c_view {
        return Some(false);
    }
    if !eq_opt_ascii_ci(e_id, c_id)? {
        return Some(false);
    }
    if !eq_opt_ascii_ci(e_name, c_name)? {
        return Some(false);
    }
    if !eq_opt_ascii_ci(e_run, c_run)? {
        return Some(false);
    }
    if !eq_opt_ascii_ci(e_kind, c_kind)? {
        return Some(false);
    }
    eq_opt_ascii_ci(e_src, c_src)
}

/// Resolves a `BackgroundAppPreference` (`0` = Unknown, `1` = Keep, `2` = Unused)
/// from the packed preference bitset. Returns `-1` on invalid slot/count.
#[no_mangle]
pub extern "C" fn spanky_ai_ops_bg_preference_from_flags(
    flags: u64,
    slot: i32,
    def_count: i32,
) -> i32 {
    catch_unwind(|| bg_preference_from_flags(flags, slot, def_count).unwrap_or(-1)).unwrap_or(-1)
}

/// Evaluates whether a background preference update is a canonical no-op.
/// Returns `1` (no-op), `0` (mutation required), or `-1` on invalid flags.
#[no_mangle]
pub extern "C" fn spanky_ai_ops_bg_is_canonical_pref_noop(
    is_untrusted: u8,
    existing_present: u8,
    sequence_equal: u8,
    current_pref: i32,
    requested_pref: i32,
) -> i32 {
    catch_unwind(|| {
        let Some(untrusted) = flag(is_untrusted) else {
            return -1;
        };
        let Some(existing) = flag(existing_present) else {
            return -1;
        };
        let Some(seq_eq) = flag(sequence_equal) else {
            return -1;
        };
        i32::from(!untrusted && existing && seq_eq && current_pref == requested_pref)
    })
    .unwrap_or(-1)
}

/// Compares two binary-encoded startup locators for `BackgroundActivityService.SameStartupLocator`.
/// Returns `1` (same), `0` (different), or `-1` (invalid / non-ASCII fallback).
///
/// # Safety
/// `expected_buf` and `current_buf` must be valid for `expected_len` and `current_len` readable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_ops_bg_same_startup_locator(
    expected_buf: *const u8,
    expected_len: usize,
    current_buf: *const u8,
    current_len: usize,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if expected_buf.is_null()
            || current_buf.is_null()
            || expected_len == 0
            || current_len == 0
            || expected_len > MAX_LOCATOR_BYTES
            || current_len > MAX_LOCATOR_BYTES
        {
            return -1;
        }
        let expected = std::slice::from_raw_parts(expected_buf, expected_len);
        let current = std::slice::from_raw_parts(current_buf, current_len);
        match compare_startup_locators(expected, current) {
            Some(same) => i32::from(same),
            None => -1,
        }
    }))
    .unwrap_or(-1)
}
