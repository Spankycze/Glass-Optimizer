//! Raw `wintrust`/`crypt32` ABI: constants, structures and entry-point shapes.

use std::ffi::c_void;
use windows::core::GUID;

/// Signature verification without UI, the action id every caller uses.
pub(crate) const GENERIC_VERIFY_V2: GUID = GUID::from_values(
    0x00AA_C56B,
    0xCD44,
    0x11D0,
    [0x8C, 0xC2, 0x00, 0xC0, 0x4F, 0xC2, 0x95, 0xEE],
);

pub(crate) const WTD_UI_NONE: u32 = 2;
pub(crate) const WTD_REVOKE_WHOLE_CHAIN: u32 = 1;
pub(crate) const WTD_CHOICE_FILE: u32 = 1;
pub(crate) const WTD_STATE_ACTION_VERIFY: u32 = 1;
pub(crate) const WTD_STATE_ACTION_CLOSE: u32 = 2;
pub(crate) const WTD_SAFER_FLAG: u32 = 0x0000_0020;
pub(crate) const CERT_NAME_SIMPLE_DISPLAY_TYPE: u32 = 4;
pub(crate) const CERT_NAME_RDN_TYPE: u32 = 2;
pub(crate) const CERT_NAME_STR_REVERSE_FLAG: u32 = 0x0200_0000;
pub(crate) const CERT_X500_NAME_STR: u32 = 3;
pub(crate) const MAX_SUBJECT_UNITS: u32 = 4096;
pub(crate) const MAX_SIGNER_INFO_BYTES: u32 = 1_048_576;
pub(crate) const QUERY_OBJECT_FILE: u32 = 1;
pub(crate) const QUERY_CONTENT_CERT: u32 = 1;
pub(crate) const QUERY_CONTENT_SERIALIZED_CERT: u32 = 5;
pub(crate) const QUERY_CONTENT_PKCS7_SIGNED: u32 = 8;
pub(crate) const QUERY_CONTENT_PKCS7_SIGNED_EMBED: u32 = 10;
pub(crate) const QUERY_CONTENT_PFX: u32 = 12;
pub(crate) const QUERY_CONTENT_FLAGS: u32 = (1 << QUERY_CONTENT_CERT)
    | (1 << QUERY_CONTENT_SERIALIZED_CERT)
    | (1 << QUERY_CONTENT_PKCS7_SIGNED)
    | (1 << QUERY_CONTENT_PKCS7_SIGNED_EMBED)
    | (1 << QUERY_CONTENT_PFX);
pub(crate) const QUERY_FORMAT_FLAGS: u32 = 2 | 4 | 8;
pub(crate) const CMSG_SIGNER_COUNT_PARAM: u32 = 5;
pub(crate) const CMSG_SIGNER_INFO_PARAM: u32 = 6;
pub(crate) const CERT_FIND_SUBJECT_CERT: u32 = 11 << 16;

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
pub(crate) struct WintrustFileInfo {
    pub(crate) cb_struct: u32,
    pub(crate) _align: u32,
    pub(crate) file_path: *const u16,
    pub(crate) file_handle: *mut c_void,
    pub(crate) known_subject: *const c_void,
}

#[repr(C)]
pub(crate) struct WintrustData {
    pub(crate) cb_struct: u32,
    pub(crate) _align: u32,
    pub(crate) policy_callback_data: *mut c_void,
    pub(crate) sip_client_data: *mut c_void,
    pub(crate) ui_choice: u32,
    pub(crate) revocation_checks: u32,
    pub(crate) union_choice: u32,
    pub(crate) _align_union: u32,
    pub(crate) file_info: *mut WintrustFileInfo,
    pub(crate) state_action: u32,
    pub(crate) _align_state: u32,
    pub(crate) state_data: *mut c_void,
    pub(crate) url_reference: *const u16,
    pub(crate) provider_flags: u32,
    pub(crate) ui_context: u32,
}

#[repr(C)]
pub(crate) struct CertProvCertHead {
    pub(crate) cb_struct: u32,
    pub(crate) _align: u32,
    pub(crate) cert_context: *const c_void,
}

#[repr(C)]
pub(crate) struct CryptBlob {
    pub(crate) cb_data: u32,
    pub(crate) _align: u32,
    pub(crate) data: *const u8,
}

#[repr(C)]
pub(crate) struct CryptAlgorithmIdentifier {
    pub(crate) object_id: *const u8,
    pub(crate) parameters: CryptBlob,
}

#[repr(C)]
pub(crate) struct CmsgSignerInfoPrefix {
    pub(crate) version: u32,
    pub(crate) _align: u32,
    pub(crate) issuer: CryptBlob,
    pub(crate) serial_number: CryptBlob,
}

#[repr(C)]
pub(crate) struct CertInfoPrefix {
    pub(crate) version: u32,
    pub(crate) _align: u32,
    pub(crate) serial_number: CryptBlob,
    pub(crate) signature_algorithm: CryptAlgorithmIdentifier,
    pub(crate) issuer: CryptBlob,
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

pub(crate) type WinVerifyTrustFn = unsafe extern "system" fn(
    hwnd: *mut c_void,
    action_id: *const GUID,
    data: *mut WintrustData,
) -> u32;
pub(crate) type ProvDataFromStateFn =
    unsafe extern "system" fn(state_data: *mut c_void) -> *mut c_void;
pub(crate) type SignerFromChainFn = unsafe extern "system" fn(
    prov_data: *mut c_void,
    signer_index: u32,
    counter_signer: i32,
    counter_signer_index: u32,
) -> *mut c_void;
pub(crate) type CertFromChainFn =
    unsafe extern "system" fn(signer: *mut c_void, cert_index: u32) -> *mut c_void;
pub(crate) type CertGetNameStringFn = unsafe extern "system" fn(
    cert_context: *const c_void,
    name_type: u32,
    flags: u32,
    type_parameter: *mut c_void,
    name: *mut u16,
    capacity: u32,
) -> u32;

pub(crate) type CryptQueryObjectFn = unsafe extern "system" fn(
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
pub(crate) type CryptMsgGetParamFn = unsafe extern "system" fn(
    message: *mut c_void,
    parameter: u32,
    index: u32,
    data: *mut c_void,
    size: *mut u32,
) -> i32;
pub(crate) type CertFindCertificateInStoreFn = unsafe extern "system" fn(
    store: *mut c_void,
    encoding: u32,
    flags: u32,
    find_type: u32,
    find_parameter: *const c_void,
    previous: *const c_void,
) -> *const c_void;
pub(crate) type CertFreeCertificateContextFn =
    unsafe extern "system" fn(context: *const c_void) -> i32;
pub(crate) type CertCloseStoreFn = unsafe extern "system" fn(store: *mut c_void, flags: u32) -> i32;
pub(crate) type CryptMsgCloseFn = unsafe extern "system" fn(message: *mut c_void) -> i32;
