//! Installed-app classification and the registry readers.

use crate::appx_inventory;
use crate::bounded_utf16_or_empty;
use crate::emit_cim_rows;
use crate::grouping;
use crate::read_bounded_utf16;
use crate::reg_values;

#[no_mangle]
/// Groups an installed package by its package name, answering the ordinal of
/// the managed `DebloatCategory`: 0 Microsoft extras, 1 media, 2 gaming,
/// 3 communication, 4 tools, 5 third party.
///
/// `-1` means no verdict - a null, empty or over-long name - and the caller
/// keeps its own reading, which answers the same way for those names. `System`
/// is never answered here: that label is the protection verdict, and protection
/// is not a property of a name.
///
/// # Safety
/// `name` must be null or point to readable NUL-terminated UTF-16.
pub unsafe extern "C" fn spanky_classify_installed_app(name: *const u16) -> i32 {
    match read_bounded_utf16(name, 32_767) {
        Some(text) => grouping::package_category(&text),
        None => -1,
    }
}

/// Reads every value of one registry key as `name\tkind\tdata` rows.
///
/// `hive` selects `0` = HKLM, `1` = HKCU, `2` = HKU, `3` = HKCR; `view` selects
/// `0` = process default, `1` = 64-bit, `2` = 32-bit, which is how the managed
/// `RegistryHive`/`RegistryView` pairs are passed. `REG_EXPAND_SZ` data is
/// returned unexpanded, matching `RegistryValueOptions.DoNotExpandEnvironmentNames`
/// that every caller here uses.
///
/// `-1` means no verdict: a bad or empty path, an unopenable key, an enumeration
/// that stopped early or a limit that was hit. An existing key with no values
/// returns an empty row set, which is a real answer and not a fallback.
///
/// # Safety
/// `subkey` must be a valid NUL-terminated UTF-16 string. When `buffer` is
/// non-null and `capacity` is nonzero, it must point to at least `capacity`
/// writable bytes for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_registry_key_values_utf8(
    hive: i32,
    view: u32,
    subkey: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use windows::Win32::System::Registry::{
        HKEY_CLASSES_ROOT, HKEY_CURRENT_USER, HKEY_LOCAL_MACHINE, HKEY_USERS,
    };

    if subkey.is_null() {
        return -1;
    }
    // A registry path has no wildcard semantics, so only characters that would
    // break the row grammar or the API itself are refused. Control characters
    // are illegal in key names; a value name is escaped separately.
    let mut units: Vec<u16> = Vec::with_capacity(128);
    let mut index = 0usize;
    loop {
        let unit = *subkey.add(index);
        if unit == 0 {
            break;
        }
        if index >= 32_767 || unit < 0x20 || unit == 0x7f {
            return -1;
        }
        units.push(unit);
        index += 1;
    }
    if units.is_empty() || units.iter().all(|unit| *unit == 0x2E) {
        return -1;
    }
    let base = match hive {
        0 => HKEY_LOCAL_MACHINE,
        1 => HKEY_CURRENT_USER,
        2 => HKEY_USERS,
        3 => HKEY_CLASSES_ROOT,
        _ => return -1,
    };
    let Some(rows) = reg_values::read_key_rows(base, view, &String::from_utf16_lossy(&units))
    else {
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

/// Reads the current user's AppX inventory as eight escaped TSV columns.
///
/// `-1` means no verdict, including cancellation or an incomplete enumeration;
/// the caller must keep its managed reader rather than publish a partial list.
///
/// # Safety
/// `cancel` must be null or point to a readable `i32`, and `buffer` must be null
/// for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_installed_app_rows_utf8(
    include_details: i32,
    cancel: *const i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(rows) = appx_inventory::read_rows(include_details != 0, cancel) else {
        return -1;
    };
    emit_cim_rows(rows, buffer, capacity)
}

/// Finds one exact package identity for the current user or all users.
///
/// A lone dash is a confirmed absence. `-1` is no verdict and keeps the caller's
/// managed lookup in charge, which is required before a privileged mutation.
///
/// # Safety
/// `full_name` must point to readable NUL-terminated UTF-16, and `buffer` must
/// be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_find_installed_package_utf8(
    full_name: *const u16,
    all_users: i32,
    include_details: i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(full_name) = read_bounded_utf16(full_name, 32_767) else {
        return -1;
    };
    let Some(row) = appx_inventory::find_package(&full_name, all_users != 0, include_details != 0)
    else {
        return -1;
    };
    emit_cim_rows(row, buffer, capacity)
}

/// Resolves a package logo path, including absolute package paths and scale variants.
///
/// # Safety
/// `root` must point to a readable non-empty NUL-terminated UTF-16 string.
/// `relative` may point to an empty NUL-terminated UTF-16 string, and `buffer`
/// must be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_resolve_installed_app_logo_utf8(
    root: *const u16,
    relative: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let (Some(root), Some(relative)) = (
        read_bounded_utf16(root, 32_767),
        bounded_utf16_or_empty(relative, 32_767),
    ) else {
        return -1;
    };
    emit_cim_rows(appx_inventory::logo_row(&root, &relative), buffer, capacity)
}

#[no_mangle]
/// Reads one registry value through a single key open and one query.
///
/// The row is a `kind` and a data cell separated by a tab, encoded exactly the
/// way `spanky_read_registry_key_values_utf8` encodes the third column of its
/// rows, so one decoder serves both exports. A row that is a single dash means
/// the key opened and the value is genuinely absent, which a caller may act on.
/// `-1` means no verdict at all: a refused or missing key, a type whose stored
/// length contradicts it, or an argument that cannot name a registry path, and
/// the caller keeps its own reader. A null or too-small buffer answers with the
/// exact negative capacity, as the sibling exports do.
///
/// `hive` is 0 HKLM, 1 HKCU, 2 HKU, 3 HKCR. `view` is 0 default, 1 64-bit,
/// 2 32-bit. An empty `name` selects the default value of the key.
///
/// # Safety
/// `subkey` and `name` must point to readable NUL-terminated UTF-16 strings, and
/// `buffer` must be null for a size query or point to `capacity` writable bytes
/// for the duration of the call.
pub unsafe extern "C" fn spanky_read_registry_value_utf8(
    hive: i32,
    view: u32,
    subkey: *const u16,
    name: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use windows::Win32::System::Registry::{
        HKEY_CLASSES_ROOT, HKEY_CURRENT_USER, HKEY_LOCAL_MACHINE, HKEY_USERS,
    };

    let base = match hive {
        0 => HKEY_LOCAL_MACHINE,
        1 => HKEY_CURRENT_USER,
        2 => HKEY_USERS,
        3 => HKEY_CLASSES_ROOT,
        _ => return -1,
    };
    // Registry paths and value names carry no wildcard semantics, so only the
    // characters the API itself refuses, or that would break the row grammar,
    // are rejected up front rather than reported as an absent value.
    let read_wide = |value: *const u16, limit: usize, is_name: bool| -> Option<String> {
        if value.is_null() {
            return None;
        }
        let mut units: Vec<u16> = Vec::with_capacity(64);
        let mut index = 0usize;
        loop {
            let unit = *value.add(index);
            if unit == 0 {
                break;
            }
            if index >= limit || unit < 0x20 || unit == 0x7f {
                return None;
            }
            units.push(unit);
            index += 1;
        }
        if units.is_empty() {
            return is_name.then(String::new);
        }
        if !is_name && units.iter().all(|unit| *unit == 0x2e) {
            return None;
        }
        Some(String::from_utf16_lossy(&units))
    };
    let path = match read_wide(subkey, 32_767, false) {
        Some(text) => text,
        None => return -1,
    };
    let value_name = match read_wide(name, 16_383, true) {
        Some(text) => text,
        None => return -1,
    };
    let row = match reg_values::read_value_row(base, view, &path, &value_name) {
        Some(text) => text,
        None => return -1,
    };
    let bytes = row.as_bytes();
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

/// Reads selected registry values through one key open.
///
/// `names` is a newline-delimited list of non-empty value names. The payload
/// starts with `present\t<count>` or `absent\t<count>`; a present key then carries
/// one `kind\tdata` row per name in request order, and `-` proves a missing value.
/// A missing key is a confirmed absence; `-1` is no verdict and keeps the caller's
/// managed reader in charge. A null or too-small buffer returns the exact negative
/// capacity, including the terminating NUL.
///
/// # Safety
/// `subkey` and `names` must point to readable NUL-terminated UTF-16 strings, and
/// `buffer` must be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_registry_values_utf8(
    hive: i32,
    view: u32,
    subkey: *const u16,
    names: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use windows::Win32::System::Registry::{
        HKEY_CLASSES_ROOT, HKEY_CURRENT_USER, HKEY_LOCAL_MACHINE, HKEY_USERS,
    };

    let base = match hive {
        0 => HKEY_LOCAL_MACHINE,
        1 => HKEY_CURRENT_USER,
        2 => HKEY_USERS,
        3 => HKEY_CLASSES_ROOT,
        _ => return -1,
    };
    let Some(path) = read_bounded_utf16(subkey, 32_767) else {
        return -1;
    };
    if path.is_empty()
        || path.chars().any(|ch| ch < ' ' || ch == '\u{7f}')
        || path.chars().all(|ch| ch == '.')
    {
        return -1;
    }
    let Some(list) = read_bounded_utf16(names, 32_767) else {
        return -1;
    };
    let names: Vec<String> = list.split('\n').map(str::to_owned).collect();
    if names.len() > 64
        || names.iter().any(|name| {
            name.is_empty()
                || name.len() > 16_383
                || name.chars().any(|ch| ch < ' ' || ch == '\u{7f}')
        })
    {
        return -1;
    }
    let Some(rows) = reg_values::read_value_rows(base, view, &path, &names) else {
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
