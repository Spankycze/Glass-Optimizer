//! Authenticode: signature verification, signed-file triage and signer metadata.

use crate::{authenticode, read_bounded_utf16};

/// Verifies the Authenticode signature of `path`, writes the signer display name
/// as NUL-terminated UTF-8 into `signer` and reports the raw completion code in
/// `status`. `0` is a valid signature with a name; `-1`, `-2` and `-5` mean no
/// verdict was reached so the caller keeps its own implementation, while `-3`
/// and `-4` are the OS answer. The signer-fragment policy deliberately stays
/// with the caller.
///
/// # Safety
/// `path` must be a UTF-16 string of at most 32767 units, `signer` must point to
/// `signer_capacity` writable bytes and `status`, when present, to a writable
/// `u32`.
#[no_mangle]
pub unsafe extern "C" fn spanky_authenticode_verify(
    path: *const u16,
    signer: *mut u8,
    signer_capacity: usize,
    status: *mut u32,
) -> i32 {
    let Some(path) = read_bounded_utf16(path, 32767) else {
        return authenticode::REFUSED_ARGS;
    };
    authenticode::verify(&path, signer, signer_capacity, status)
}

/// Answers `1` for a valid signature, `0` for a refusal, `-1` for an unusable
/// path and `-2` when wintrust could not be bound, so a caller never mistakes a
/// missing entry point for an unsigned file.
///
/// # Safety
/// `path` must be a UTF-16 string of at most 32767 units.
#[no_mangle]
pub unsafe extern "C" fn spanky_probe_file_signed(path: *const u16) -> i32 {
    let Some(path) = read_bounded_utf16(path, 32767) else {
        return authenticode::PROBE_BAD_ARGS;
    };
    authenticode::is_signed(&path)
}

/// Reads only the embedded signer metadata and never evaluates certificate
/// trust. `0` carries a UTF-8 name, `1` means no readable signer, and negative
/// values leave the decision to the managed fallback.
///
/// # Safety
/// `path` must be a UTF-16 string of at most 32767 units, `signer` must point to
/// `signer_capacity` writable bytes and `status`, when present, to a writable
/// `u32` for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_authenticode_signer_utf8(
    path: *const u16,
    signer: *mut u8,
    signer_capacity: usize,
    status: *mut u32,
) -> i32 {
    let Some(path) = read_bounded_utf16(path, 32767) else {
        return authenticode::METADATA_BAD_ARGS;
    };
    authenticode::signer_metadata(&path, signer, signer_capacity, status)
}
