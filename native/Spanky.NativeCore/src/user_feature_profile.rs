//! Pure user feature profile validation, fail-closed metadata identity checks,
//! cache-reuse rules, bounded UTF-8/BOM checks, key matching, and canonicalization.
//!
//! Mirrors the stateless logic in `Services/UserFeatureProfileService.cs`
//! with zero filesystem, JSON, or lease side effects.

use std::collections::HashSet;
use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::read_bounded_utf16_units;

const MAX_KEY_UNITS: usize = 32_768;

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

/// Return codes for [`spanky_user_profile_canonicalize_keys`].
pub const PROFILE_CANON_FALLBACK: isize = -1;

pub const PROFILE_CANON_INVALID_KEY: isize = -2;

#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct ProfileMetadataStamp {
    pub last_write_utc_ticks: i64,
    pub length: i64,
    pub creation_utc_ticks: i64,
    pub file_identity: u64,
    pub exists: u8,
    pub _reserved: [u8; 7],
}

#[inline]
fn is_ascii_whitespace(unit: u16) -> bool {
    matches!(unit, 0x0009..=0x000D | 0x0020)
}

#[inline]
fn to_ascii_upper(unit: u16) -> u16 {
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

mod canonical;
mod keys;
mod metadata;
mod raw;

#[cfg(test)]
mod tests;
