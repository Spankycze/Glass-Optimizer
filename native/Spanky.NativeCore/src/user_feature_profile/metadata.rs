//! Fail-closed metadata identity, cache-reuse and verified-edit-snapshot rules
//! over the `ProfileMetadataStamp` ABI struct.

use std::panic::{catch_unwind, AssertUnwindSafe};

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
