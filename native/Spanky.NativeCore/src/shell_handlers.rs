//! One read-only pass over the shared context-menu handler roots.

use std::fmt::Write as _;

use windows::core::{PCWSTR, PWSTR};
use windows::Win32::Foundation::{
    ERROR_FILE_NOT_FOUND, ERROR_MORE_DATA, ERROR_NO_MORE_ITEMS, ERROR_PATH_NOT_FOUND, ERROR_SUCCESS,
};
use windows::Win32::System::Environment::ExpandEnvironmentStringsW;
use windows::Win32::System::Registry::{
    RegCloseKey, RegEnumKeyExW, RegOpenKeyExW, RegQueryValueExW, HKEY, HKEY_CLASSES_ROOT,
    HKEY_CURRENT_USER, KEY_READ, REG_EXPAND_SZ, REG_SZ, REG_VALUE_TYPE,
};

use crate::reg_values::cell;

const ROOTS: [&str; 4] = [
    r"*\shellex\ContextMenuHandlers",
    r"Directory\shellex\ContextMenuHandlers",
    r"Directory\Background\shellex\ContextMenuHandlers",
    r"Folder\shellex\ContextMenuHandlers",
];
const CONTEXT_ROOTS: [&str; 3] = [
    r"*\shellex\ContextMenuHandlers",
    r"Directory\shellex\ContextMenuHandlers",
    r"Directory\Background\shellex\ContextMenuHandlers",
];
const BLOCKED_PATH: &str = r"Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked";
const INITIAL_NAME_UNITS: usize = 256;
const MAX_NAME_UNITS: usize = 16_384;
const INITIAL_VALUE_BYTES: usize = 1_024;
const MAX_VALUE_BYTES: usize = 1_048_576;
const MAX_EXPANDED_UNITS: usize = 32_767;
const MAX_KEYS_PER_ROOT: usize = 4_096;
const MAX_HANDLERS: usize = 4_096;
const MAX_OUTPUT_BYTES: usize = 2 * 1024 * 1024;

struct Key(HKEY);

impl Drop for Key {
    fn drop(&mut self) {
        // SAFETY: `Key` owns a successful RegOpenKeyExW handle.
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

fn read_default_text(key: &Key, scratch: &mut Vec<u8>) -> Result<Option<String>, ()> {
    if scratch.is_empty() {
        scratch.resize(INITIAL_VALUE_BYTES, 0);
    }
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes: u32;
    let mut status;
    // SAFETY: `scratch` stays alive and writable across every retry.
    loop {
        bytes = scratch.len() as u32;
        status = unsafe {
            RegQueryValueExW(
                key.0,
                None,
                None,
                Some(&mut kind),
                Some(scratch.as_mut_ptr()),
                Some(&mut bytes),
            )
        };
        if status != ERROR_MORE_DATA {
            break;
        }
        let needed = bytes as usize;
        if needed <= scratch.len() || needed > MAX_VALUE_BYTES {
            return Err(());
        }
        scratch.resize(needed, 0);
    }
    match status {
        ERROR_FILE_NOT_FOUND => return Ok(None),
        ERROR_SUCCESS => {}
        _ => return Err(()),
    }
    if kind.0 != REG_SZ.0 && kind.0 != REG_EXPAND_SZ.0 {
        return Err(());
    }
    let taken = bytes as usize;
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
    let text = String::from_utf16(&units).map_err(|_| ())?;
    if kind.0 == REG_EXPAND_SZ.0 && text.contains('%') {
        expand_text(text).map(Some)
    } else {
        Ok(Some(text))
    }
}

fn expand_text(source: String) -> Result<String, ()> {
    if source.is_empty() {
        return Ok(source);
    }
    let wide: Vec<u16> = source.encode_utf16().chain(std::iter::once(0)).collect();
    let mut capacity = INITIAL_VALUE_BYTES;
    loop {
        if capacity > MAX_EXPANDED_UNITS {
            return Err(());
        }
        let mut buffer = vec![0u16; capacity];
        // SAFETY: both UTF-16 strings are terminated and the output has `capacity` units.
        let reported =
            unsafe { ExpandEnvironmentStringsW(PCWSTR(wide.as_ptr()), Some(&mut buffer)) } as usize;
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

fn server_path(clsid: &str, scratch: &mut Vec<u8>) -> Result<Option<String>, ()> {
    let path = format!(r"CLSID\{clsid}\InprocServer32");
    let wide: Vec<u16> = path.encode_utf16().chain(std::iter::once(0)).collect();
    match open_key(HKEY_CLASSES_ROOT, PCWSTR(wide.as_ptr())) {
        Ok(key) => read_default_text(&key, scratch),
        Err(code) if code == ERROR_FILE_NOT_FOUND.0 || code == ERROR_PATH_NOT_FOUND.0 => Ok(None),
        Err(_) => Err(()),
    }
}

fn blocked_value_exists(key: &Key, name: &str, scratch: &mut Vec<u8>) -> Result<bool, ()> {
    if scratch.is_empty() {
        scratch.resize(INITIAL_VALUE_BYTES, 0);
    }
    let wide: Vec<u16> = name.encode_utf16().chain(std::iter::once(0)).collect();
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = scratch.len() as u32;
    // SAFETY: název je ukončený nulou a scratch zůstává zapisovatelná po celé dotazu.
    let status = unsafe {
        RegQueryValueExW(
            key.0,
            PCWSTR(wide.as_ptr()),
            None,
            Some(&mut kind),
            Some(scratch.as_mut_ptr()),
            Some(&mut bytes),
        )
    };
    match status {
        ERROR_FILE_NOT_FOUND => Ok(false),
        ERROR_SUCCESS | ERROR_MORE_DATA => {
            // RegistryKey.GetValue vrací null pro REG_NONE a REG_LINK.
            Ok(kind.0 != 0 && kind.0 != 6)
        }
        _ => Err(()),
    }
}

pub(crate) fn read_context_menu_rows() -> Option<String> {
    let blocked_path: Vec<u16> = BLOCKED_PATH
        .encode_utf16()
        .chain(std::iter::once(0))
        .collect();
    let blocked = match open_key(HKEY_CURRENT_USER, PCWSTR(blocked_path.as_ptr())) {
        Ok(key) => Some(key),
        Err(code) if code == ERROR_FILE_NOT_FOUND.0 || code == ERROR_PATH_NOT_FOUND.0 => None,
        Err(_) => return None,
    };
    let mut names = vec![0u16; INITIAL_NAME_UNITS];
    let mut scratch = Vec::new();
    let mut output = String::with_capacity(4 * 1024);
    let mut handlers = 0usize;
    for (root_code, root) in CONTEXT_ROOTS.iter().enumerate() {
        let wide: Vec<u16> = root.encode_utf16().chain(std::iter::once(0)).collect();
        let key = match open_key(HKEY_CLASSES_ROOT, PCWSTR(wide.as_ptr())) {
            Ok(key) => key,
            Err(code) if code == ERROR_FILE_NOT_FOUND.0 || code == ERROR_PATH_NOT_FOUND.0 => {
                continue;
            }
            Err(_) => return None,
        };
        let mut index = 0u32;
        let mut keys = 0usize;
        loop {
            let mut units = names.len() as u32;
            // SAFETY: klíč je otevřený a names má `units` zapisovatelných jednotek.
            let status = unsafe {
                RegEnumKeyExW(
                    key.0,
                    index,
                    Some(PWSTR(names.as_mut_ptr())),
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
                    if needed <= names.len() || needed > MAX_NAME_UNITS {
                        return None;
                    }
                    names.resize(needed, 0);
                    continue;
                }
                ERROR_SUCCESS => {}
                _ => return None,
            }
            let written = units as usize;
            if written == 0 || written >= names.len() || names[written] != 0 {
                return None;
            }
            keys += 1;
            if keys > MAX_KEYS_PER_ROOT {
                return None;
            }
            let name = String::from_utf16(&names[..written]).ok()?;
            let clsid = match open_key(key.0, PCWSTR(names.as_ptr())) {
                Ok(handler) => match read_default_text(&handler, &mut scratch) {
                    Ok(Some(value)) => value,
                    Ok(None) => name.clone(),
                    Err(()) => return None,
                },
                Err(code) if code == ERROR_FILE_NOT_FOUND.0 => name.clone(),
                Err(_) => return None,
            };
            let clsid = clsid.trim();
            if !clsid.starts_with('{') {
                index += 1;
                continue;
            }
            let enabled = match &blocked {
                Some(key) => !blocked_value_exists(key, clsid, &mut scratch).ok()?,
                None => true,
            };
            let _ = writeln!(
                output,
                "{}\t{}\t{}\t{}",
                cell(Some(name)),
                cell(Some(clsid.to_string())),
                root_code,
                u8::from(!enabled)
            );
            if output.len() > MAX_OUTPUT_BYTES {
                return None;
            }
            handlers += 1;
            if handlers > MAX_HANDLERS {
                return None;
            }
            index += 1;
        }
    }
    Some(output)
}

pub fn read_rows() -> Option<String> {
    let mut names = vec![0u16; INITIAL_NAME_UNITS];
    let mut scratch = Vec::new();
    let mut output = String::with_capacity(4 * 1024);
    let mut handlers = 0usize;
    for root in ROOTS {
        let wide: Vec<u16> = root.encode_utf16().chain(std::iter::once(0)).collect();
        let key = match open_key(HKEY_CLASSES_ROOT, PCWSTR(wide.as_ptr())) {
            Ok(key) => key,
            Err(code) if code == ERROR_FILE_NOT_FOUND.0 || code == ERROR_PATH_NOT_FOUND.0 => {
                continue
            }
            Err(_) => return None,
        };
        let mut index = 0u32;
        let mut keys = 0usize;
        loop {
            let mut units = names.len() as u32;
            // SAFETY: `key` is live and `names` has `units` writable units.
            let status = unsafe {
                RegEnumKeyExW(
                    key.0,
                    index,
                    Some(PWSTR(names.as_mut_ptr())),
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
                    if needed <= names.len() || needed > MAX_NAME_UNITS {
                        return None;
                    }
                    names.resize(needed, 0);
                    continue;
                }
                ERROR_SUCCESS => {}
                _ => return None,
            }
            let written = units as usize;
            if written == 0 || written >= names.len() || names[written] != 0 {
                return None;
            }
            keys += 1;
            if keys > MAX_KEYS_PER_ROOT {
                return None;
            }
            let handler = match open_key(key.0, PCWSTR(names.as_ptr())) {
                Ok(handler) => handler,
                Err(code) if code == ERROR_FILE_NOT_FOUND.0 => {
                    index += 1;
                    continue;
                }
                Err(_) => return None,
            };
            let Some(raw) = read_default_text(&handler, &mut scratch).ok()? else {
                index += 1;
                continue;
            };
            let clsid = raw.trim();
            if clsid.is_empty() {
                index += 1;
                continue;
            }
            let path = server_path(clsid, &mut scratch).ok()?;
            let _ = writeln!(output, "{}\t{}", cell(Some(clsid.to_string())), cell(path));
            if output.len() > MAX_OUTPUT_BYTES {
                return None;
            }
            handlers += 1;
            if handlers > MAX_HANDLERS {
                return None;
            }
            index += 1;
        }
    }
    Some(output)
}
