//! BOM prefix, opt-out action-kind and ASCII text matching rules.

use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::read_bounded_utf16_units;

use super::super::MAX_TEXT_UNITS;

/// `spanky_ai_resource_classify_bom` return codes.
pub const BOM_UTF8_NONE: i32 = 0;
pub const BOM_UTF8: i32 = 1;
pub const BOM_UTF16_LE: i32 = 2;
pub const BOM_UTF16_BE: i32 = 3;
pub const BOM_UTF32_LE: i32 = 4;
pub const BOM_UTF32_BE: i32 = 5;

/// `spanky_ai_resource_classify_action_kind` scope codes.
pub const ACTION_SCOPE_SEARCH: i32 = 0;
pub const ACTION_SCOPE_SERVICE_OPT_OUT: i32 = 1;
pub const ACTION_SCOPE_PNP_DEVICE: i32 = 2;
pub const ACTION_SCOPE_MAINTENANCE_TASK: i32 = 3;
pub const ACTION_SCOPE_OPTIONAL_TASK: i32 = 4;

/// `spanky_ai_resource_classify_action_kind` result codes.
pub const ACTION_KIND_AUTOMATIC_OPT_OUT: i32 = 0;
pub const ACTION_KIND_AI_RESTORE: i32 = 1;
pub const ACTION_KIND_EXTERNAL_OVERRIDE: i32 = 2;
pub const ACTION_KIND_OWNERSHIP_RECOVERED: i32 = 3;

fn to_ascii_lower(unit: u16) -> u16 {
    if (b'A' as u16..=b'Z' as u16).contains(&unit) {
        unit + 32
    } else {
        unit
    }
}

fn contains_ascii_ci(haystack: &[u16], needle_ascii_lower: &[u8]) -> bool {
    if needle_ascii_lower.is_empty() {
        return true;
    }
    if haystack.len() < needle_ascii_lower.len() {
        return false;
    }
    haystack.windows(needle_ascii_lower.len()).any(|window| {
        window
            .iter()
            .zip(needle_ascii_lower.iter())
            .all(|(&h, &n)| to_ascii_lower(h) == n as u16)
    })
}

fn starts_with_ascii_exact(haystack: &[u16], prefix_ascii: &[u8]) -> bool {
    if haystack.len() < prefix_ascii.len() {
        return false;
    }
    haystack[..prefix_ascii.len()]
        .iter()
        .zip(prefix_ascii.iter())
        .all(|(&h, &p)| h == p as u16)
}

pub(crate) fn classify_bom_slice(bytes: &[u8]) -> i32 {
    if bytes.len() >= 4
        && bytes[0] == 0xFF
        && bytes[1] == 0xFE
        && bytes[2] == 0x00
        && bytes[3] == 0x00
    {
        return BOM_UTF32_LE;
    }
    if bytes.len() >= 4
        && bytes[0] == 0x00
        && bytes[1] == 0x00
        && bytes[2] == 0xFE
        && bytes[3] == 0xFF
    {
        return BOM_UTF32_BE;
    }
    if bytes.len() >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE {
        return BOM_UTF16_LE;
    }
    if bytes.len() >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF {
        return BOM_UTF16_BE;
    }
    if bytes.len() >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF {
        return BOM_UTF8;
    }
    BOM_UTF8_NONE
}

pub(crate) fn classify_action_kind_units(scope: i32, units: &[u16]) -> Option<i32> {
    match scope {
        ACTION_SCOPE_SEARCH => Some(if contains_ascii_ci(units, b"restored") {
            ACTION_KIND_AI_RESTORE
        } else {
            ACTION_KIND_AUTOMATIC_OPT_OUT
        }),
        ACTION_SCOPE_SERVICE_OPT_OUT => Some(if contains_ascii_ci(units, b"restored") {
            ACTION_KIND_AI_RESTORE
        } else if contains_ascii_ci(units, b"external") {
            ACTION_KIND_EXTERNAL_OVERRIDE
        } else {
            ACTION_KIND_AUTOMATIC_OPT_OUT
        }),
        ACTION_SCOPE_PNP_DEVICE => Some(if contains_ascii_ci(units, b"enabled") {
            ACTION_KIND_AI_RESTORE
        } else if contains_ascii_ci(units, b"manually") {
            ACTION_KIND_EXTERNAL_OVERRIDE
        } else if contains_ascii_ci(units, b"recovered") {
            ACTION_KIND_OWNERSHIP_RECOVERED
        } else {
            ACTION_KIND_AUTOMATIC_OPT_OUT
        }),
        ACTION_SCOPE_MAINTENANCE_TASK => Some(if contains_ascii_ci(units, b"restored") {
            ACTION_KIND_AI_RESTORE
        } else if contains_ascii_ci(units, b"recovered") {
            ACTION_KIND_OWNERSHIP_RECOVERED
        } else if contains_ascii_ci(units, b"manually") {
            ACTION_KIND_EXTERNAL_OVERRIDE
        } else {
            ACTION_KIND_AUTOMATIC_OPT_OUT
        }),
        ACTION_SCOPE_OPTIONAL_TASK => Some(
            if starts_with_ascii_exact(units, b"Scheduled tasks restored:") {
                ACTION_KIND_AI_RESTORE
            } else if starts_with_ascii_exact(units, b"Scheduled task state recovered:") {
                ACTION_KIND_OWNERSHIP_RECOVERED
            } else {
                ACTION_KIND_AUTOMATIC_OPT_OUT
            },
        ),
        _ => None,
    }
}

/// Classifies the Unicode/UTF-8 BOM prefix of an action-history byte buffer.
///
/// # Safety
/// When `len > 0`, `bytes` must point to at least `len` readable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_resource_classify_bom(bytes: *const u8, len: usize) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if len == 0 {
            return BOM_UTF8_NONE;
        }
        if bytes.is_null() {
            return -1;
        }
        let prefix_len = len.min(4);
        let slice = std::slice::from_raw_parts(bytes, prefix_len);
        classify_bom_slice(slice)
    }))
    .unwrap_or(-1)
}

/// Classifies an opt-out action description into its action-history kind code.
///
/// # Safety
/// `text` must point to a NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_resource_classify_action_kind(
    scope: i32,
    text: *const u16,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let Some(units) = read_bounded_utf16_units(text, MAX_TEXT_UNITS) else {
            return -1;
        };
        classify_action_kind_units(scope, &units).unwrap_or(-1)
    }))
    .unwrap_or(-1)
}
