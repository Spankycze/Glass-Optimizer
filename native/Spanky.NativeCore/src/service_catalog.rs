//! Reads the same four service cells as the managed catalog, or yields no verdict.

use std::fmt::Write as _;

use windows::core::{PCWSTR, PWSTR};
use windows::Win32::Foundation::{
    ERROR_FILE_NOT_FOUND, ERROR_MORE_DATA, ERROR_NO_MORE_ITEMS, ERROR_SUCCESS,
};
use windows::Win32::System::Environment::ExpandEnvironmentStringsW;
use windows::Win32::System::Registry::{
    RegCloseKey, RegEnumKeyExW, RegOpenKeyExW, RegQueryValueExW, HKEY, HKEY_LOCAL_MACHINE,
    KEY_READ, REG_DWORD, REG_EXPAND_SZ, REG_SZ, REG_VALUE_TYPE,
};

use crate::reg_values::cell;

const SERVICES: &str = r"SYSTEM\CurrentControlSet\Services";
const TYPE: PCWSTR = windows::core::w!("Type");
const START: PCWSTR = windows::core::w!("Start");
const DISPLAY_NAME: PCWSTR = windows::core::w!("DisplayName");
const IMAGE_PATH: PCWSTR = windows::core::w!("ImagePath");
const INITIAL_NAME_UNITS: usize = 256;
const MAX_NAME_UNITS: usize = 16_384;
const INITIAL_VALUE_BYTES: usize = 1_024;
const MAX_VALUE_BYTES: usize = 1_048_576;
const MAX_EXPANDED_UNITS: usize = 32_767;
const MAX_KEYS: usize = 65_536;
const MAX_SERVICES: usize = 65_536;
const MAX_OUTPUT_BYTES: usize = 4 * 1_024 * 1_024;

struct Key(HKEY);

impl Drop for Key {
    fn drop(&mut self) {
        // SAFETY: `Key` exclusively owns a successful RegOpenKeyExW handle.
        unsafe {
            let _ = RegCloseKey(self.0);
        }
    }
}

fn open_key(parent: HKEY, path: PCWSTR) -> Result<Key, u32> {
    let mut handle = HKEY::default();
    // SAFETY: `path` is NUL-terminated and `handle` receives the opened key.
    let status = unsafe { RegOpenKeyExW(parent, path, Some(0), KEY_READ, &mut handle) };
    if status == ERROR_SUCCESS {
        Ok(Key(handle))
    } else {
        Err(status.0)
    }
}

fn open_service(root: &Key, name: &[u16]) -> Result<Option<Key>, ()> {
    match open_key(root.0, PCWSTR(name.as_ptr())) {
        Ok(key) => Ok(Some(key)),
        Err(status) if status == ERROR_FILE_NOT_FOUND.0 => Ok(None),
        Err(_) => Err(()),
    }
}

fn read_dword(key: &Key, name: PCWSTR) -> Result<Option<u32>, ()> {
    let mut value = 0u32;
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = std::mem::size_of_val(&value) as u32;
    // SAFETY: `name` is NUL-terminated and both outputs have the reported capacity.
    let status = unsafe {
        RegQueryValueExW(
            key.0,
            name,
            None,
            Some(&mut kind),
            Some((&mut value as *mut u32).cast::<u8>()),
            Some(&mut bytes as *mut u32),
        )
    };
    match status {
        ERROR_FILE_NOT_FOUND => Ok(None),
        ERROR_SUCCESS if kind.0 == REG_DWORD.0 && bytes as usize == std::mem::size_of::<u32>() => {
            Ok(Some(value))
        }
        _ => Err(()),
    }
}

fn read_text(
    key: &Key,
    name: PCWSTR,
    scratch: &mut Vec<u8>,
    expand: bool,
) -> Result<Option<String>, ()> {
    let (kind, taken) = query_value(key, name, scratch)?;
    let Some(taken) = taken else {
        return Ok(None);
    };
    if kind.0 != REG_SZ.0 && kind.0 != REG_EXPAND_SZ.0 {
        return Err(());
    }
    let units = text_units(scratch, taken)?;
    if expand && kind.0 == REG_EXPAND_SZ.0 && units.contains(&(b'%' as u16)) {
        return expand_units(units).map(Some);
    }
    String::from_utf16(&units).map(Some).map_err(|_| ())
}

/// Runs the value query, growing `scratch` while the provider reports more data.
/// `Ok(None)` is a value that does not exist; `Ok(Some(bytes))` is a successful
/// read and hands back how many bytes the provider wrote.
fn query_value(
    key: &Key,
    name: PCWSTR,
    scratch: &mut Vec<u8>,
) -> Result<(REG_VALUE_TYPE, Option<usize>), ()> {
    if scratch.is_empty() {
        scratch.resize(INITIAL_VALUE_BYTES, 0);
    }
    let mut kind = REG_VALUE_TYPE::default();
    loop {
        let mut bytes = scratch.len() as u32;
        // SAFETY: `name` is NUL-terminated and `scratch` outlives every retry.
        let status = unsafe {
            RegQueryValueExW(
                key.0,
                PCWSTR(name.as_ptr()),
                None,
                Some(&mut kind),
                Some(scratch.as_mut_ptr()),
                Some(&mut bytes as *mut u32),
            )
        };
        match status {
            ERROR_MORE_DATA => {
                let needed = bytes as usize;
                if needed <= scratch.len() || needed > MAX_VALUE_BYTES {
                    return Err(());
                }
                scratch.resize(needed, 0);
            }
            ERROR_FILE_NOT_FOUND => return Ok((kind, None)),
            ERROR_SUCCESS => return Ok((kind, Some(bytes as usize))),
            _ => return Err(()),
        }
    }
}

/// The UTF-16 units of a string value, without the trailing terminator and
/// refused when a NUL sits inside the text.
fn text_units(scratch: &[u8], taken: usize) -> Result<Vec<u16>, ()> {
    if taken > scratch.len() || !taken.is_multiple_of(2) {
        return Err(());
    }
    let mut units: Vec<u16> = scratch[..taken]
        .as_chunks::<2>()
        .0
        .iter()
        .map(|pair| u16::from_le_bytes(*pair))
        .collect();
    if units.last() == Some(&0) {
        units.pop();
    }
    if units.contains(&0) {
        return Err(());
    }
    Ok(units)
}

fn expand_units(mut source: Vec<u16>) -> Result<String, ()> {
    if source.is_empty() {
        return Ok(String::new());
    }
    source.push(0);
    let mut capacity = INITIAL_VALUE_BYTES;
    loop {
        if capacity > MAX_EXPANDED_UNITS {
            return Err(());
        }
        let mut buffer = vec![0u16; capacity];
        // SAFETY: both UTF-16 strings are terminated and the output has `capacity` units.
        let reported =
            unsafe { ExpandEnvironmentStringsW(PCWSTR(source.as_ptr()), Some(&mut buffer)) }
                as usize;
        if reported > capacity {
            capacity = reported;
            continue;
        }
        if reported == 0 {
            return Err(());
        }
        let expanded = &buffer[..reported - 1];
        if expanded.contains(&0) {
            return Err(());
        }
        return String::from_utf16(expanded).map_err(|_| ());
    }
}

pub fn read_catalog() -> Option<String> {
    let path: Vec<u16> = SERVICES.encode_utf16().chain(std::iter::once(0)).collect();
    let root = open_key(HKEY_LOCAL_MACHINE, PCWSTR(path.as_ptr())).ok()?;
    let mut name_buffer = vec![0u16; INITIAL_NAME_UNITS];
    let mut scratch = Vec::new();
    let mut output = String::with_capacity(64 * 1024);
    let mut index = 0u32;
    let mut keys = 0usize;
    let mut services = 0usize;
    loop {
        let mut units = name_buffer.len() as u32;
        // SAFETY: the root is live and `name_buffer` has `units` writable units.
        let status = unsafe {
            RegEnumKeyExW(
                root.0,
                index,
                Some(PWSTR(name_buffer.as_mut_ptr())),
                &mut units,
                None,
                None,
                None,
                None,
            )
        };
        match status {
            ERROR_NO_MORE_ITEMS => break,
            ERROR_MORE_DATA => {
                let needed = units as usize + 1;
                if needed <= name_buffer.len() || needed > MAX_NAME_UNITS {
                    return None;
                }
                name_buffer.resize(needed, 0);
                continue;
            }
            ERROR_SUCCESS => {}
            _ => return None,
        }
        let written = units as usize;
        if written == 0 || written >= name_buffer.len() || name_buffer[written] != 0 {
            return None;
        }
        keys += 1;
        if keys > MAX_KEYS {
            return None;
        }
        let name = &name_buffer[..written];
        let Some(key) = open_service(&root, name).ok()? else {
            index += 1;
            continue;
        };
        let service_type = read_dword(&key, TYPE).ok()?.unwrap_or(0);
        if service_type > i32::MAX as u32 {
            return None;
        }
        if service_type & 0x30 == 0 {
            index += 1;
            continue;
        }
        let start = i32::try_from(read_dword(&key, START).ok()?.unwrap_or(3)).ok()?;
        let service_name = String::from_utf16(name).ok()?;
        let display = match read_text(&key, DISPLAY_NAME, &mut scratch, true).ok()? {
            Some(value) => value,
            None => service_name.clone(),
        };
        let image = read_text(&key, IMAGE_PATH, &mut scratch, true)
            .ok()?
            .unwrap_or_default();
        services += 1;
        if services > MAX_SERVICES {
            return None;
        }
        let _ = writeln!(
            output,
            "{}\t{}\t{}\t{}",
            cell(Some(service_name)),
            start,
            cell(Some(display)),
            cell(Some(image))
        );
        if output.len() > MAX_OUTPUT_BYTES {
            return None;
        }
        index += 1;
    }
    Some(output)
}

pub fn read_auto_services() -> Option<String> {
    let path: Vec<u16> = SERVICES.encode_utf16().chain(std::iter::once(0)).collect();
    let root = open_key(HKEY_LOCAL_MACHINE, PCWSTR(path.as_ptr())).ok()?;
    let mut name_buffer = vec![0u16; INITIAL_NAME_UNITS];
    let mut scratch = Vec::new();
    let mut output = String::with_capacity(4 * 1024);
    let mut index = 0u32;
    let mut keys = 0usize;
    let mut services = 0usize;
    loop {
        let mut units = name_buffer.len() as u32;
        // SAFETY: the root is live and `name_buffer` has `units` writable units.
        let status = unsafe {
            RegEnumKeyExW(
                root.0,
                index,
                Some(PWSTR(name_buffer.as_mut_ptr())),
                &mut units,
                None,
                None,
                None,
                None,
            )
        };
        match status {
            ERROR_NO_MORE_ITEMS => break,
            ERROR_MORE_DATA => {
                let needed = units as usize + 1;
                if needed <= name_buffer.len() || needed > MAX_NAME_UNITS {
                    return None;
                }
                name_buffer.resize(needed, 0);
                continue;
            }
            ERROR_SUCCESS => {}
            _ => return None,
        }
        let written = units as usize;
        if written == 0 || written >= name_buffer.len() || name_buffer[written] != 0 {
            return None;
        }
        keys += 1;
        if keys > MAX_KEYS {
            return None;
        }
        let name = &name_buffer[..written];
        let Some(key) = open_service(&root, name).ok()? else {
            index += 1;
            continue;
        };
        if read_dword(&key, START).ok()? != Some(2) {
            index += 1;
            continue;
        }
        let image = read_text(&key, IMAGE_PATH, &mut scratch, false)
            .ok()?
            .unwrap_or_default();
        let service_name = String::from_utf16(name).ok()?;
        services += 1;
        if services > MAX_SERVICES {
            return None;
        }
        let _ = writeln!(
            output,
            "{}\t{}",
            cell(Some(service_name)),
            cell(Some(image))
        );
        if output.len() > MAX_OUTPUT_BYTES {
            return None;
        }
        index += 1;
    }
    Some(output)
}

#[cfg(test)]
mod tests;
