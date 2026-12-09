use super::*;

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
    let lookup = PackedLookup {
        is_untrusted,
        features_buf,
        features_buf_len,
        offsets,
        lengths,
        count,
        key,
        key_len,
    };
    catch_unwind(AssertUnwindSafe(|| {
        let slices = match keeps_key_slices(&lookup) {
            Ok(slices) => slices,
            Err(answer) => return answer,
        };
        let (features, offsets, lengths, key) = slices;
        match keeps_key(is_untrusted, features, offsets, lengths, key) {
            Kept::Yes => 1,
            Kept::No => 0,
            Kept::Deferred => -1,
        }
    }))
    .unwrap_or(-1)
}

/// The packed arguments of one `Keeps` lookup, kept together so the checks that
/// turn them into slices read as one step.
struct PackedLookup {
    is_untrusted: u8,
    features_buf: *const u16,
    features_buf_len: usize,
    offsets: *const i32,
    lengths: *const i32,
    count: usize,
    key: *const u16,
    key_len: usize,
}

/// The slices one lookup reads, once their lengths were honoured.
type PackedSlices<'a> = (&'a [u16], &'a [i32], &'a [i32], &'a [u16]);

/// The lookup's slices, or the answer the ABI gives for unusable arguments.
///
/// # Safety
/// Every pointer must be readable for the length passed with it once the checks
/// in this function accepted it.
unsafe fn keeps_key_slices(lookup: &PackedLookup) -> Result<PackedSlices<'_>, i32> {
    if lookup.is_untrusted != 0 || lookup.count == 0 || lookup.key.is_null() {
        return Err(0);
    }
    if lookup.offsets.is_null()
        || lookup.lengths.is_null()
        || (lookup.features_buf_len > 0 && lookup.features_buf.is_null())
    {
        return Err(-1);
    }
    Ok((
        units_or_empty(lookup.features_buf, lookup.features_buf_len),
        std::slice::from_raw_parts(lookup.offsets, lookup.count),
        std::slice::from_raw_parts(lookup.lengths, lookup.count),
        units_or_empty(lookup.key, lookup.key_len),
    ))
}

/// What `UserFeatureProfile.Keeps` answered for one lookup.
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub(super) enum Kept {
    Yes,
    No,
    /// The pair needs the CLR's ordinal comparison of non-ASCII text.
    Deferred,
}

/// `UserFeatureProfile.Keeps` over the packed slices, in the order the caller
/// packed the features.
pub(super) fn keeps_key(
    is_untrusted: u8,
    features: &[u16],
    offsets: &[i32],
    lengths: &[i32],
    key: &[u16],
) -> Kept {
    if is_untrusted != 0 || offsets.is_empty() {
        return Kept::No;
    }
    let key_ascii = key.iter().all(|&unit| unit < 0x0080);
    let mut saw_non_ascii_candidate = false;
    for (offset, length) in offsets.iter().zip(lengths) {
        let Some(candidate) = feature_span(features, *offset, *length) else {
            return Kept::Deferred;
        };
        if candidate.len() != key.len() {
            continue;
        }
        match compare_candidate(candidate, key, key_ascii) {
            Compared::Same => return Kept::Yes,
            Compared::Different => {}
            Compared::NeedsClr => saw_non_ascii_candidate = true,
        }
    }
    if !key_ascii || saw_non_ascii_candidate {
        return Kept::Deferred;
    }
    Kept::No
}

/// The span one packed feature names; offsets that do not land inside the buffer
/// are bad arguments rather than misses.
pub(super) fn feature_span(features: &[u16], offset: i32, length: i32) -> Option<&[u16]> {
    let offset = usize::try_from(offset).ok()?;
    let length = usize::try_from(length).ok()?;
    let end = offset.checked_add(length)?;
    if end > features.len() {
        return None;
    }
    Some(&features[offset..end])
}

/// How one same-length candidate compares with the key.
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub(super) enum Compared {
    Same,
    Different,
    /// The pair carries non-ASCII text, so the CLR has to answer it.
    NeedsClr,
}

/// One candidate against the key: ASCII pairs fold here, and non-ASCII text on
/// either side defers to the CLR, which owns the full fold table.
pub(super) fn compare_candidate(candidate: &[u16], key: &[u16], key_ascii: bool) -> Compared {
    if !key_ascii {
        return if candidate == key {
            Compared::Same
        } else {
            Compared::NeedsClr
        };
    }
    if candidate.iter().any(|&unit| unit >= 0x0080) {
        return Compared::NeedsClr;
    }
    if equals_ascii_ci(candidate, key) {
        Compared::Same
    } else {
        Compared::Different
    }
}

/// The units behind a bounded pointer; an empty length is an empty slice even
/// when the pointer is null, which is how the packed ABI spells "none".
///
/// # Safety
/// `pointer` must reference `length` readable `u16` values when `length` is not
/// zero, and stay that way for the returned borrow.
pub(super) unsafe fn units_or_empty<'a>(pointer: *const u16, length: usize) -> &'a [u16] {
    if length == 0 {
        &[]
    } else {
        std::slice::from_raw_parts(pointer, length)
    }
}
