mod events;
mod files;
mod machine;
mod memory;
mod process;
mod sensors;
mod signing;

use windows::Win32::Foundation::ERROR_SUCCESS;
use windows::Win32::System::Registry::HKEY;
use windows::Win32::System::Registry::REG_DWORD;
use windows::Win32::System::Registry::REG_EXPAND_SZ;
use windows::Win32::System::Registry::REG_SZ;
use windows::Win32::System::Registry::REG_VALUE_TYPE;
use windows::Win32::System::Registry::RegQueryValueExW;
use windows::core::PCWSTR;

unsafe fn read_registry_dword(key: HKEY, name: PCWSTR, value: *mut i32) -> bool {
    if key.is_invalid() || name.0.is_null() || value.is_null() {
        return false;
    }
    let mut kind = REG_VALUE_TYPE::default();
    let mut data = 0i32;
    let mut size = std::mem::size_of::<i32>() as u32;
    if RegQueryValueExW(
        key,
        name,
        None,
        Some(&mut kind),
        Some((&mut data as *mut i32).cast()),
        Some(&mut size),
    ) != ERROR_SUCCESS
        || kind != REG_DWORD
        || size != std::mem::size_of::<i32>() as u32
    {
        return false;
    }
    *value = data;
    true
}

pub(crate) unsafe fn read_registry_string(
    key: HKEY,
    name: PCWSTR,
    allow_dword: bool,
) -> Option<String> {
    if key.is_invalid() || name.0.is_null() {
        return None;
    }
    let (kind, bytes) = query_value_shape(key, name)?;
    if kind == REG_DWORD {
        return allow_dword
            .then(|| read_dword_text(key, name, bytes))
            .flatten();
    }
    if !is_text_value(kind) || !is_usable_text_size(bytes) {
        return None;
    }
    read_text(key, name, bytes)
}

/// The stored type and byte length of one value, read without touching its data.
unsafe fn query_value_shape(key: HKEY, name: PCWSTR) -> Option<(REG_VALUE_TYPE, u32)> {
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = 0u32;
    if RegQueryValueExW(key, name, None, Some(&mut kind), None, Some(&mut bytes)) != ERROR_SUCCESS {
        return None;
    }
    Some((kind, bytes))
}

fn is_text_value(kind: REG_VALUE_TYPE) -> bool {
    matches!(kind, REG_SZ | REG_EXPAND_SZ)
}

/// A text value is read only at a size a caller can use: non-empty, even, and
/// inside the budget the callers of this probe already tolerate.
fn is_usable_text_size(bytes: u32) -> bool {
    bytes != 0 && bytes <= 16 * 1024 && bytes.is_multiple_of(2)
}

/// A DWORD is answered as its decimal text, and only at exactly four bytes.
unsafe fn read_dword_text(key: HKEY, name: PCWSTR, bytes: u32) -> Option<String> {
    if bytes != std::mem::size_of::<u32>() as u32 {
        return None;
    }
    let mut kind = REG_VALUE_TYPE::default();
    let mut size = bytes;
    let mut value = 0u32;
    let status = RegQueryValueExW(
        key,
        name,
        None,
        Some(&mut kind),
        Some((&mut value as *mut u32).cast()),
        Some(&mut size),
    );
    if status != ERROR_SUCCESS || kind != REG_DWORD || size != std::mem::size_of::<u32>() as u32 {
        return None;
    }
    Some(value.to_string())
}

/// Reads a text value and stops at its NUL; invalid UTF-16 is no verdict.
unsafe fn read_text(key: HKEY, name: PCWSTR, bytes: u32) -> Option<String> {
    let mut kind = REG_VALUE_TYPE::default();
    let mut size = bytes;
    let mut data = vec![0u16; bytes as usize / 2];
    let status = RegQueryValueExW(
        key,
        name,
        None,
        Some(&mut kind),
        Some(data.as_mut_ptr().cast()),
        Some(&mut size),
    );
    if status != ERROR_SUCCESS || !is_text_value(kind) {
        return None;
    }
    let end = data
        .iter()
        .position(|unit| *unit == 0)
        .unwrap_or(data.len());
    String::from_utf16(&data[..end]).ok()
}

#[cfg(test)]
mod tests;
