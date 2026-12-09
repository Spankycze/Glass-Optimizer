//! `CreateFromSignedFile`-style signer reading for files without a trust decision.

use std::ffi::c_void;
use std::ptr::{null, null_mut};
use windows::Win32::Foundation::GetLastError;

use super::api::{metadata_api, report, MetadataApi};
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
