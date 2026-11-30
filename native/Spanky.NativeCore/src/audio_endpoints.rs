//! Read-only výčet existujících audio endpointů FxProperties.

use std::fmt::Write as _;

use windows::core::{PCWSTR, PWSTR};
use windows::Win32::Foundation::{
    ERROR_FILE_NOT_FOUND, ERROR_MORE_DATA, ERROR_NO_MORE_ITEMS, ERROR_PATH_NOT_FOUND, ERROR_SUCCESS,
};
use windows::Win32::System::Registry::{
    RegCloseKey, RegEnumKeyExW, RegOpenKeyExW, HKEY, HKEY_LOCAL_MACHINE, KEY_READ, KEY_WOW64_64KEY,
};

use crate::reg_values::cell;

const RENDER: PCWSTR =
    windows::core::w!(r"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render");
const CAPTURE: PCWSTR =
    windows::core::w!(r"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture");
const INITIAL_NAME_UNITS: usize = 256;
const MAX_NAME_UNITS: usize = 16_384;
const MAX_KEYS: u32 = 65_536;
const MAX_ENDPOINTS: usize = 4096;
const MAX_OUTPUT_BYTES: usize = 1024 * 1024;

struct Key(HKEY);

impl Drop for Key {
    fn drop(&mut self) {
        // BEZPEČNOST: `Key` vlastní úspěšně otevřený handle z RegOpenKeyExW.
        unsafe {
            let _ = RegCloseKey(self.0);
        }
    }
}

fn cancelled(cancel: *const i32) -> bool {
    !cancel.is_null() && unsafe { std::ptr::read_volatile(cancel) } != 0
}

fn open(parent: HKEY, path: PCWSTR) -> Result<Key, u32> {
    let mut handle = HKEY::default();
    // BEZPEČNOST: `path` končí nulou a `handle` přijme otevřený klíč.
    let status = unsafe {
        RegOpenKeyExW(
            parent,
            path,
            Some(0),
            KEY_READ | KEY_WOW64_64KEY,
            &mut handle,
        )
    };
    if status == ERROR_SUCCESS {
        Ok(Key(handle))
    } else {
        Err(status.0)
    }
}

fn is_hex(unit: u16) -> bool {
    matches!(unit, 0x30..=0x39 | 0x41..=0x46 | 0x61..=0x66)
}

fn canonical_guid(units: &[u16]) -> bool {
    if units.len() != 38 || units[0] != 0x7b || units[37] != 0x7d {
        return false;
    }
    units.iter().enumerate().all(|(index, unit)| match index {
        0 | 37 => true,
        9 | 14 | 19 | 24 => *unit == 0x2d,
        _ => is_hex(*unit),
    })
}

fn append_root(
    output: &mut String,
    tag: char,
    root: &Key,
    cancel: *const i32,
    endpoints: &mut usize,
) -> Option<()> {
    let mut name = vec![0u16; INITIAL_NAME_UNITS];
    let mut index = 0u32;
    loop {
        if cancelled(cancel) {
            return None;
        }
        let mut units = name.len() as u32;
        // BEZPEČNOST: root je platný a `name` má `units` zapisovatelných jednotek.
        let status = unsafe {
            RegEnumKeyExW(
                root.0,
                index,
                Some(PWSTR(name.as_mut_ptr())),
                &mut units,
                None,
                None,
                None,
                None,
            )
        };
        match status {
            ERROR_NO_MORE_ITEMS => return Some(()),
            ERROR_MORE_DATA => {
                let needed = units as usize + 1;
                if needed <= name.len() || needed > MAX_NAME_UNITS {
                    return None;
                }
                name.resize(needed, 0);
                continue;
            }
            ERROR_SUCCESS => {}
            _ => return None,
        }

        let written = units as usize;
        if written == 0 || written >= name.len() || name[written] != 0 {
            return None;
        }
        index += 1;
        if index >= MAX_KEYS {
            return None;
        }

        let id_units = &name[..written];
        // Jiné zápisy mohou být pro .NET GUID platné, proto celý snapshot odmítneme,
        // místo aby endpoint ponechaný managed výčtem tiše zmizel.
        if !canonical_guid(id_units) {
            return None;
        }
        let id = String::from_utf16(id_units).ok()?;
        let relative: Vec<u16> = id
            .encode_utf16()
            .chain("\\FxProperties".encode_utf16())
            .chain(std::iter::once(0))
            .collect();
        match open(root.0, PCWSTR(relative.as_ptr())) {
            Ok(_) => {}
            Err(status) if status == ERROR_FILE_NOT_FOUND.0 || status == ERROR_PATH_NOT_FOUND.0 => {
                continue;
            }
            Err(_) => return None,
        }

        *endpoints += 1;
        if *endpoints > MAX_ENDPOINTS {
            return None;
        }
        let _ = writeln!(output, "{}\t{}", tag, cell(Some(id)));
        if output.len() > MAX_OUTPUT_BYTES {
            return None;
        }
    }
}

pub(crate) fn endpoint_ids(cancel: *const i32) -> Option<String> {
    if cancelled(cancel) {
        return None;
    }
    let mut output = String::with_capacity(4096);
    let mut endpoints = 0usize;
    for (tag, path) in [('R', RENDER), ('C', CAPTURE)] {
        let root = match open(HKEY_LOCAL_MACHINE, path) {
            Ok(key) => key,
            Err(status) if status == ERROR_FILE_NOT_FOUND.0 || status == ERROR_PATH_NOT_FOUND.0 => {
                continue;
            }
            Err(_) => return None,
        };
        append_root(&mut output, tag, &root, cancel, &mut endpoints)?;
    }
    Some(output)
}
