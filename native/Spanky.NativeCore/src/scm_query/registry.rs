use windows::core::PCWSTR;
use windows::Win32::Foundation::ERROR_SUCCESS;
use windows::Win32::System::Registry::{
    RegCloseKey, RegQueryValueExW, HKEY, KEY_READ, REG_DWORD, REG_EXPAND_SZ, REG_SZ, REG_VALUE_TYPE,
};

use crate::clean_field;

// The managed RegistryKey owns this handle; borrowing it preserves its view and access rights.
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
const SERVICE_FIELD_IMAGE_PATH: u32 = 0x1;
const SERVICE_FIELD_TYPE: u32 = 0x2;
const SERVICE_FIELD_START: u32 = 0x4;
const SERVICE_FIELD_ENUM_COUNT: u32 = 0x8;
const SERVICE_FIELD_SERVICE_DLL: u32 = 0x10;
const SERVICE_FIELDS_ALLOWED: u32 = SERVICE_FIELD_IMAGE_PATH
    | SERVICE_FIELD_TYPE
    | SERVICE_FIELD_START
    | SERVICE_FIELD_ENUM_COUNT
    | SERVICE_FIELD_SERVICE_DLL;

/// Reads one string value, keeping "absent" and "present but empty" apart. The
/// driver-inventory helper collapses both to an empty string, which is fine for
/// a display column and wrong for a safety policy that treats a missing
/// `ImagePath` differently from a blank one.
unsafe fn reg_value_string(key: HKEY, name: PCWSTR, scratch: &mut Vec<u8>) -> Option<String> {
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

unsafe fn reg_value_dword(key: HKEY, name: PCWSTR) -> Option<u32> {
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
fn service_string_cell(value: Option<String>) -> String {
    match value {
        None => "-".to_string(),
        Some(text) if text.is_empty() => "~".to_string(),
        Some(text) if text.starts_with(['-', '~', '^']) => format!("^{text}"),
        Some(text) => text,
    }
}

fn service_dword_cell(value: Option<u32>) -> String {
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
    use std::fmt::Write;
    use windows::Win32::System::Registry::{RegOpenKeyExW, HKEY_LOCAL_MACHINE};

    if service.is_null() || fields == 0 || fields & !SERVICE_FIELDS_ALLOWED != 0 {
        return -1;
    }
    // The name is concatenated into a registry path, so the separator and the
    // wildcard characters are refused before the open. A space is a legal part
    // of many real service key names, so only control characters are rejected.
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
            return -1;
        }
        units.push(unit);
        index += 1;
    }
    if units.is_empty() || units.iter().all(|x| *x == 0x2E) || units.last().copied() == Some(0x20) {
        return -1;
    }
    let name = String::from_utf16_lossy(&units);
    let mut path = "SYSTEM\\CurrentControlSet\\Services\\".to_string();
    path.push_str(&name);
    let wide_path: Vec<u16> = path.encode_utf16().chain(std::iter::once(0)).collect();

    let mut key = HKEY::default();
    if RegOpenKeyExW(
        HKEY_LOCAL_MACHINE,
        PCWSTR(wide_path.as_ptr()),
        Some(0),
        KEY_READ,
        &mut key,
    )
    .is_err()
    {
        return -1;
    }

    let mut scratch = Vec::new();
    let mut image = None;
    let mut kind = None;
    let mut start = None;
    let mut enum_count = None;
    let mut dll = None;
    if fields & SERVICE_FIELD_IMAGE_PATH != 0 {
        image = reg_value_string(
            key,
            PCWSTR(windows::core::w!("ImagePath").as_ptr()),
            &mut scratch,
        );
    }
    if fields & SERVICE_FIELD_TYPE != 0 {
        kind = reg_value_dword(key, PCWSTR(windows::core::w!("Type").as_ptr()));
    }
    if fields & SERVICE_FIELD_START != 0 {
        start = reg_value_dword(key, PCWSTR(windows::core::w!("Start").as_ptr()));
    }
    if fields & SERVICE_FIELD_ENUM_COUNT != 0 {
        let wide_child: Vec<u16> = "Enum".encode_utf16().chain(std::iter::once(0)).collect();
        let mut sub = HKEY::default();
        if RegOpenKeyExW(
            key,
            PCWSTR(wide_child.as_ptr()),
            Some(0),
            KEY_READ,
            &mut sub,
        )
        .is_ok()
        {
            enum_count = reg_value_dword(sub, PCWSTR(windows::core::w!("Count").as_ptr()));
            let _ = RegCloseKey(sub);
        }
    }
    if fields & SERVICE_FIELD_SERVICE_DLL != 0 {
        let wide_child: Vec<u16> = "Parameters"
            .encode_utf16()
            .chain(std::iter::once(0))
            .collect();
        let mut sub = HKEY::default();
        if RegOpenKeyExW(
            key,
            PCWSTR(wide_child.as_ptr()),
            Some(0),
            KEY_READ,
            &mut sub,
        )
        .is_ok()
        {
            dll = reg_value_string(
                sub,
                PCWSTR(windows::core::w!("ServiceDll").as_ptr()),
                &mut scratch,
            );
            let _ = RegCloseKey(sub);
        }
    }
    let _ = RegCloseKey(key);

    let mut output = String::with_capacity(256);
    let _ = writeln!(
        output,
        "{name}\t{}\t{}\t{}\t{}\t{}",
        service_string_cell(image),
        service_dword_cell(kind),
        service_dword_cell(start),
        service_dword_cell(enum_count),
        service_string_cell(dll)
    );
    let bytes = output.as_bytes();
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
