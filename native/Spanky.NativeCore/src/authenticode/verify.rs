//! `WinVerifyTrust` verification and the cheap presence probe.

use std::ffi::c_void;
use std::fs::File;
use std::io::{Read, Seek, SeekFrom};
use std::ptr::{null, null_mut};

use super::api::*;
use super::ffi::*;

/// Verifies `path` with whole-chain revocation checking, copies the signer
/// display name as NUL-terminated UTF-8 into `signer` and reports the raw
/// completion code in `status` so the caller can log the `WINTRUST_E_*` value
/// that explains a refusal.
///
/// # Safety
/// `signer` must point to `signer_capacity` writable bytes and `status`, when
/// present, to a writable `u32` for the duration of the call.
pub unsafe fn verify(path: &str, signer: *mut u8, signer_capacity: usize, status: *mut u32) -> i32 {
    if path.is_empty() || signer.is_null() || signer_capacity < 2 {
        return REFUSED_ARGS;
    }
    report(status, 0);
    let Some(api) = api() else {
        return REFUSED_UNAVAILABLE;
    };
    let wide = wide_path(path);
    let mut file = WintrustFileInfo {
        cb_struct: std::mem::size_of::<WintrustFileInfo>() as u32,
        _align: 0,
        file_path: wide.as_ptr(),
        file_handle: null_mut(),
        known_subject: null(),
    };
    let mut data = wintrust_data(
        &mut file,
        WTD_REVOKE_WHOLE_CHAIN,
        0,
        WTD_STATE_ACTION_VERIFY,
    );
    let trust_status =
        unsafe { (api.wintrust)(-1isize as *mut c_void, &GENERIC_VERIFY_V2, &mut data) };
    if trust_status != 0 {
        report(status, trust_status);
        close(api, &mut data);
        return REFUSED_TRUST;
    }

    let subject = signer_subject(api, data.state_data);
    // The verification context is released before the name is examined, so no
    // outcome can leave it behind.
    close(api, &mut data);

    let Some(subject) = subject else {
        return REFUSED_SUBJECT;
    };
    if subject.len() + 1 > signer_capacity {
        return REFUSED_TOO_LONG;
    }
    std::ptr::copy_nonoverlapping(subject.as_ptr(), signer, subject.len());
    *signer.add(subject.len()) = 0;
    VERIFIED
}

/// Answers only whether `path` carries a valid signature, with the provider
/// flags the managed probe used: no revocation check, no UI, and no state data
/// comes back, so there is nothing to close.
pub fn is_signed(path: &str) -> i32 {
    if path.is_empty() {
        return PROBE_BAD_ARGS;
    }
    let Some(api) = api() else {
        return PROBE_UNAVAILABLE;
    };
    let wide = wide_path(path);
    let mut file = WintrustFileInfo {
        cb_struct: std::mem::size_of::<WintrustFileInfo>() as u32,
        _align: 0,
        file_path: wide.as_ptr(),
        file_handle: null_mut(),
        known_subject: null(),
    };
    let mut data = wintrust_data(&mut file, 0, WTD_SAFER_FLAG, 0);
    let status = unsafe { (api.wintrust)(null_mut(), &GENERIC_VERIFY_V2, &mut data) };
    if status == 0 {
        PROBE_SIGNED
    } else {
        PROBE_UNSIGNED
    }
}

pub(crate) fn wide_path(path: &str) -> Vec<u16> {
    path.encode_utf16().chain(std::iter::once(0)).collect()
}

pub(crate) fn query_content_flags(path: &str) -> u32 {
    // A PE cannot also be a raw DER/PFX/base64 certificate, so those probes are impossible.
    if is_pe_file(path) {
        1 << QUERY_CONTENT_PKCS7_SIGNED_EMBED
    } else {
        QUERY_CONTENT_FLAGS
    }
}

fn is_pe_file(path: &str) -> bool {
    let Ok(mut file) = File::open(path) else {
        return false;
    };
    let mut dos = [0u8; 64];
    if file.read_exact(&mut dos).is_err() || &dos[..2] != b"MZ" {
        return false;
    }
    let pe_offset = u32::from_le_bytes([dos[0x3C], dos[0x3D], dos[0x3E], dos[0x3F]]) as u64;
    if file.seek(SeekFrom::Start(pe_offset)).is_err() {
        return false;
    }
    let mut signature = [0u8; 4];
    file.read_exact(&mut signature).is_ok() && signature == *b"PE\0\0"
}

fn wintrust_data(
    file: &mut WintrustFileInfo,
    revocation_checks: u32,
    provider_flags: u32,
    state_action: u32,
) -> WintrustData {
    WintrustData {
        cb_struct: std::mem::size_of::<WintrustData>() as u32,
        _align: 0,
        policy_callback_data: null_mut(),
        sip_client_data: null_mut(),
        ui_choice: WTD_UI_NONE,
        revocation_checks,
        union_choice: WTD_CHOICE_FILE,
        _align_union: 0,
        file_info: file,
        state_action,
        _align_state: 0,
        state_data: null_mut(),
        url_reference: null(),
        provider_flags,
        ui_context: 0,
    }
}

fn signer_subject(api: &Api, state_data: *mut c_void) -> Option<String> {
    if state_data.is_null() {
        return None;
    }
    let prov_data = unsafe { (api.prov_data_from_state)(state_data) };
    if prov_data.is_null() {
        return None;
    }
    // `fCounterSigner` is a 4-byte BOOL, exactly what the managed signature
    // marshalled for `false`.
    let signer = unsafe { (api.signer_from_chain)(prov_data, 0, 0, 0) };
    if signer.is_null() {
        return None;
    }
    let prov_cert = unsafe { (api.cert_from_chain)(signer, 0) };
    if prov_cert.is_null() {
        return None;
    }
    let head: CertProvCertHead = unsafe { std::ptr::read_unaligned(prov_cert.cast()) };
    if head.cert_context.is_null() {
        return None;
    }
    let needed = unsafe {
        (api.cert_name_string)(
            head.cert_context,
            CERT_NAME_SIMPLE_DISPLAY_TYPE,
            0,
            null_mut(),
            null_mut(),
            0,
        )
    };
    if needed <= 1 || needed > MAX_SUBJECT_UNITS {
        return None;
    }
    let mut buffer = vec![0u16; needed as usize];
    let written = unsafe {
        (api.cert_name_string)(
            head.cert_context,
            CERT_NAME_SIMPLE_DISPLAY_TYPE,
            0,
            null_mut(),
            buffer.as_mut_ptr(),
            needed,
        )
    };
    if written <= 1 {
        return None;
    }
    let end = buffer
        .iter()
        .position(|&unit| unit == 0)
        .unwrap_or(buffer.len());
    let name = String::from_utf16_lossy(&buffer[..end]);
    (!name.is_empty()).then_some(name)
}

unsafe fn close(api: &Api, data: &mut WintrustData) {
    if data.state_data.is_null() {
        return;
    }
    data.state_action = WTD_STATE_ACTION_CLOSE;
    // The close answer cannot change a verdict that was already reached, and no
    // state handle survives the call either way.
    let _ = (api.wintrust)(-1isize as *mut c_void, &GENERIC_VERIFY_V2, data);
}
