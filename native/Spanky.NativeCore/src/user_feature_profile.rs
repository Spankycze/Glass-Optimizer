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

fn stamps_equal(a: &ProfileMetadataStamp, b: &ProfileMetadataStamp) -> bool {
    (a.exists != 0) == (b.exists != 0)
        && a.last_write_utc_ticks == b.last_write_utc_ticks
        && a.length == b.length
        && a.creation_utc_ticks == b.creation_utc_ticks
        && a.file_identity == b.file_identity
}

pub(crate) fn has_verifiable_identity(stamp: &ProfileMetadataStamp) -> bool {
    stamp.exists == 0 || stamp.file_identity != 0
}

pub(crate) fn has_verified_edit_snapshot(
    profile_is_untrusted: bool,
    before: &ProfileMetadataStamp,
    after: &ProfileMetadataStamp,
    previously_saved: bool,
) -> bool {
    !profile_is_untrusted
        && stamps_equal(before, after)
        && has_verifiable_identity(before)
        && has_verifiable_identity(after)
        && (!previously_saved || after.exists != 0)
}

pub(crate) fn can_reuse_cache(
    has_cached: bool,
    cached_is_untrusted: bool,
    observed: &ProfileMetadataStamp,
    saved: &ProfileMetadataStamp,
    stable_invalid: bool,
) -> bool {
    has_cached
        && has_verifiable_identity(observed)
        && stamps_equal(observed, saved)
        && (!cached_is_untrusted || stable_invalid)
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

/// Evaluates `UserFeatureProfileService.HasVerifiableProfileIdentity`.
///
/// Returns `1` (verifiable), `0` (unverifiable), or `-1` (null pointer / panic).
///
/// # Safety
/// `stamp` must be a valid readable pointer.
#[no_mangle]
pub unsafe extern "C" fn spanky_user_profile_has_verifiable_identity(
    stamp: *const ProfileMetadataStamp,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if stamp.is_null() {
            return -1;
        }
        i32::from(has_verifiable_identity(&*stamp))
    }))
    .unwrap_or(-1)
}

/// Evaluates `UserFeatureProfileService.HasVerifiedEditSnapshot`.
///
/// Returns `1` (verified), `0` (denied), or `-1` (null pointer / panic).
///
/// # Safety
/// `before` and `after` must be valid readable pointers.
#[no_mangle]
pub unsafe extern "C" fn spanky_user_profile_has_verified_edit_snapshot(
    profile_is_untrusted: u8,
    before: *const ProfileMetadataStamp,
    after: *const ProfileMetadataStamp,
    previously_saved: u8,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if before.is_null() || after.is_null() {
            return -1;
        }
        i32::from(has_verified_edit_snapshot(
            profile_is_untrusted != 0,
            &*before,
            &*after,
            previously_saved != 0,
        ))
    }))
    .unwrap_or(-1)
}

/// Evaluates `UserFeatureProfileService.CanReuseProfileCache`.
///
/// Returns `1` (reusable), `0` (must reload), or `-1` (null pointer / panic).
///
/// # Safety
/// `observed` and `saved` must be valid readable pointers.
#[no_mangle]
pub unsafe extern "C" fn spanky_user_profile_can_reuse_cache(
    has_cached: u8,
    cached_is_untrusted: u8,
    observed: *const ProfileMetadataStamp,
    saved: *const ProfileMetadataStamp,
    stable_invalid: u8,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if observed.is_null() || saved.is_null() {
            return -1;
        }
        i32::from(can_reuse_cache(
            has_cached != 0,
            cached_is_untrusted != 0,
            &*observed,
            &*saved,
            stable_invalid != 0,
        ))
    }))
    .unwrap_or(-1)
}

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

/// Deduplicates (preserving first occurrence) and sorts feature keys using exact
/// .NET `StringComparer.OrdinalIgnoreCase` ASCII semantics (uppercase folding),
/// rejecting any empty/whitespace key.
///
/// Writes surviving original indices into `out_indices`.
/// Returns:
/// - `>= 0`: count of canonical keys written to `out_indices`
/// - `PROFILE_CANON_INVALID_KEY` (`-2`): at least one key is null, empty, or whitespace
/// - `PROFILE_CANON_FALLBACK` (`-1`): non-ASCII key present or invalid buffers (defer to CLR)
///
/// # Safety
/// `buf`, when `buf_len > 0`, must be readable for `buf_len` units.
/// `offsets` and `lengths`, when `count > 0`, must be readable for `count` elements.
/// `out_indices`, when `out_cap > 0`, must be writable for `out_cap` elements.
#[no_mangle]
pub unsafe extern "C" fn spanky_user_profile_canonicalize_keys(
    buf: *const u16,
    buf_len: usize,
    offsets: *const i32,
    lengths: *const i32,
    count: usize,
    out_indices: *mut i32,
    out_cap: usize,
) -> isize {
    catch_unwind(AssertUnwindSafe(|| {
        if count == 0 {
            return 0;
        }
        if offsets.is_null()
            || lengths.is_null()
            || out_indices.is_null()
            || out_cap < count
            || i32::try_from(count).is_err()
        {
            return PROFILE_CANON_FALLBACK;
        }
        if buf_len > 0 && buf.is_null() {
            return PROFILE_CANON_FALLBACK;
        }

        let data: &[u16] = if buf_len == 0 {
            &[]
        } else {
            std::slice::from_raw_parts(buf, buf_len)
        };
        let offs = std::slice::from_raw_parts(offsets, count);
        let lens = std::slice::from_raw_parts(lengths, count);

        let mut seen: HashSet<Vec<u8>> = HashSet::with_capacity(count);
        let mut kept: Vec<(i32, Vec<u8>)> = Vec::with_capacity(count);

        for i in 0..count {
            if lens[i] < 0 {
                return PROFILE_CANON_INVALID_KEY;
            }
            let Ok(off) = usize::try_from(offs[i]) else {
                return PROFILE_CANON_FALLBACK;
            };
            let Ok(len) = usize::try_from(lens[i]) else {
                return PROFILE_CANON_FALLBACK;
            };
            let Some(end) = off.checked_add(len) else {
                return PROFILE_CANON_FALLBACK;
            };
            if end > data.len() {
                return PROFILE_CANON_FALLBACK;
            }
            let slice = &data[off..end];
            if !slice.iter().all(|&u| u < 0x0080) {
                return PROFILE_CANON_FALLBACK;
            }
            if !slice.iter().any(|&u| !is_ascii_whitespace(u)) {
                return PROFILE_CANON_INVALID_KEY;
            }

            let mut upper = Vec::with_capacity(slice.len());
            for &u in slice {
                upper.push(to_ascii_upper(u) as u8);
            }
            if seen.insert(upper.clone()) {
                let Ok(idx) = i32::try_from(i) else {
                    return PROFILE_CANON_FALLBACK;
                };
                kept.push((idx, upper));
            }
        }

        // Exact .NET StringComparer.OrdinalIgnoreCase ordering on ASCII uses uppercase code points.
        kept.sort_by(|a, b| a.1.cmp(&b.1));
        for (pos, (orig_idx, _)) in kept.iter().enumerate() {
            *out_indices.add(pos) = *orig_idx;
        }
        isize::try_from(kept.len()).unwrap_or(PROFILE_CANON_FALLBACK)
    }))
    .unwrap_or(PROFILE_CANON_FALLBACK)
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

#[cfg(test)]
mod tests {
    use super::*;

    fn pack_utf16(items: &[&str]) -> (Vec<u16>, Vec<i32>, Vec<i32>) {
        let mut buf = Vec::new();
        let mut offs = Vec::with_capacity(items.len());
        let mut lens = Vec::with_capacity(items.len());
        for s in items {
            offs.push(buf.len() as i32);
            let units: Vec<u16> = s.encode_utf16().collect();
            lens.push(units.len() as i32);
            buf.extend_from_slice(&units);
        }
        (buf, offs, lens)
    }

    fn sample_stamp(exists: bool, identity: u64) -> ProfileMetadataStamp {
        ProfileMetadataStamp {
            last_write_utc_ticks: 638_966_784_000_000_000,
            length: 128,
            creation_utc_ticks: 638_966_748_000_000_000,
            file_identity: identity,
            exists: u8::from(exists),
            _reserved: [0; 7],
        }
    }

    #[test]
    fn repr_c_struct_size_matches_abi() {
        assert_eq!(std::mem::size_of::<ProfileMetadataStamp>(), 40);
    }

    #[test]
    fn metadata_identity_cache_and_edit_snapshot_rules() {
        let valid = sample_stamp(true, 7);
        let no_id = sample_stamp(true, 0);
        let missing = sample_stamp(false, 0);
        let changed = sample_stamp(true, 8);

        unsafe {
            assert_eq!(spanky_user_profile_has_verifiable_identity(&valid), 1);
            assert_eq!(spanky_user_profile_has_verifiable_identity(&missing), 1);
            assert_eq!(spanky_user_profile_has_verifiable_identity(&no_id), 0);
            assert_eq!(
                spanky_user_profile_has_verifiable_identity(std::ptr::null()),
                -1
            );

            // Cache reuse
            assert_eq!(
                spanky_user_profile_can_reuse_cache(1, 0, &valid, &valid, 0),
                1
            );
            assert_eq!(
                spanky_user_profile_can_reuse_cache(1, 0, &no_id, &no_id, 0),
                0
            );
            assert_eq!(
                spanky_user_profile_can_reuse_cache(1, 1, &valid, &valid, 1),
                1
            );
            assert_eq!(
                spanky_user_profile_can_reuse_cache(1, 1, &valid, &valid, 0),
                0
            );
            assert_eq!(
                spanky_user_profile_can_reuse_cache(1, 0, &valid, &changed, 0),
                0
            );
            assert_eq!(
                spanky_user_profile_can_reuse_cache(0, 0, &valid, &valid, 0),
                0
            );

            // Verified edit snapshot
            assert_eq!(
                spanky_user_profile_has_verified_edit_snapshot(0, &valid, &valid, 0),
                1
            );
            assert_eq!(
                spanky_user_profile_has_verified_edit_snapshot(0, &valid, &valid, 1),
                1
            );
            assert_eq!(
                spanky_user_profile_has_verified_edit_snapshot(0, &no_id, &no_id, 0),
                0
            );
            assert_eq!(
                spanky_user_profile_has_verified_edit_snapshot(0, &valid, &changed, 0),
                0
            );
            assert_eq!(
                spanky_user_profile_has_verified_edit_snapshot(0, &missing, &missing, 1),
                0
            );
            assert_eq!(
                spanky_user_profile_has_verified_edit_snapshot(0, &missing, &missing, 0),
                1
            );
            assert_eq!(
                spanky_user_profile_has_verified_edit_snapshot(1, &valid, &valid, 0),
                0
            );
        }
    }

    #[test]
    fn raw_utf8_bounds_and_bom() {
        let mut bom = 99usize;
        let plain = b"{\"KeepFeatures\":[\"updates\"]}";
        let with_bom = [0xEFu8, 0xBB, 0xBF, b'{', b'}'];
        let invalid_utf8 = [0x7Bu8, 0x22, 0xFF, 0x22, 0x7D];
        let at_limit = vec![b' '; MAX_PROFILE_BYTES];
        let over_limit = vec![b' '; MAX_PROFILE_BYTES + 1];

        unsafe {
            assert_eq!(
                spanky_user_profile_validate_raw_utf8(plain.as_ptr(), plain.len(), &mut bom),
                PROFILE_RAW_OK
            );
            assert_eq!(bom, 0);

            assert_eq!(
                spanky_user_profile_validate_raw_utf8(with_bom.as_ptr(), with_bom.len(), &mut bom),
                PROFILE_RAW_OK
            );
            assert_eq!(bom, 3);

            assert_eq!(
                spanky_user_profile_validate_raw_utf8(
                    invalid_utf8.as_ptr(),
                    invalid_utf8.len(),
                    &mut bom
                ),
                PROFILE_RAW_INVALID_UTF8
            );

            assert_eq!(
                spanky_user_profile_validate_raw_utf8(at_limit.as_ptr(), at_limit.len(), &mut bom),
                PROFILE_RAW_OK
            );
            assert_eq!(
                spanky_user_profile_validate_raw_utf8(
                    over_limit.as_ptr(),
                    over_limit.len(),
                    &mut bom
                ),
                PROFILE_RAW_TOO_LARGE
            );
        }

        assert_eq!(
            spanky_user_profile_byte_size_allowed(MAX_PROFILE_BYTES as i64),
            1
        );
        assert_eq!(
            spanky_user_profile_byte_size_allowed((MAX_PROFILE_BYTES + 1) as i64),
            0
        );
        assert_eq!(spanky_user_profile_byte_size_allowed(-1), -1);
    }

    #[test]
    fn key_validation_and_keeps_lookup() {
        let valid_key: Vec<u16> = "keepapp:discord\0".encode_utf16().collect();
        let blank_key: Vec<u16> = "  \t\r\n\0".encode_utf16().collect();
        let unicode_only: Vec<u16> = "\u{00A0}\0".encode_utf16().collect();

        unsafe {
            assert_eq!(
                spanky_user_profile_validate_key_utf16(valid_key.as_ptr()),
                1
            );
            assert_eq!(
                spanky_user_profile_validate_key_utf16(blank_key.as_ptr()),
                0
            );
            assert_eq!(spanky_user_profile_validate_key_utf16(std::ptr::null()), 0);
            assert_eq!(
                spanky_user_profile_validate_key_utf16(unicode_only.as_ptr()),
                -1
            );
        }

        let (buf, offs, lens) = pack_utf16(&["updates", "rdp", "keepapp:discord"]);
        let needle_hit: Vec<u16> = "KEEPAPP:DISCORD".encode_utf16().collect();
        let needle_miss: Vec<u16> = "gpu".encode_utf16().collect();

        unsafe {
            assert_eq!(
                spanky_user_profile_keeps_key(
                    0,
                    buf.as_ptr(),
                    buf.len(),
                    offs.as_ptr(),
                    lens.as_ptr(),
                    offs.len(),
                    needle_hit.as_ptr(),
                    needle_hit.len()
                ),
                1
            );
            assert_eq!(
                spanky_user_profile_keeps_key(
                    0,
                    buf.as_ptr(),
                    buf.len(),
                    offs.as_ptr(),
                    lens.as_ptr(),
                    offs.len(),
                    needle_miss.as_ptr(),
                    needle_miss.len()
                ),
                0
            );
            // Untrusted profile never keeps anything
            assert_eq!(
                spanky_user_profile_keeps_key(
                    1,
                    buf.as_ptr(),
                    buf.len(),
                    offs.as_ptr(),
                    lens.as_ptr(),
                    offs.len(),
                    needle_hit.as_ptr(),
                    needle_hit.len()
                ),
                0
            );
        }
    }

    #[test]
    fn canonicalize_keys_matches_clr_ordinal_ignore_case() {
        // Note: '_' (95) sorts AFTER 'a' -> 'A' (65) under .NET StringComparer.OrdinalIgnoreCase!
        let input = ["store", "UPDATES", "_custom", "updates", "alpha"];
        let (buf, offs, lens) = pack_utf16(&input);
        let mut out = [0i32; 5];

        unsafe {
            let n = spanky_user_profile_canonicalize_keys(
                buf.as_ptr(),
                buf.len(),
                offs.as_ptr(),
                lens.as_ptr(),
                input.len(),
                out.as_mut_ptr(),
                out.len(),
            );
            assert_eq!(n, 4);
            let ordered: Vec<&str> = out[..4].iter().map(|&idx| input[idx as usize]).collect();
            // First occurrence "UPDATES" preserved over later "updates"; "_custom" after "UPDATES".
            assert_eq!(ordered, vec!["alpha", "store", "UPDATES", "_custom"]);
        }

        // Whitespace key rejected with PROFILE_CANON_INVALID_KEY
        let bad = ["updates", "   "];
        let (b_buf, b_offs, b_lens) = pack_utf16(&bad);
        let mut b_out = [0i32; 2];
        unsafe {
            assert_eq!(
                spanky_user_profile_canonicalize_keys(
                    b_buf.as_ptr(),
                    b_buf.len(),
                    b_offs.as_ptr(),
                    b_lens.as_ptr(),
                    bad.len(),
                    b_out.as_mut_ptr(),
                    b_out.len(),
                ),
                PROFILE_CANON_INVALID_KEY
            );
        }

        // Non-ASCII triggers CLR fallback
        let uni = ["updates", "čeština"];
        let (u_buf, u_offs, u_lens) = pack_utf16(&uni);
        let mut u_out = [0i32; 2];
        unsafe {
            assert_eq!(
                spanky_user_profile_canonicalize_keys(
                    u_buf.as_ptr(),
                    u_buf.len(),
                    u_offs.as_ptr(),
                    u_lens.as_ptr(),
                    uni.len(),
                    u_out.as_mut_ptr(),
                    u_out.len(),
                ),
                PROFILE_CANON_FALLBACK
            );
        }
    }

    #[test]
    fn read_failure_classification() {
        let mut use_defaults = 0u8;
        let mut is_untrusted = 0u8;
        let mut stable_invalid = 0u8;
        unsafe {
            assert_eq!(
                spanky_user_profile_classify_read_failure(
                    PROFILE_FAILURE_NOT_FOUND,
                    &mut use_defaults,
                    &mut is_untrusted,
                    &mut stable_invalid
                ),
                1
            );
            assert_eq!((use_defaults, is_untrusted, stable_invalid), (1, 0, 0));

            for stable in [
                PROFILE_FAILURE_JSON,
                PROFILE_FAILURE_INVALID_DATA,
                PROFILE_FAILURE_INVALID_UTF8,
            ] {
                assert_eq!(
                    spanky_user_profile_classify_read_failure(
                        stable,
                        &mut use_defaults,
                        &mut is_untrusted,
                        &mut stable_invalid
                    ),
                    1
                );
                assert_eq!((use_defaults, is_untrusted, stable_invalid), (0, 1, 1));
            }

            assert_eq!(
                spanky_user_profile_classify_read_failure(
                    PROFILE_FAILURE_TRANSIENT_IO,
                    &mut use_defaults,
                    &mut is_untrusted,
                    &mut stable_invalid
                ),
                1
            );
            assert_eq!((use_defaults, is_untrusted, stable_invalid), (0, 1, 0));

            assert_eq!(
                spanky_user_profile_classify_read_failure(
                    99,
                    &mut use_defaults,
                    &mut is_untrusted,
                    &mut stable_invalid
                ),
                -1
            );
        }
    }
}
