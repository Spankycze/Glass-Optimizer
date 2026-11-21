//! Version resource of one executable, read in one pass.
//!
//! `FileVersionInfo.GetVersionInfo` allocates a managed wrapper, walks the whole
//! `VS_VERSION_INFO` block and marshals every string in it, even when the caller
//! only wants the publisher. This module asks `version.dll` for exactly the
//! three strings the product uses, preferring the language-neutral translation
//! the same way the managed reader does.

use std::ffi::c_void;

use windows::core::PCWSTR;
use windows::Win32::Foundation::{
    GetLastError, ERROR_FILE_NOT_FOUND, ERROR_MOD_NOT_FOUND, ERROR_PATH_NOT_FOUND,
};
use windows::Win32::Storage::FileSystem::{
    GetFileVersionInfoExW, GetFileVersionInfoSizeExW, VerQueryValueW, GET_FILE_VERSION_INFO_FLAGS,
};

/// Refuse absurd blocks rather than allocating on the caller's behalf.
const MAX_BLOCK_BYTES: usize = 8 * 1024 * 1024;

/// Outcome of one version-resource read.
pub enum VersionInfo {
    /// The file could not be opened. The caller must fall back so it keeps its
    /// own missing-file behaviour.
    Unreachable,
    /// The file exists but carries no usable version resource.
    Silent,
    /// The resource was parsed; a `None` cell means that string is absent.
    Present {
        company: Option<String>,
        product_version: Option<String>,
        file_version: Option<String>,
    },
}

/// Encodes a path or sub-block with its terminating NUL.
fn encode(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(std::iter::once(0)).collect()
}

/// Reads one string sub-block. `VerQueryValueW` reports string lengths in
/// characters including the terminating NUL.
unsafe fn query_string(block: &[u8], sub: &str) -> Option<String> {
    let wide = encode(sub);
    let mut pointer: *mut c_void = std::ptr::null_mut();
    let mut length: u32 = 0;
    if !VerQueryValueW(
        block.as_ptr() as *const c_void,
        PCWSTR(wide.as_ptr()),
        &mut pointer,
        &mut length,
    )
    .as_bool()
        || pointer.is_null()
        || length == 0
    {
        return None;
    }
    let units = std::slice::from_raw_parts(pointer as *const u16, length as usize);
    let end = units
        .iter()
        .position(|unit| *unit == 0)
        .unwrap_or(units.len());
    let text = String::from_utf16_lossy(&units[..end]);
    let trimmed = text.trim_end();
    (!trimmed.is_empty()).then(|| trimmed.to_string())
}

/// Lists the `(language, codepage)` pairs the resource declares.
unsafe fn query_translations(block: &[u8]) -> Vec<(u16, u16)> {
    let wide = encode("\\VarFileInfo\\Translation");
    let mut pointer: *mut c_void = std::ptr::null_mut();
    let mut length: u32 = 0;
    if !VerQueryValueW(
        block.as_ptr() as *const c_void,
        PCWSTR(wide.as_ptr()),
        &mut pointer,
        &mut length,
    )
    .as_bool()
        || pointer.is_null()
    {
        return Vec::new();
    }
    let bytes = std::slice::from_raw_parts(pointer as *const u8, length as usize);
    bytes
        .as_chunks::<4>()
        .0
        .iter()
        .map(|pair| {
            (
                u16::from_le_bytes([pair[0], pair[1]]),
                u16::from_le_bytes([pair[2], pair[3]]),
            )
        })
        .collect()
}

/// Orders translations the way the managed reader does: language-neutral first,
/// then US English, then whatever the file lists.
fn preferred(mut translations: Vec<(u16, u16)>) -> Vec<(u16, u16)> {
    translations.sort_by_key(|(language, _)| match *language {
        0x0000 => 0,
        0x0409 => 1,
        _ => 2,
    });
    translations
}

/// Reads `CompanyName`, `ProductVersion` and `FileVersion` for `path`.
pub fn read(path: &str) -> VersionInfo {
    let wide = encode(path);
    let mut handle: u32 = 0;
    let size = unsafe {
        GetFileVersionInfoSizeExW(
            GET_FILE_VERSION_INFO_FLAGS(0),
            PCWSTR(wide.as_ptr()),
            &mut handle,
        )
    };
    if size == 0 {
        let last = unsafe { GetLastError() };
        if last == ERROR_FILE_NOT_FOUND
            || last == ERROR_PATH_NOT_FOUND
            || last == ERROR_MOD_NOT_FOUND
        {
            return VersionInfo::Unreachable;
        }
        return VersionInfo::Silent;
    }
    if size as usize > MAX_BLOCK_BYTES {
        return VersionInfo::Unreachable;
    }

    let mut block = vec![0u8; size as usize];
    if unsafe {
        GetFileVersionInfoExW(
            GET_FILE_VERSION_INFO_FLAGS(0),
            PCWSTR(wide.as_ptr()),
            Some(handle),
            size,
            block.as_mut_ptr() as *mut c_void,
        )
    }
    .is_err()
    {
        return VersionInfo::Silent;
    }

    let translations = preferred(unsafe { query_translations(&block) });
    if translations.is_empty() {
        return VersionInfo::Present {
            company: None,
            product_version: None,
            file_version: None,
        };
    }

    let mut company = None;
    let mut product_version = None;
    let mut file_version = None;
    for (language, codepage) in translations {
        let mut prefix = format!("\\StringFileInfo\\{language:04x}{codepage:04x}\\");
        if company.is_none() {
            prefix.push_str("CompanyName");
            company = unsafe { query_string(&block, &prefix) };
            prefix.truncate(prefix.len() - "CompanyName".len());
        }
        if product_version.is_none() {
            prefix.push_str("ProductVersion");
            product_version = unsafe { query_string(&block, &prefix) };
            prefix.truncate(prefix.len() - "ProductVersion".len());
        }
        if file_version.is_none() {
            prefix.push_str("FileVersion");
            file_version = unsafe { query_string(&block, &prefix) };
        }
        if company.is_some() && product_version.is_some() && file_version.is_some() {
            break;
        }
    }

    VersionInfo::Present {
        company,
        product_version,
        file_version,
    }
}
