//! Raw profile bytes and read-failure policy: the 256 KiB size limit, strict
//! UTF-8 validation with an optional BOM, and fail-closed classification of a
//! profile read failure.

use std::panic::{catch_unwind, AssertUnwindSafe};

/// Maximum permitted raw byte length for `user-feature-profile.json` (256 KiB).
pub const MAX_PROFILE_BYTES: usize = 262_144;

/// Raw UTF-8 profile validation results returned by [`spanky_user_profile_validate_raw_utf8`].
pub const PROFILE_RAW_OK: i32 = 0;
pub const PROFILE_RAW_TOO_LARGE: i32 = 1;
pub const PROFILE_RAW_INVALID_UTF8: i32 = 2;

/// Read failure categories passed to [`spanky_user_profile_classify_read_failure`].
pub const PROFILE_FAILURE_NOT_FOUND: i32 = 0;
pub const PROFILE_FAILURE_JSON: i32 = 1;
pub const PROFILE_FAILURE_INVALID_DATA: i32 = 2;
pub const PROFILE_FAILURE_INVALID_UTF8: i32 = 3;
pub const PROFILE_FAILURE_TRANSIENT_IO: i32 = 4;

/// Checks whether a serialized UTF-8 profile byte count fits within the 256 KiB limit.
///
/// Returns `1` (allowed), `0` (too large), or `-1` (negative length / panic).
#[no_mangle]
pub extern "C" fn spanky_user_profile_byte_size_allowed(byte_len: i64) -> i32 {
    catch_unwind(|| {
        if byte_len < 0 {
            return -1;
        }
        i32::from(byte_len <= MAX_PROFILE_BYTES as i64)
    })
    .unwrap_or(-1)
}

/// Validates raw profile file bytes for the 256 KiB size limit, strict UTF-8
/// encoding (no replacement characters), and optional leading UTF-8 BOM.
///
/// Returns `PROFILE_RAW_OK` (`0`), `PROFILE_RAW_TOO_LARGE` (`1`),
/// `PROFILE_RAW_INVALID_UTF8` (`2`), or `-1` on invalid arguments / panic.
///
/// # Safety
/// `bytes`, when `len > 0`, must be readable for `len` bytes.
/// `out_bom_offset`, when non-null, must be writable.
#[no_mangle]
pub unsafe extern "C" fn spanky_user_profile_validate_raw_utf8(
    bytes: *const u8,
    len: usize,
    out_bom_offset: *mut usize,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if !out_bom_offset.is_null() {
            *out_bom_offset = 0;
        }
        if len > MAX_PROFILE_BYTES {
            return PROFILE_RAW_TOO_LARGE;
        }
        if len == 0 {
            return PROFILE_RAW_OK;
        }
        if bytes.is_null() {
            return -1;
        }
        let slice = std::slice::from_raw_parts(bytes, len);
        if std::str::from_utf8(slice).is_err() {
            return PROFILE_RAW_INVALID_UTF8;
        }
        let bom_offset =
            if slice.len() >= 3 && slice[0] == 0xEF && slice[1] == 0xBB && slice[2] == 0xBF {
                3usize
            } else {
                0usize
            };
        if !out_bom_offset.is_null() {
            *out_bom_offset = bom_offset;
        }
        PROFILE_RAW_OK
    }))
    .unwrap_or(-1)
}

/// Classifies a profile read exception category into fail-closed policy outputs.
///
/// Returns `1` on success, `-1` on unknown failure kind or null pointers.
///
/// # Safety
/// All three output pointers must be valid writable pointers.
#[no_mangle]
pub unsafe extern "C" fn spanky_user_profile_classify_read_failure(
    failure_kind: i32,
    out_use_defaults: *mut u8,
    out_is_untrusted: *mut u8,
    out_stable_invalid: *mut u8,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if out_use_defaults.is_null() || out_is_untrusted.is_null() || out_stable_invalid.is_null()
        {
            return -1;
        }
        let (use_defaults, is_untrusted, stable_invalid) = match failure_kind {
            PROFILE_FAILURE_NOT_FOUND => (1u8, 0u8, 0u8),
            PROFILE_FAILURE_JSON | PROFILE_FAILURE_INVALID_DATA | PROFILE_FAILURE_INVALID_UTF8 => {
                (0u8, 1u8, 1u8)
            }
            PROFILE_FAILURE_TRANSIENT_IO => (0u8, 1u8, 0u8),
            _ => return -1,
        };
        *out_use_defaults = use_defaults;
        *out_is_untrusted = is_untrusted;
        *out_stable_invalid = stable_invalid;
        1
    }))
    .unwrap_or(-1)
}
