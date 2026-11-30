//! Authenticode verification through `wintrust.dll` and `crypt32.dll`.
//!
//! Both modules are loaded explicitly from `System32` and every entry point is
//! resolved by name, so a stray copy in the working directory can never be
//! picked up. Only the verification mechanics live here: the signer-fragment
//! policy and every user-facing string stay with the caller, because a
//! case-insensitive substring decision must keep exactly its managed meaning.

use std::ffi::c_void;
use std::fs::File;
use std::io::{Read, Seek, SeekFrom};
use std::ptr::{null, null_mut};
use std::sync::{Mutex, OnceLock};
use windows::core::{s, GUID, PCSTR, PCWSTR};
use windows::Win32::Foundation::{GetLastError, HMODULE};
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
const CERT_NAME_RDN_TYPE: u32 = 2;
const CERT_NAME_STR_REVERSE_FLAG: u32 = 0x0200_0000;
const CERT_X500_NAME_STR: u32 = 3;
const MAX_SUBJECT_UNITS: u32 = 4096;
const MAX_SIGNER_INFO_BYTES: u32 = 1_048_576;
const QUERY_OBJECT_FILE: u32 = 1;
const QUERY_CONTENT_CERT: u32 = 1;
const QUERY_CONTENT_SERIALIZED_CERT: u32 = 5;
const QUERY_CONTENT_PKCS7_SIGNED: u32 = 8;
const QUERY_CONTENT_PKCS7_SIGNED_EMBED: u32 = 10;
const QUERY_CONTENT_PFX: u32 = 12;
const QUERY_CONTENT_FLAGS: u32 = (1 << QUERY_CONTENT_CERT)
    | (1 << QUERY_CONTENT_SERIALIZED_CERT)
    | (1 << QUERY_CONTENT_PKCS7_SIGNED)
    | (1 << QUERY_CONTENT_PKCS7_SIGNED_EMBED)
    | (1 << QUERY_CONTENT_PFX);
const QUERY_FORMAT_FLAGS: u32 = 2 | 4 | 8;
const CMSG_SIGNER_COUNT_PARAM: u32 = 5;
const CMSG_SIGNER_INFO_PARAM: u32 = 6;
const CERT_FIND_SUBJECT_CERT: u32 = 11 << 16;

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

pub const METADATA_SIGNED: i32 = 0;
pub const METADATA_UNSIGNED: i32 = 1;
pub const METADATA_BAD_ARGS: i32 = -1;
pub const METADATA_UNAVAILABLE: i32 = -2;
pub const METADATA_UNSUPPORTED: i32 = -3;
pub const METADATA_TOO_LONG: i32 = -4;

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

#[repr(C)]
struct CryptBlob {
    cb_data: u32,
    _align: u32,
    data: *const u8,
}

#[repr(C)]
struct CryptAlgorithmIdentifier {
    object_id: *const u8,
    parameters: CryptBlob,
}

#[repr(C)]
struct CmsgSignerInfoPrefix {
    version: u32,
    _align: u32,
    issuer: CryptBlob,
    serial_number: CryptBlob,
}

#[repr(C)]
struct CertInfoPrefix {
    version: u32,
    _align: u32,
    serial_number: CryptBlob,
    signature_algorithm: CryptAlgorithmIdentifier,
    issuer: CryptBlob,
}

// WinVerifyTrust rejects both structures by cbStruct, so a layout drift has to
// fail at compile time instead of turning every signature into a refusal.
const _: () = assert!(std::mem::size_of::<WintrustFileInfo>() == 32);
const _: () = assert!(std::mem::size_of::<WintrustData>() == 80);
const _: () = assert!(std::mem::size_of::<CertProvCertHead>() == 16);
const _: () = assert!(std::mem::size_of::<CryptBlob>() == 16);
const _: () = assert!(std::mem::size_of::<CryptAlgorithmIdentifier>() == 24);
const _: () = assert!(std::mem::size_of::<CmsgSignerInfoPrefix>() == 40);
const _: () = assert!(std::mem::size_of::<CertInfoPrefix>() == 64);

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

type CryptQueryObjectFn = unsafe extern "system" fn(
    object_type: u32,
    object: *const c_void,
    expected_content: u32,
    expected_format: u32,
    flags: u32,
    encoding: *mut u32,
    content_type: *mut u32,
    format_type: *mut u32,
    store: *mut *mut c_void,
    message: *mut *mut c_void,
    context: *mut *const c_void,
) -> i32;
type CryptMsgGetParamFn = unsafe extern "system" fn(
    message: *mut c_void,
    parameter: u32,
    index: u32,
    data: *mut c_void,
    size: *mut u32,
) -> i32;
type CertFindCertificateInStoreFn = unsafe extern "system" fn(
    store: *mut c_void,
    encoding: u32,
    flags: u32,
    find_type: u32,
    find_parameter: *const c_void,
    previous: *const c_void,
) -> *const c_void;
type CertFreeCertificateContextFn = unsafe extern "system" fn(context: *const c_void) -> i32;
type CertCloseStoreFn = unsafe extern "system" fn(store: *mut c_void, flags: u32) -> i32;
type CryptMsgCloseFn = unsafe extern "system" fn(message: *mut c_void) -> i32;

struct MetadataApi {
    query_object: CryptQueryObjectFn,
    message_get_param: CryptMsgGetParamFn,
    find_certificate: CertFindCertificateInStoreFn,
    free_certificate: CertFreeCertificateContextFn,
    close_store: CertCloseStoreFn,
    close_message: CryptMsgCloseFn,
    cert_name_string: CertGetNameStringFn,
}

impl MetadataApi {
    fn load() -> Option<Self> {
        let crypt32 = load_module("crypt32.dll")?;
        Some(Self {
            query_object: lookup(crypt32, s!("CryptQueryObject"))?,
            message_get_param: lookup(crypt32, s!("CryptMsgGetParam"))?,
            find_certificate: lookup(crypt32, s!("CertFindCertificateInStore"))?,
            free_certificate: lookup(crypt32, s!("CertFreeCertificateContext"))?,
            close_store: lookup(crypt32, s!("CertCloseStore"))?,
            close_message: lookup(crypt32, s!("CryptMsgClose"))?,
            cert_name_string: lookup(crypt32, s!("CertGetNameStringW"))?,
        })
    }
}

fn metadata_api() -> Option<&'static MetadataApi> {
    static CACHE: OnceLock<Mutex<Option<&'static MetadataApi>>> = OnceLock::new();
    let mut slot = CACHE
        .get_or_init(|| Mutex::new(None))
        .lock()
        .unwrap_or_else(|poisoned| poisoned.into_inner());
    if slot.is_none() {
        *slot = Some(Box::leak(Box::new(MetadataApi::load()?)));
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

fn query_content_flags(path: &str) -> u32 {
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

/// Reads the embedded signer without deciding whether its chain is trusted.
/// This intentionally follows `CreateFromSignedFile`, not `WinVerifyTrust`.
///
/// # Safety
/// `signer` must point to `signer_capacity` writable bytes and `status`, when
/// present, to a writable `u32` for the duration of the call.
pub unsafe fn signer_metadata(
    path: &str,
    signer: *mut u8,
    signer_capacity: usize,
    status: *mut u32,
) -> i32 {
    if path.is_empty() || signer.is_null() || signer_capacity < 2 {
        return METADATA_BAD_ARGS;
    }
    report(status, 0);
    let Some(api) = metadata_api() else {
        return METADATA_UNAVAILABLE;
    };
    let wide = wide_path(path);
    let mut encoding = 0u32;
    let mut content_type = 0u32;
    let mut format_type = 0u32;
    let mut store = null_mut();
    let mut message = null_mut();
    let mut context = null();
    let queried = unsafe {
        (api.query_object)(
            QUERY_OBJECT_FILE,
            wide.as_ptr().cast(),
            query_content_flags(path),
            QUERY_FORMAT_FLAGS,
            0,
            &mut encoding,
            &mut content_type,
            &mut format_type,
            &mut store,
            &mut message,
            &mut context,
        )
    };
    if queried == 0 {
        report(status, unsafe { GetLastError() }.0);
        return METADATA_UNSIGNED;
    }

    let mut name = None;
    let verdict = match content_type {
        QUERY_CONTENT_CERT | QUERY_CONTENT_SERIALIZED_CERT => {
            if context.is_null() {
                report(status, u32::MAX);
                METADATA_UNSIGNED
            } else {
                match certificate_name(api, context) {
                    Ok(value) => {
                        name = Some(value);
                        METADATA_SIGNED
                    }
                    Err(value) => value,
                }
            }
        }
        QUERY_CONTENT_PKCS7_SIGNED | QUERY_CONTENT_PKCS7_SIGNED_EMBED => {
            if !context.is_null() {
                let _ = (api.free_certificate)(context);
                context = null();
            }
            match message_signer_name(api, message, store, encoding, status) {
                Ok(value) => {
                    name = Some(value);
                    METADATA_SIGNED
                }
                Err(value) => value,
            }
        }
        QUERY_CONTENT_PFX => {
            report(status, content_type);
            METADATA_UNSUPPORTED
        }
        _ => {
            report(status, content_type);
            METADATA_UNSUPPORTED
        }
    };

    if !context.is_null() {
        let _ = (api.free_certificate)(context);
    }
    if !message.is_null() {
        let _ = (api.close_message)(message);
    }
    if !store.is_null() {
        let _ = (api.close_store)(store, 0);
    }

    let Some(name) = name else {
        return verdict;
    };
    if name.len() + 1 > signer_capacity {
        return METADATA_TOO_LONG;
    }
    std::ptr::copy_nonoverlapping(name.as_ptr(), signer, name.len());
    *signer.add(name.len()) = 0;
    verdict
}

unsafe fn message_signer_name(
    api: &MetadataApi,
    message: *mut c_void,
    store: *mut c_void,
    encoding: u32,
    status: *mut u32,
) -> Result<String, i32> {
    if message.is_null() || store.is_null() {
        report(status, u32::MAX);
        return Err(METADATA_UNSIGNED);
    }

    let mut count = 0u32;
    let mut size = std::mem::size_of::<u32>() as u32;
    if (api.message_get_param)(
        message,
        CMSG_SIGNER_COUNT_PARAM,
        0,
        (&mut count as *mut u32).cast(),
        &mut size,
    ) == 0
    {
        report(status, unsafe { GetLastError() }.0);
        return Err(METADATA_UNSIGNED);
    }
    if count == 0 {
        return Err(METADATA_UNSIGNED);
    }

    size = 0;
    if (api.message_get_param)(message, CMSG_SIGNER_INFO_PARAM, 0, null_mut(), &mut size) == 0 {
        report(status, unsafe { GetLastError() }.0);
        return Err(METADATA_UNSIGNED);
    }
    if size < std::mem::size_of::<CmsgSignerInfoPrefix>() as u32 {
        return Err(METADATA_UNSIGNED);
    }
    if size > MAX_SIGNER_INFO_BYTES {
        report(status, size);
        return Err(METADATA_UNSUPPORTED);
    }
    let mut bytes = vec![0u8; size as usize];
    if (api.message_get_param)(
        message,
        CMSG_SIGNER_INFO_PARAM,
        0,
        bytes.as_mut_ptr().cast(),
        &mut size,
    ) == 0
    {
        report(status, unsafe { GetLastError() }.0);
        return Err(METADATA_UNSIGNED);
    }
    if size < std::mem::size_of::<CmsgSignerInfoPrefix>() as u32 {
        return Err(METADATA_UNSIGNED);
    }
    let signer_info = std::ptr::read_unaligned(bytes.as_ptr().cast::<CmsgSignerInfoPrefix>());
    let cert_info = CertInfoPrefix {
        version: 0,
        _align: 0,
        serial_number: signer_info.serial_number,
        signature_algorithm: CryptAlgorithmIdentifier {
            object_id: null(),
            parameters: CryptBlob {
                cb_data: 0,
                _align: 0,
                data: null(),
            },
        },
        issuer: signer_info.issuer,
    };
    let certificate = (api.find_certificate)(
        store,
        encoding,
        0,
        CERT_FIND_SUBJECT_CERT,
        (&cert_info as *const CertInfoPrefix).cast(),
        null(),
    );
    if certificate.is_null() {
        report(status, unsafe { GetLastError() }.0);
        return Err(METADATA_UNSIGNED);
    }
    let result = certificate_name(api, certificate);
    let _ = (api.free_certificate)(certificate);
    result
}

unsafe fn certificate_name(api: &MetadataApi, certificate: *const c_void) -> Result<String, i32> {
    let string_type = CERT_X500_NAME_STR | CERT_NAME_STR_REVERSE_FLAG;
    let simple =
        certificate_name_of_type(api, certificate, CERT_NAME_SIMPLE_DISPLAY_TYPE, string_type)?;
    if !simple.chars().all(char::is_whitespace) {
        return Ok(simple);
    }
    certificate_name_of_type(api, certificate, CERT_NAME_RDN_TYPE, string_type)
}

unsafe fn certificate_name_of_type(
    api: &MetadataApi,
    certificate: *const c_void,
    name_type: u32,
    string_type: u32,
) -> Result<String, i32> {
    let needed = (api.cert_name_string)(
        certificate,
        name_type,
        0,
        (&string_type as *const u32).cast_mut().cast(),
        null_mut(),
        0,
    );
    if needed <= 1 {
        return Ok(String::new());
    }
    if needed > MAX_SUBJECT_UNITS {
        return Err(METADATA_TOO_LONG);
    }
    let mut buffer = vec![0u16; needed as usize];
    let written = (api.cert_name_string)(
        certificate,
        name_type,
        0,
        (&string_type as *const u32).cast_mut().cast(),
        buffer.as_mut_ptr(),
        needed,
    );
    if written <= 1 {
        return Ok(String::new());
    }
    let end = buffer
        .iter()
        .position(|&unit| unit == 0)
        .unwrap_or(buffer.len());
    String::from_utf16(&buffer[..end]).map_err(|_| METADATA_UNSUPPORTED)
}
