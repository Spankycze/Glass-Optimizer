//! Pure background activity scoring, filtering, search-span, and preference key rules.
//!
//! Mirrors the stateless rules in `BackgroundActivityService.Rules.cs` and
//! `BackgroundStartupSearchPolicy.cs`.

use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::read_bounded_utf16_units;

const MAX_FIELD_UNITS: usize = 32_767;
const SPACE_UNIT: u16 = b' ' as u16;

/// `BackgroundAppPreference.Unknown` numeric value.
pub const BG_PREF_UNKNOWN: i32 = 0;

#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct BgActivityRowKey {
    pub original_index: i32,
    pub process_count: i32,
    pub total_startup_matches: i32,
    pub preference: i32,
    pub working_set_mb: f64,
}

fn to_ascii_lower(unit: u16) -> u16 {
    if (b'A' as u16..=b'Z' as u16).contains(&unit) {
        unit + 32
    } else {
        unit
    }
}

fn is_active_ui_row(row: &BgActivityRowKey) -> bool {
    row.process_count > 0 || row.total_startup_matches > 0 || row.preference != BG_PREF_UNKNOWN
}

fn contains_exact(haystack: &[u16], needle: &[u16]) -> bool {
    if needle.is_empty() {
        return true;
    }
    haystack.windows(needle.len()).any(|w| w == needle)
}

fn contains_ascii_ci(haystack: &[u16], needle: &[u16]) -> bool {
    if needle.is_empty() {
        return true;
    }
    if haystack.len() < needle.len() {
        return false;
    }
    haystack.windows(needle.len()).any(|w| {
        w.iter()
            .zip(needle.iter())
            .all(|(&a, &b)| to_ascii_lower(a) == to_ascii_lower(b))
    })
}

/// Checks whether a startup entry's joined four-field text
/// `"{name} {command} {file_path} {publisher}"` contains `token` using
/// `StringComparison.OrdinalIgnoreCase` semantics.
///
/// Returns `Some(true)` / `Some(false)` when decidable without Unicode case tables,
/// or `None` when a non-ASCII token did not match verbatim (so C# `OrdinalIgnoreCase`
/// handles Unicode case folding identically).
pub(crate) fn startup_fields_match_token(
    name: &[u16],
    command: &[u16],
    file_path: &[u16],
    publisher: &[u16],
    token: &[u16],
) -> Option<bool> {
    if token.is_empty() {
        return Some(true);
    }

    let total_len = name
        .len()
        .saturating_add(command.len())
        .saturating_add(file_path.len())
        .saturating_add(publisher.len())
        .saturating_add(3);
    let mut joined = Vec::with_capacity(total_len);
    joined.extend_from_slice(name);
    joined.push(SPACE_UNIT);
    joined.extend_from_slice(command);
    joined.push(SPACE_UNIT);
    joined.extend_from_slice(file_path);
    joined.push(SPACE_UNIT);
    joined.extend_from_slice(publisher);

    if token.iter().all(|&u| u < 0x0080) {
        return Some(contains_ascii_ci(&joined, token));
    }

    if contains_exact(&joined, token) {
        return Some(true);
    }

    // Non-ASCII token without exact match: defer to CLR OrdinalIgnoreCase table.
    None
}

/// Checks whether a preference entry should be retained when replacing keys for `app_key`
/// (i.e. it is neither `bg:{app_key}:keep` nor `bg:{app_key}:unused`, case-insensitive).
pub(crate) fn should_keep_preference_entry(entry: &[u16], app_key: &[u16]) -> Option<bool> {
    if !app_key.iter().all(|&u| u < 0x0080) || !entry.iter().all(|&u| u < 0x0080) {
        return None;
    }
    const PREFIX: [u16; 3] = [b'b' as u16, b'g' as u16, b':' as u16];
    const KEEP_SUFFIX: [u16; 5] = [
        b':' as u16,
        b'k' as u16,
        b'e' as u16,
        b'e' as u16,
        b'p' as u16,
    ];
    const UNUSED_SUFFIX: [u16; 7] = [
        b':' as u16,
        b'u' as u16,
        b'n' as u16,
        b'u' as u16,
        b's' as u16,
        b'e' as u16,
        b'd' as u16,
    ];

    let matches_suffix = |suffix: &[u16]| -> bool {
        let expected_len = PREFIX.len() + app_key.len() + suffix.len();
        if entry.len() != expected_len {
            return false;
        }
        let p = &entry[..PREFIX.len()];
        let k = &entry[PREFIX.len()..PREFIX.len() + app_key.len()];
        let s = &entry[PREFIX.len() + app_key.len()..];
        p.iter()
            .zip(PREFIX.iter())
            .all(|(&a, &b)| to_ascii_lower(a) == b)
            && k.iter()
                .zip(app_key.iter())
                .all(|(&a, &b)| to_ascii_lower(a) == to_ascii_lower(b))
            && s.iter()
                .zip(suffix.iter())
                .all(|(&a, &b)| to_ascii_lower(a) == b)
    };

    Some(!(matches_suffix(&KEEP_SUFFIX) || matches_suffix(&UNUSED_SUFFIX)))
}

/// Evaluates `BackgroundActivityService.NeedsStartupScoring(includeDormant)`.
///
/// Returns `1` when startup scoring is required (`include_dormant == 0`), `0` otherwise.
#[no_mangle]
pub extern "C" fn spanky_bg_needs_startup_scoring(include_dormant: u8) -> i32 {
    i32::from(include_dormant == 0)
}

/// Filters active UI rows (`process_count > 0 || total_startup_matches > 0 || preference != 0`),
/// writing surviving `original_index` values in stable input order into `out_indices`.
///
/// Returns the number of surviving rows written (`>= 0`), or `-1` on invalid arguments / panic.
///
/// # Safety
/// `rows`, when `count > 0`, must be readable for `count` elements.
/// `out_indices`, when `out_cap > 0`, must be writable for `out_cap` elements.
#[no_mangle]
pub unsafe extern "C" fn spanky_bg_filter_active_indices(
    rows: *const BgActivityRowKey,
    count: usize,
    out_indices: *mut i32,
    out_cap: usize,
) -> isize {
    catch_unwind(AssertUnwindSafe(|| {
        if count == 0 {
            return 0;
        }
        if rows.is_null() || out_indices.is_null() || out_cap < count {
            return -1;
        }
        let slice = std::slice::from_raw_parts(rows, count);
        let mut written = 0usize;
        for row in slice {
            if is_active_ui_row(row) {
                *out_indices.add(written) = row.original_index;
                written += 1;
            }
        }
        isize::try_from(written).unwrap_or(-1)
    }))
    .unwrap_or(-1)
}

unsafe fn read_opt_utf16(ptr: *const u16) -> Option<Vec<u16>> {
    if ptr.is_null() {
        return Some(Vec::new());
    }
    read_bounded_utf16_units(ptr, MAX_FIELD_UNITS)
}

/// Evaluates whether the four startup fields joined with spaces match `token` (case-insensitive).
///
/// Returns `1` (match), `0` (no match), or `-1` (fallback to managed `OrdinalIgnoreCase`).
///
/// # Safety
/// Non-null pointers must point to NUL-terminated UTF-16 strings.
#[no_mangle]
pub unsafe extern "C" fn spanky_bg_startup_matches_token_utf16(
    name: *const u16,
    command: *const u16,
    file_path: *const u16,
    publisher: *const u16,
    token: *const u16,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let (Some(n), Some(c), Some(f), Some(p), Some(t)) = (
            read_opt_utf16(name),
            read_opt_utf16(command),
            read_opt_utf16(file_path),
            read_opt_utf16(publisher),
            read_bounded_utf16_units(token, MAX_FIELD_UNITS),
        ) else {
            return -1;
        };
        match startup_fields_match_token(&n, &c, &f, &p, &t) {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        }
    }))
    .unwrap_or(-1)
}

/// Evaluates whether a preference list entry should be retained when replacing keys for `app_key`.
///
/// Returns `1` (keep), `0` (remove), or `-1` (fallback).
///
/// # Safety
/// `entry` and `app_key` must point to NUL-terminated UTF-16 strings.
#[no_mangle]
pub unsafe extern "C" fn spanky_bg_should_keep_preference_entry(
    entry: *const u16,
    app_key: *const u16,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let (Some(e), Some(k)) = (
            read_bounded_utf16_units(entry, MAX_FIELD_UNITS),
            read_bounded_utf16_units(app_key, MAX_FIELD_UNITS),
        ) else {
            return -1;
        };
        match should_keep_preference_entry(&e, &k) {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        }
    }))
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn wide_nul(s: &str) -> Vec<u16> {
        s.encode_utf16().chain(std::iter::once(0)).collect()
    }

    #[test]
    fn needs_startup_scoring_inverts_include_dormant() {
        assert_eq!(spanky_bg_needs_startup_scoring(0), 1);
        assert_eq!(spanky_bg_needs_startup_scoring(1), 0);
    }

    #[test]
    fn filter_active_indices_preserves_order_and_drops_dormant_unknown() {
        let rows = [
            BgActivityRowKey {
                original_index: 0,
                process_count: 0,
                total_startup_matches: 0,
                preference: BG_PREF_UNKNOWN,
                working_set_mb: 0.0,
            },
            BgActivityRowKey {
                original_index: 1,
                process_count: 2,
                total_startup_matches: 0,
                preference: BG_PREF_UNKNOWN,
                working_set_mb: 50.0,
            },
            BgActivityRowKey {
                original_index: 2,
                process_count: 0,
                total_startup_matches: 1,
                preference: BG_PREF_UNKNOWN,
                working_set_mb: 0.0,
            },
            BgActivityRowKey {
                original_index: 3,
                process_count: 0,
                total_startup_matches: 0,
                preference: 1,
                working_set_mb: 0.0,
            },
        ];
        let mut out = [-1i32; 4];
        let count = unsafe {
            spanky_bg_filter_active_indices(rows.as_ptr(), rows.len(), out.as_mut_ptr(), out.len())
        };
        assert_eq!(count, 3);
        assert_eq!(&out[..3], &[1, 2, 3]);

        assert_eq!(
            unsafe { spanky_bg_filter_active_indices(std::ptr::null(), 1, out.as_mut_ptr(), 4) },
            -1
        );
    }

    #[test]
    fn startup_fields_match_spans_inserted_spaces_and_handles_unicode() {
        let name = wide_nul("steam");
        let cmd = wide_nul("exe");
        let path = wide_nul(r"C:\Spaces\app launcher.exe");
        let pub_name = wide_nul("Valve");

        // Matches across space between "steam" and "exe" ("m e").
        assert_eq!(
            unsafe {
                spanky_bg_startup_matches_token_utf16(
                    name.as_ptr(),
                    cmd.as_ptr(),
                    path.as_ptr(),
                    pub_name.as_ptr(),
                    wide_nul("M E").as_ptr(),
                )
            },
            1
        );
        assert_eq!(
            unsafe {
                spanky_bg_startup_matches_token_utf16(
                    name.as_ptr(),
                    cmd.as_ptr(),
                    path.as_ptr(),
                    pub_name.as_ptr(),
                    wide_nul("no-match").as_ptr(),
                )
            },
            0
        );
        // Exact non-ASCII match succeeds; differing-case non-ASCII defers (-1).
        let uni_name = wide_nul("Türk İ i");
        assert_eq!(
            unsafe {
                spanky_bg_startup_matches_token_utf16(
                    uni_name.as_ptr(),
                    std::ptr::null(),
                    std::ptr::null(),
                    std::ptr::null(),
                    wide_nul("Türk").as_ptr(),
                )
            },
            1
        );
        assert_eq!(
            unsafe {
                spanky_bg_startup_matches_token_utf16(
                    uni_name.as_ptr(),
                    std::ptr::null(),
                    std::ptr::null(),
                    std::ptr::null(),
                    wide_nul("türk").as_ptr(),
                )
            },
            -1
        );
    }

    #[test]
    fn preference_entry_filter_strips_keep_and_unused_case_insensitively() {
        let key = wide_nul("spotify");
        assert_eq!(
            unsafe {
                spanky_bg_should_keep_preference_entry(
                    wide_nul("bg:spotify:keep").as_ptr(),
                    key.as_ptr(),
                )
            },
            0
        );
        assert_eq!(
            unsafe {
                spanky_bg_should_keep_preference_entry(
                    wide_nul("BG:SPOTIFY:UNUSED").as_ptr(),
                    key.as_ptr(),
                )
            },
            0
        );
        assert_eq!(
            unsafe {
                spanky_bg_should_keep_preference_entry(
                    wide_nul("bg:discord:unused").as_ptr(),
                    key.as_ptr(),
                )
            },
            1
        );
        assert_eq!(
            unsafe {
                spanky_bg_should_keep_preference_entry(wide_nul("misc").as_ptr(), key.as_ptr())
            },
            1
        );
    }
}
