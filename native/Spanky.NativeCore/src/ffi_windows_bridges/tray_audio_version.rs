//! Tray icons, audio endpoints, indirect strings and version info.

#[cfg(test)]
mod tests;

use crate::audio_endpoints;
use crate::dir_walk;
use crate::read_bounded_utf16;
use crate::reg_values;
use crate::shell_text;
use crate::storage_volumes::is_rooted_path;
use crate::tray_icons;
use crate::ver_info;
use crate::write_text;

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

/// Reads the file path argument, keeping tabs because they are legal in names
/// and are escaped in the row instead; every other control character cannot
/// reach an API path anyway.
///
/// # Safety
/// `path` must be null or point to a readable NUL-terminated string.
unsafe fn read_version_path_argument(path: *const u16) -> Option<String> {
    if path.is_null() {
        return None;
    }
    let mut units: Vec<u16> = Vec::with_capacity(128);
    loop {
        let unit = *path.add(units.len());
        if unit == 0 {
            break;
        }
        if units.len() >= 32_767 || (unit < 0x20 && unit != 0x09) || unit == 0x7f {
            return None;
        }
        units.push(unit);
    }
    let text = String::from_utf16_lossy(&units);
    (!text.is_empty()).then_some(text)
}

/// Normalises separators and drops trailing ones, leaving a drive root whole.
fn normalise_version_path(text: &str) -> String {
    let mut text = text.replace('/', &dir_walk::SEPARATOR.to_string());
    while text.ends_with(dir_walk::SEPARATOR) && text.len() > 3 {
        text.pop();
    }
    text
}

/// Adds the extended prefix where it helps.
///
/// The prefix only helps paths that are already normalised: it disables
/// parsing, so a relative segment would be looked up literally and answer a
/// different file than the managed reader would.
fn with_extended_prefix(text: String) -> String {
    let long = text.len() > 259;
    let relative = text.split(dir_walk::SEPARATOR).any(|part| part == "..");
    if long && !text.starts_with(dir_walk::EXTENDED_PREFIX) && !relative {
        return format!("{}{}", dir_walk::EXTENDED_PREFIX, text);
    }
    text
}

/// Composes the tab-separated version row, or `None` when the file could not
/// be reached and the caller keeps its own missing-file behaviour.
fn version_info_cells(path: &str) -> Option<String> {
    use std::fmt::Write;

    let (company, product, file) = match ver_info::read(path) {
        ver_info::VersionInfo::Unreachable => return None,
        ver_info::VersionInfo::Silent => (None, None, None),
        ver_info::VersionInfo::Present {
            company,
            product_version,
            file_version,
        } => (company, product_version, file_version),
    };
    let mut row = String::with_capacity(128);
    let _ = writeln!(
        row,
        "{}\t{}\t{}",
        reg_values::cell(company),
        reg_values::cell(product),
        reg_values::cell(file)
    );
    Some(row)
}

/// Turns the path argument into the version row, or `None` for no verdict.
///
/// # Safety
/// `path` follows the contract of `read_version_path_argument`.
unsafe fn version_row(path: *const u16) -> Option<String> {
    let text = read_version_path_argument(path)?;
    let text = normalise_version_path(&text);
    if !is_rooted_path(&text) {
        return None;
    }
    version_info_cells(&with_extended_prefix(text))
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
    let Some(row) = version_row(path) else {
        return -1;
    };
    write_text(&row, buffer, capacity)
}
