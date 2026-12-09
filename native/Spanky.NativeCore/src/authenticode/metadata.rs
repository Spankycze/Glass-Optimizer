//! `CreateFromSignedFile`-style signer reading for files without a trust decision.

use std::ffi::c_void;
use std::ptr::{null, null_mut};
use windows::Win32::Foundation::GetLastError;

use super::api::*;
use super::ffi::*;
use super::verify::{query_content_flags, wide_path};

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
    if arguments_are_unusable(path, signer, signer_capacity) {
        return METADATA_BAD_ARGS;
    }
    report(status, 0);
    let Some(api) = metadata_api() else {
        return METADATA_UNAVAILABLE;
    };
    let wide = wide_path(path);
    let mut query = SignerQuery::default();
    if !unsafe { query.open(api, &wide, path) } {
        report(status, unsafe { GetLastError() }.0);
        return METADATA_UNSIGNED;
    }

    let mut name = None;
    let verdict = match content_kind(query.content_type) {
        ContentKind::Certificate => unsafe { certificate_verdict(api, &query, status, &mut name) },
        ContentKind::Pkcs7 => unsafe { message_verdict(api, &mut query, status, &mut name) },
        ContentKind::Unsupported => {
            report(status, query.content_type);
            METADATA_UNSUPPORTED
        }
    };
    unsafe { query.release(api) };

    let Some(name) = name else {
        return verdict;
    };
    match unsafe { write_signer_name(&name, signer, signer_capacity) } {
        Some(code) => code,
        None => verdict,
    }
}

pub(super) fn arguments_are_unusable(
    path: &str,
    signer: *const u8,
    signer_capacity: usize,
) -> bool {
    path.is_empty() || signer.is_null() || signer_capacity < 2
}

/// Which signer source the queried object carries.
#[derive(Debug, PartialEq, Eq, Clone, Copy)]
pub(super) enum ContentKind {
    Certificate,
    Pkcs7,
    Unsupported,
}

pub(super) fn content_kind(content_type: u32) -> ContentKind {
    match content_type {
        QUERY_CONTENT_CERT | QUERY_CONTENT_SERIALIZED_CERT => ContentKind::Certificate,
        QUERY_CONTENT_PKCS7_SIGNED | QUERY_CONTENT_PKCS7_SIGNED_EMBED => ContentKind::Pkcs7,
        _ => ContentKind::Unsupported,
    }
}

/// Writes the NUL-terminated name, or answers `METADATA_TOO_LONG` without
/// touching the caller's buffer.
///
/// # Safety
/// `signer` must point to `signer_capacity` writable bytes.
pub(super) unsafe fn write_signer_name(
    name: &str,
    signer: *mut u8,
    signer_capacity: usize,
) -> Option<i32> {
    if name.len() + 1 > signer_capacity {
        return Some(METADATA_TOO_LONG);
    }
    std::ptr::copy_nonoverlapping(name.as_ptr(), signer, name.len());
    *signer.add(name.len()) = 0;
    None
}

/// Handles returned by `CryptQueryObject` for one file.
#[derive(Default)]
pub(super) struct SignerQuery {
    encoding: u32,
    content_type: u32,
    format_type: u32,
    store: *mut c_void,
    message: *mut c_void,
    context: *const c_void,
}

impl SignerQuery {
    /// Queries the object; `false` means no signed content was found.
    unsafe fn open(&mut self, api: &MetadataApi, wide: &[u16], path: &str) -> bool {
        (api.query_object)(
            QUERY_OBJECT_FILE,
            wide.as_ptr().cast(),
            query_content_flags(path),
            QUERY_FORMAT_FLAGS,
            0,
            &mut self.encoding,
            &mut self.content_type,
            &mut self.format_type,
            &mut self.store,
            &mut self.message,
            &mut self.context,
        ) != 0
    }

    /// Releases every handle; no answer here can change a verdict already reached.
    unsafe fn release(&mut self, api: &MetadataApi) {
        if !self.context.is_null() {
            let _ = (api.free_certificate)(self.context);
            self.context = null();
        }
        if !self.message.is_null() {
            let _ = (api.close_message)(self.message);
        }
        if !self.store.is_null() {
            let _ = (api.close_store)(self.store, 0);
        }
    }
}

unsafe fn certificate_verdict(
    api: &MetadataApi,
    query: &SignerQuery,
    status: *mut u32,
    name: &mut Option<String>,
) -> i32 {
    if query.context.is_null() {
        report(status, u32::MAX);
        return METADATA_UNSIGNED;
    }
    match certificate_name(api, query.context) {
        Ok(value) => {
            *name = Some(value);
            METADATA_SIGNED
        }
        Err(value) => value,
    }
}

unsafe fn message_verdict(
    api: &MetadataApi,
    query: &mut SignerQuery,
    status: *mut u32,
    name: &mut Option<String>,
) -> i32 {
    if !query.context.is_null() {
        let _ = (api.free_certificate)(query.context);
        query.context = null();
    }
    match message_signer_name(api, query.message, query.store, query.encoding, status) {
        Ok(value) => {
            *name = Some(value);
            METADATA_SIGNED
        }
        Err(value) => value,
    }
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
