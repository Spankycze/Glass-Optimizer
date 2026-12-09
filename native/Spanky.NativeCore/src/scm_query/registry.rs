use std::fmt::Write as _;

use windows::core::PCWSTR;
use windows::Win32::Foundation::ERROR_SUCCESS;
use windows::Win32::System::Registry::{
    RegCloseKey, RegOpenKeyExW, RegQueryValueExW, HKEY, HKEY_LOCAL_MACHINE, KEY_READ, REG_DWORD,
    REG_EXPAND_SZ, REG_SZ, REG_VALUE_TYPE,
};

use crate::clean_field;

#[no_mangle]
unsafe extern "C" fn spanky_try_read_driver_registry_dword(
    key: HKEY,
    value_name: windows::core::PCWSTR,
    value: *mut i32,
) -> i32 {
    if key.is_invalid() || value_name.0.is_null() || value.is_null() {
        return 0;
    }
    let mut kind = REG_VALUE_TYPE::default();
    let mut data = 0i32;
    let mut size = std::mem::size_of::<i32>() as u32;
    let result = RegQueryValueExW(
        key,
        value_name,
        None,
        Some(&mut kind),
        Some((&mut data as *mut i32).cast()),
        Some(&mut size),
    );
    if result != ERROR_SUCCESS || kind != REG_DWORD || size != std::mem::size_of::<i32>() as u32 {
        return 0;
    }
    *value = data;
    1
}

#[no_mangle]
unsafe extern "C" fn spanky_try_read_service_registry_string(
    key: HKEY,
    value_name: windows::core::PCWSTR,
    output: *mut u16,
    capacity: u32,
) -> i32 {
    use windows::Win32::System::Registry::{RegQueryValueExW, REG_EXPAND_SZ, REG_SZ};
    if key.is_invalid() || value_name.0.is_null() || output.is_null() || capacity == 0 {
        return 0;
    }
    let mut kind = REG_VALUE_TYPE::default();
    let mut byte_len = 0u32;
    if RegQueryValueExW(
        key,
        value_name,
        None,
        Some(&mut kind),
        None,
        Some(&mut byte_len),
    ) != ERROR_SUCCESS
        || (kind != REG_SZ && kind != REG_EXPAND_SZ)
        || byte_len < 2
        || !byte_len.is_multiple_of(2)
        || byte_len > 64 * 1024
    {
        return 0;
    }
    let mut wide = vec![0u16; (byte_len as usize) / 2];
    if RegQueryValueExW(
        key,
        value_name,
        None,
        Some(&mut kind),
        Some(wide.as_mut_ptr().cast::<u8>()),
        Some(&mut byte_len),
    ) != ERROR_SUCCESS
        || (kind != REG_SZ && kind != REG_EXPAND_SZ)
    {
        return 0;
    }
    let units = ((byte_len as usize) / 2).min(wide.len());
    let wide = &wide[..units];
    let Some(end) = wide.iter().position(|value| *value == 0) else {
        return 0;
    };
    if end + 1 > capacity as usize {
        return 0;
    }
    std::ptr::copy_nonoverlapping(wide.as_ptr(), output, end + 1);
    1
}

/// Field bits accepted by `spanky_read_service_registry_utf8`.
pub(crate) const SERVICE_FIELD_IMAGE_PATH: u32 = 0x1;

pub(crate) const SERVICE_FIELD_TYPE: u32 = 0x2;

pub(crate) const SERVICE_FIELD_START: u32 = 0x4;

pub(crate) const SERVICE_FIELD_ENUM_COUNT: u32 = 0x8;

pub(crate) const SERVICE_FIELD_SERVICE_DLL: u32 = 0x10;

pub(crate) const SERVICE_FIELDS_ALLOWED: u32 = SERVICE_FIELD_IMAGE_PATH
    | SERVICE_FIELD_TYPE
    | SERVICE_FIELD_START
    | SERVICE_FIELD_ENUM_COUNT
    | SERVICE_FIELD_SERVICE_DLL;

/// Reads one string value, keeping "absent" and "present but empty" apart. The
/// driver-inventory helper collapses both to an empty string, which is fine for
/// a display column and wrong for a safety policy that treats a missing
/// `ImagePath` differently from a blank one.
pub(crate) unsafe fn reg_value_string(
    key: HKEY,
    name: PCWSTR,
    scratch: &mut Vec<u8>,
) -> Option<String> {
    if scratch.is_empty() {
        scratch.resize(1024, 0);
    }
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = scratch.len() as u32;
    let mut read = RegQueryValueExW(
        key,
        name,
        None,
        Some(&mut kind),
        Some(scratch.as_mut_ptr()),
        Some(&mut bytes),
    );
    if read != ERROR_SUCCESS {
        let mut needed = 0u32;
        if RegQueryValueExW(key, name, None, Some(&mut kind), None, Some(&mut needed))
            != ERROR_SUCCESS
            || needed > 64 * 1024
            || !needed.is_multiple_of(2)
        {
            return None;
        }
        scratch.resize(needed.max(2) as usize, 0);
        bytes = needed;
        read = RegQueryValueExW(
            key,
            name,
            None,
            Some(&mut kind),
            Some(scratch.as_mut_ptr()),
            Some(&mut bytes),
        );
        if read != ERROR_SUCCESS {
            return None;
        }
    }
    if kind != REG_SZ && kind != REG_EXPAND_SZ {
        return None;
    }
    let taken = (bytes as usize).min(scratch.len());
    if !taken.is_multiple_of(2) {
        return None;
    }
    // A zero-length REG_SZ is a present-but-empty value, not a missing one.
    if taken == 0 {
        return Some(String::new());
    }
    let units: Vec<u16> = scratch[..taken]
        .as_chunks::<2>()
        .0
        .iter()
        .map(|&pair| u16::from_le_bytes(pair))
        .take_while(|&unit| unit != 0)
        .collect();
    Some(clean_field(String::from_utf16_lossy(&units)))
}

pub(crate) unsafe fn reg_value_dword(key: HKEY, name: PCWSTR) -> Option<u32> {
    let mut kind = REG_VALUE_TYPE::default();
    let mut value = 0u32;
    let mut size = std::mem::size_of::<u32>() as u32;
    if RegQueryValueExW(
        key,
        name,
        None,
        Some(&mut kind),
        Some((&mut value as *mut u32).cast()),
        Some(&mut size),
    ) != ERROR_SUCCESS
        || kind != REG_DWORD
        || size != std::mem::size_of::<u32>() as u32
    {
        return None;
    }
    Some(value)
}

/// Encodes a string cell so absent, empty and a literal leading sigil stay
/// distinguishable on the wire: `-` absent, `~` present but empty, `^` escapes a
/// value that itself begins with a sigil.
pub(crate) fn service_string_cell(value: Option<String>) -> String {
    match value {
        None => "-".to_string(),
        Some(text) if text.is_empty() => "~".to_string(),
        Some(text) if text.starts_with(['-', '~', '^']) => format!("^{text}"),
        Some(text) => text,
    }
}

pub(crate) fn service_dword_cell(value: Option<u32>) -> String {
    match value {
        None => "-".to_string(),
        Some(number) => number.to_string(),
    }
}

/// Reads the requested configuration values of one service key as a single
/// six-column UTF-8 row: the echoed name, `ImagePath`, `Type`, `Start`,
/// `Enum\Count` and `Parameters\ServiceDll`. Only the fields named by `fields`
/// are queried, so a caller that wants `Start` pays one key open and one value
/// read instead of a managed `RegistryKey` chain. `-1` means no verdict and the
/// caller must fall back to managed reading.
///
/// # Safety
/// `service` must be null or a UTF-16 string of at most 255 units. `buffer` must
/// be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_service_registry_utf8(
    service: *const u16,
    fields: u32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    if service.is_null() || fields == 0 || fields & !SERVICE_FIELDS_ALLOWED != 0 {
        return -1;
    }
    let Some(name) = service_key_name(service) else {
        return -1;
    };
    let Some(key) = open_service_key(&name) else {
        return -1;
    };
    let values = read_service_values(key, fields);
    let _ = RegCloseKey(key);
    let row = service_row(&name, values);
    write_row_text(&row, buffer, capacity)
}

/// The service key name, refused when it could not be concatenated into a
/// registry path safely.
///
/// The separator and the wildcard characters are refused before the open. A
/// space is a legal part of many real service key names, so only control
/// characters are rejected.
///
/// # Safety
/// `service` must point to a readable, NUL-terminated UTF-16 string.
unsafe fn service_key_name(service: *const u16) -> Option<String> {
    let mut units: Vec<u16> = Vec::with_capacity(64);
    let mut index = 0usize;
    loop {
        let unit = *service.add(index);
        if unit == 0 {
            break;
        }
        if index >= 255
            || unit < 0x20
            || unit == 0x7f
            || matches!(
                unit,
                0x5C | 0x2F | 0x3A | 0x2A | 0x3F | 0x22 | 0x3C | 0x3E | 0x7C
            )
        {
            return None;
        }
        units.push(unit);
        index += 1;
    }
    if units.is_empty()
        || units.iter().all(|unit| *unit == 0x2E)
        || units.last().copied() == Some(0x20)
    {
        return None;
    }
    Some(String::from_utf16_lossy(&units))
}

/// Opens `HKLM\SYSTEM\CurrentControlSet\Services\<name>` for reading.
fn open_service_key(name: &str) -> Option<HKEY> {
    let mut path = "SYSTEM\\CurrentControlSet\\Services\\".to_string();
    path.push_str(name);
    let wide_path: Vec<u16> = path.encode_utf16().chain(std::iter::once(0)).collect();

    let mut key = HKEY::default();
    let opened = unsafe {
        RegOpenKeyExW(
            HKEY_LOCAL_MACHINE,
            PCWSTR(wide_path.as_ptr()),
            Some(0),
            KEY_READ,
            &mut key,
        )
    };
    if opened.is_err() {
        return None;
    }
    Some(key)
}

/// The values one row carries; a field the caller did not ask for stays `None`
/// and prints as `-`.
#[derive(Default)]
struct ServiceValues {
    image: Option<String>,
    kind: Option<u32>,
    start: Option<u32>,
    enum_count: Option<u32>,
    dll: Option<String>,
}

/// Reads exactly the requested values; `scratch` is reused for the string ones.
///
/// # Safety
/// `key` must be an open, readable service key.
unsafe fn read_service_values(key: HKEY, fields: u32) -> ServiceValues {
    let mut values = ServiceValues::default();
    let mut scratch = Vec::new();
    if fields & SERVICE_FIELD_IMAGE_PATH != 0 {
        values.image = reg_value_string(
            key,
            PCWSTR(windows::core::w!("ImagePath").as_ptr()),
            &mut scratch,
        );
    }
    if fields & SERVICE_FIELD_TYPE != 0 {
        values.kind = reg_value_dword(key, PCWSTR(windows::core::w!("Type").as_ptr()));
    }
    if fields & SERVICE_FIELD_START != 0 {
        values.start = reg_value_dword(key, PCWSTR(windows::core::w!("Start").as_ptr()));
    }
    if fields & SERVICE_FIELD_ENUM_COUNT != 0 {
        values.enum_count =
            read_child_dword(key, "Enum", PCWSTR(windows::core::w!("Count").as_ptr()));
    }
    if fields & SERVICE_FIELD_SERVICE_DLL != 0 {
        values.dll = read_child_string(
            key,
            "Parameters",
            PCWSTR(windows::core::w!("ServiceDll").as_ptr()),
            &mut scratch,
        );
    }
    values
}

/// Reads a DWORD out of a child key; a child that does not open is simply absent.
///
/// # Safety
/// `key` must be an open, readable service key.
unsafe fn read_child_dword(key: HKEY, child: &str, value: PCWSTR) -> Option<u32> {
    let sub = open_child_key(key, child)?;
    let number = reg_value_dword(sub, value);
    let _ = RegCloseKey(sub);
    number
}

/// Reads a string out of a child key; a child that does not open is simply absent.
///
/// # Safety
/// `key` must be an open, readable service key.
unsafe fn read_child_string(
    key: HKEY,
    child: &str,
    value: PCWSTR,
    scratch: &mut Vec<u8>,
) -> Option<String> {
    let sub = open_child_key(key, child)?;
    let text = reg_value_string(sub, value, scratch);
    let _ = RegCloseKey(sub);
    text
}

/// Opens one child key of a service key for reading.
///
/// # Safety
/// `key` must be an open, readable service key.
unsafe fn open_child_key(key: HKEY, child: &str) -> Option<HKEY> {
    let wide_child: Vec<u16> = child.encode_utf16().chain(std::iter::once(0)).collect();
    let mut sub = HKEY::default();
    let opened = RegOpenKeyExW(
        key,
        PCWSTR(wide_child.as_ptr()),
        Some(0),
        KEY_READ,
        &mut sub,
    );
    if opened.is_err() {
        return None;
    }
    Some(sub)
}

/// The six-column row, with the requested values and `-` for the ones that were
/// not read or not present.
fn service_row(name: &str, values: ServiceValues) -> String {
    let mut output = String::with_capacity(256);
    let _ = writeln!(
        output,
        "{name}\t{}\t{}\t{}\t{}\t{}",
        service_string_cell(values.image),
        service_dword_cell(values.kind),
        service_dword_cell(values.start),
        service_dword_cell(values.enum_count),
        service_string_cell(values.dll)
    );
    output
}

/// Answers the row write: a null or too-small buffer reports the exact required
/// capacity negated, and a written row reports its byte count.
///
/// # Safety
/// `buffer` must be null or point to `capacity` writable bytes.
unsafe fn write_row_text(text: &str, buffer: *mut u8, capacity: usize) -> isize {
    let bytes = text.as_bytes();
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

#[cfg(test)]
mod tests;
