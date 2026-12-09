//! Tray icons, audio endpoints, indirect strings and version info.

use crate::audio_endpoints;
use crate::dir_walk;
use crate::read_bounded_utf16;
use crate::reg_values;
use crate::shell_text;
use crate::storage_volumes::is_rooted_path;
use crate::tray_icons;
use crate::ver_info;

/// Answers whether every registered current-user tray icon has `IsPromoted = 1`.
///
/// Returns `1` for all promoted, `0` for a missing root, an unopenable icon key
/// or an unpromoted icon, and `-1` when cancellation, an unexpected registry
/// value or an incomplete enumeration leaves the caller without a safe verdict.
///
/// # Safety
/// `cancel` must be null or point to a readable `i32` for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_tray_icons_all_promoted(cancel: *const i32) -> i32 {
    match tray_icons::all_promoted(cancel) {
        Some(true) => 1,
        Some(false) => 0,
        None => -1,
    }
}

/// Přečte existující audio endpointy FxProperties jako TSV s označením rootu;
/// `-1` znamená, že není spolehlivý verdikt.
///
/// # Safety
/// `cancel` musí být null nebo ukazovat na čitelné `i32`; `buffer` musí být null
/// pro dotaz na velikost nebo ukazovat na `capacity` zapisovatelných bajtů po celou dobu volání.
#[no_mangle]
pub unsafe extern "C" fn spanky_audio_endpoint_ids_utf8(
    cancel: *const i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(rows) = audio_endpoints::endpoint_ids(cancel) else {
        return -1;
    };
    let bytes = rows.as_bytes();
    let required = bytes.len().saturating_add(1);
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Expands one shell indirect string (`@{…?ms-resource://…}`, `@%SystemRoot%…`)
/// into the text the shell would display, as NUL-terminated UTF-8.
///
/// The deployment service caches a package display name in the registry: store
/// apps get the literal text there, system apps get the indirect grammar which
/// only the shell can resolve. This answers the second form without marshalling
/// a package object and walking its resource map.
///
/// `-1` means no verdict and the caller keeps its own reading: the string is not
/// in the indirect grammar, the shell refused it, the resolved text would have
/// been truncated, or the arguments cannot name a string. A null or too-small
/// buffer answers with the exact negative capacity, as the sibling exports do.
///
/// # Safety
/// `source` must point to readable NUL-terminated UTF-16 and `buffer` must be
/// null for a size query or point to `capacity` writable bytes for the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_resolve_indirect_string_utf8(
    source: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(text) = read_bounded_utf16(source, 32_767) else {
        return -1;
    };
    let Some(resolved) = shell_text::resolve(&text) else {
        return -1;
    };
    let bytes = resolved.as_bytes();
    let required = bytes.len().saturating_add(1);
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Reads `CompanyName`, `ProductVersion` and `FileVersion` of one executable as
/// a single tab-separated UTF-8 row.
///
/// `-1` means the file could not be reached, so the caller keeps its own
/// missing-file behaviour. A file that exists without a usable version resource
/// returns three `-` cells, which every caller already maps to "unknown".
///
/// # Safety
/// `path` must be a valid NUL-terminated UTF-16 string. When `buffer` is
/// non-null and `capacity` is nonzero, it must point to at least `capacity`
/// writable bytes for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_version_info_utf8(
    path: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    if path.is_null() {
        return -1;
    }
    // Tabs are legal in file names, so they survive here and are escaped in the
    // output; every other control character cannot reach an API path anyway.
    let mut units: Vec<u16> = Vec::with_capacity(128);
    let mut index = 0usize;
    loop {
        let unit = *path.add(index);
        if unit == 0 {
            break;
        }
        if index >= 32_767 || (unit < 0x20 && unit != 0x09) || unit == 0x7f {
            return -1;
        }
        units.push(unit);
        index += 1;
    }
    let mut text = String::from_utf16_lossy(&units);
    if text.is_empty() {
        return -1;
    }
    text = text.replace('/', &dir_walk::SEPARATOR.to_string());
    while text.ends_with(dir_walk::SEPARATOR) && text.len() > 3 {
        text.pop();
    }
    if !is_rooted_path(&text) {
        return -1;
    }
    // The extended prefix only helps paths that are already normalised: it
    // disables parsing, so a relative segment would be looked up literally and
    // answer a different file than the managed reader would.
    if text.len() > 259
        && !text.starts_with(dir_walk::EXTENDED_PREFIX)
        && !text.split(dir_walk::SEPARATOR).any(|part| part == "..")
    {
        text = format!("{}{}", dir_walk::EXTENDED_PREFIX, text);
    }

    let (company, product, file) = match ver_info::read(&text) {
        ver_info::VersionInfo::Unreachable => return -1,
        ver_info::VersionInfo::Silent => (None, None, None),
        ver_info::VersionInfo::Present {
            company,
            product_version,
            file_version,
        } => (company, product_version, file_version),
    };

    use std::fmt::Write;
    let mut row = String::with_capacity(128);
    let _ = writeln!(
        row,
        "{}\t{}\t{}",
        reg_values::cell(company),
        reg_values::cell(product),
        reg_values::cell(file)
    );
    let bytes = row.as_bytes();
    let required = bytes.len().saturating_add(1);
    if buffer.is_null() || capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}
