//! Feature key rules: `!string.IsNullOrWhiteSpace` validation, the
//! ordinal-ignore-case `Keeps` lookup over packed UTF-16 feature slices, and the
//! ASCII folding helpers both share.

use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::read_bounded_utf16_units;

const MAX_KEY_UNITS: usize = 32_768;

#[inline]
pub(super) fn is_ascii_whitespace(unit: u16) -> bool {
    matches!(unit, 0x0009..=0x000D | 0x0020)
}

#[inline]
pub(super) fn to_ascii_upper(unit: u16) -> u16 {
    if (b'a' as u16..=b'z' as u16).contains(&unit) {
        unit - 32
    } else {
        unit
    }
}

fn equals_ascii_ci(a: &[u16], b: &[u16]) -> bool {
    a.len() == b.len()
        && a.iter()
            .zip(b.iter())
            .all(|(&x, &y)| to_ascii_upper(x) == to_ascii_upper(y))
}

/// Validates a feature key against `!string.IsNullOrWhiteSpace(key)`.
///
/// Returns `Some(true)` if at least one non-whitespace ASCII unit is present,
/// `Some(false)` if empty or purely ASCII whitespace, or `None` when only
/// ASCII whitespace plus non-ASCII units are present (defer to CLR `char.IsWhiteSpace`).
pub(crate) fn is_valid_feature_key(units: &[u16]) -> Option<bool> {
    if units.is_empty() {
        return Some(false);
    }
    let mut all_ascii = true;
    for &u in units {
        if u < 0x0080 {
            if !is_ascii_whitespace(u) {
                return Some(true);
            }
        } else {
            all_ascii = false;
        }
    }
    if all_ascii {
        Some(false)
    } else {
        None
    }
}

/// Validates a single UTF-16 NUL-terminated feature key (`!string.IsNullOrWhiteSpace`).
///
/// Returns `1` (valid), `0` (null/empty/whitespace), or `-1` (defer to CLR).
///
/// # Safety
/// Non-null `key` must point to a NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_user_profile_validate_key_utf16(key: *const u16) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if key.is_null() {
            return 0;
        }
        let Some(units) = read_bounded_utf16_units(key, MAX_KEY_UNITS) else {
            return -1;
        };
        match is_valid_feature_key(&units) {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        }
    }))
    .unwrap_or(-1)
}

/// Evaluates `UserFeatureProfile.Keeps(string key)` over packed UTF-16 feature slices.
///
/// Returns `1` (kept), `0` (not kept or untrusted), or `-1` (invalid args / non-ASCII fallback).
///
/// # Safety
/// `features_buf`, when `features_buf_len > 0`, must be readable for `features_buf_len` units.
/// `offsets` and `lengths`, when `count > 0`, must be readable for `count` elements.
/// `key`, when `key_len > 0`, must be readable for `key_len` units.
#[no_mangle]
pub unsafe extern "C" fn spanky_user_profile_keeps_key(
    is_untrusted: u8,
    features_buf: *const u16,
    features_buf_len: usize,
    offsets: *const i32,
    lengths: *const i32,
    count: usize,
    key: *const u16,
    key_len: usize,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if is_untrusted != 0 || count == 0 {
            return 0;
        }
        if key.is_null() {
            return 0;
        }
        if offsets.is_null() || lengths.is_null() {
            return -1;
        }
        if features_buf_len > 0 && features_buf.is_null() {
            return -1;
        }

        let buf: &[u16] = if features_buf_len == 0 {
            &[]
        } else {
            std::slice::from_raw_parts(features_buf, features_buf_len)
        };
        let offs = std::slice::from_raw_parts(offsets, count);
        let lens = std::slice::from_raw_parts(lengths, count);
        let needle: &[u16] = if key_len == 0 {
            &[]
        } else {
            std::slice::from_raw_parts(key, key_len)
        };

        let needle_ascii = needle.iter().all(|&u| u < 0x0080);
        let mut saw_non_ascii_candidate = false;

        for i in 0..count {
            let Ok(off) = usize::try_from(offs[i]) else {
                return -1;
            };
            let Ok(len) = usize::try_from(lens[i]) else {
                return -1;
            };
            let Some(end) = off.checked_add(len) else {
                return -1;
            };
            if end > buf.len() {
                return -1;
            }
            let candidate = &buf[off..end];
            if candidate.len() != needle.len() {
                continue;
            }
            if needle_ascii {
                if candidate.iter().all(|&u| u < 0x0080) {
                    if equals_ascii_ci(candidate, needle) {
                        return 1;
                    }
                } else {
                    saw_non_ascii_candidate = true;
                }
            } else if candidate == needle {
                return 1;
            } else {
                saw_non_ascii_candidate = true;
            }
        }

        if !needle_ascii || saw_non_ascii_candidate {
            return -1;
        }
        0
    }))
    .unwrap_or(-1)
}
