//! Authenticode verification through `wintrust.dll` and `crypt32.dll`.
//!
//! Both modules are loaded explicitly from `System32` and every entry point is
//! resolved by name, so a stray copy in the working directory can never be
//! picked up. Only the verification mechanics live here: the signer-fragment
//! policy and every user-facing string stay with the caller, because a
//! case-insensitive substring decision must keep exactly its managed meaning.

use std::ffi::c_void;
use std::ptr::{null, null_mut};
use std::sync::{Mutex, OnceLock};
use windows::core::{s, GUID, PCSTR, PCWSTR};
use windows::Win32::Foundation::HMODULE;
use windows::Win32::System::LibraryLoader::{
    GetProcAddress, LoadLibraryExW, LOAD_LIBRARY_SEARCH_SYSTEM32,
};

/// Signature verification without UI, the action id every caller uses.
const GENERIC_VERIFY_V2: GUID = GUID::from_values(
    0x00AA_C56B,
    0xCD44,
    0x11D0,
    [0x8C, 0xC2, 0x00, 0xC0, 0x4F, 0xC2, 0x95, 0xEE],
);

const WTD_UI_NONE: u32 = 2;
const WTD_REVOKE_WHOLE_CHAIN: u32 = 1;
const WTD_CHOICE_FILE: u32 = 1;
const WTD_STATE_ACTION_VERIFY: u32 = 1;
const WTD_STATE_ACTION_CLOSE: u32 = 2;
const WTD_SAFER_FLAG: u32 = 0x0000_0020;
const CERT_NAME_SIMPLE_DISPLAY_TYPE: u32 = 4;
const MAX_SUBJECT_UNITS: u32 = 4096;

/// `0` carries a signer name. The negatives that end with a caller fallback
/// (`-1`, `-2`, `-5`) mean the native layer produced no verdict; `-3` and `-4`
/// are the OS answer itself, with the raw code reported to the caller.
pub const VERIFIED: i32 = 0;
pub const REFUSED_ARGS: i32 = -1;
pub const REFUSED_UNAVAILABLE: i32 = -2;
pub const REFUSED_TRUST: i32 = -3;
pub const REFUSED_SUBJECT: i32 = -4;
pub const REFUSED_TOO_LONG: i32 = -5;

/// Answers of the presence probe, kept separate so a caller can never read a
/// missing entry point as "unsigned".
pub const PROBE_SIGNED: i32 = 1;
pub const PROBE_UNSIGNED: i32 = 0;
pub const PROBE_BAD_ARGS: i32 = -1;
pub const PROBE_UNAVAILABLE: i32 = -2;

#[repr(C)]
struct WintrustFileInfo {
    cb_struct: u32,
    _align: u32,
    file_path: *const u16,
    file_handle: *mut c_void,
    known_subject: *const c_void,
}

#[repr(C)]
struct WintrustData {
    cb_struct: u32,
    _align: u32,
    policy_callback_data: *mut c_void,
    sip_client_data: *mut c_void,
    ui_choice: u32,
    revocation_checks: u32,
    union_choice: u32,
    _align_union: u32,
    file_info: *mut WintrustFileInfo,
    state_action: u32,
    _align_state: u32,
    state_data: *mut c_void,
    url_reference: *const u16,
    provider_flags: u32,
    ui_context: u32,
}

#[repr(C)]
struct CertProvCertHead {
    cb_struct: u32,
    _align: u32,
    cert_context: *const c_void,
}

// WinVerifyTrust rejects both structures by cbStruct, so a layout drift has to
// fail at compile time instead of turning every signature into a refusal.
const _: () = assert!(std::mem::size_of::<WintrustFileInfo>() == 32);
const _: () = assert!(std::mem::size_of::<WintrustData>() == 80);
const _: () = assert!(std::mem::size_of::<CertProvCertHead>() == 16);

type WinVerifyTrustFn = unsafe extern "system" fn(
    hwnd: *mut c_void,
    action_id: *const GUID,
    data: *mut WintrustData,
) -> u32;
type ProvDataFromStateFn = unsafe extern "system" fn(state_data: *mut c_void) -> *mut c_void;
type SignerFromChainFn = unsafe extern "system" fn(
    prov_data: *mut c_void,
    signer_index: u32,
    counter_signer: i32,
    counter_signer_index: u32,
) -> *mut c_void;
type CertFromChainFn =
    unsafe extern "system" fn(signer: *mut c_void, cert_index: u32) -> *mut c_void;
type CertGetNameStringFn = unsafe extern "system" fn(
    cert_context: *const c_void,
    name_type: u32,
    flags: u32,
    type_parameter: *mut c_void,
    name: *mut u16,
    capacity: u32,
) -> u32;

/// A complete helper set: `load` only succeeds when every entry point resolved,
/// so no call site has to guess whether the chain is usable.
struct Api {
    wintrust: WinVerifyTrustFn,
    prov_data_from_state: ProvDataFromStateFn,
    signer_from_chain: SignerFromChainFn,
    cert_from_chain: CertFromChainFn,
    cert_name_string: CertGetNameStringFn,
}

impl Api {
    fn load() -> Option<Self> {
        let wintrust = load_module("wintrust.dll")?;
        let crypt32 = load_module("crypt32.dll")?;
        Some(Self {
            wintrust: lookup(wintrust, s!("WinVerifyTrust"))?,
            prov_data_from_state: lookup(wintrust, s!("WTHelperProvDataFromStateData"))?,
            signer_from_chain: lookup(wintrust, s!("WTHelperGetProvSignerFromChain"))?,
            cert_from_chain: lookup(wintrust, s!("WTHelperGetProvCertFromChain"))?,
            cert_name_string: lookup(crypt32, s!("CertGetNameStringW"))?,
        })
    }
}

fn api() -> Option<&'static Api> {
    static CACHE: OnceLock<Mutex<Option<&'static Api>>> = OnceLock::new();
    let mut slot = CACHE
        .get_or_init(|| Mutex::new(None))
        .lock()
        .unwrap_or_else(|poisoned| poisoned.into_inner());
    if slot.is_none() {
        *slot = Some(Box::leak(Box::new(Api::load()?)));
    }
    *slot
}

fn report(status: *mut u32, value: u32) {
    if !status.is_null() {
        unsafe { std::ptr::write_unaligned(status, value) };
    }
}

/// `LoadLibraryExW` pins the module for the life of the process, which is what
/// the managed loader already did for the same two DLLs.
fn load_module(name: &str) -> Option<HMODULE> {
    let wide: Vec<u16> = name.encode_utf16().chain(std::iter::once(0)).collect();
    unsafe { LoadLibraryExW(PCWSTR(wide.as_ptr()), None, LOAD_LIBRARY_SEARCH_SYSTEM32) }.ok()
}

fn lookup<T>(module: HMODULE, name: PCSTR) -> Option<T> {
    let address = unsafe { GetProcAddress(module, name) };
    address?;
    // FARPROC carries the system ABI, which is the ABI of every entry point
    // resolved here.
    Some(unsafe { std::mem::transmute_copy(&address) })
}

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

fn wide_path(path: &str) -> Vec<u16> {
    path.encode_utf16().chain(std::iter::once(0)).collect()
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
