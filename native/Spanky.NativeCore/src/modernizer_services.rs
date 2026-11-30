use std::fmt::Write;

use windows::core::{PCWSTR, PWSTR};
use windows::Win32::Foundation::{
    ERROR_FILE_NOT_FOUND, ERROR_MORE_DATA, ERROR_NO_MORE_ITEMS, ERROR_SUCCESS,
};
use windows::Win32::System::Registry::{
    RegCloseKey, RegEnumKeyExW, RegOpenKeyExW, RegQueryValueExW, HKEY, HKEY_LOCAL_MACHINE,
    KEY_READ, REG_VALUE_TYPE,
};

const SERVICES: &str = r"SYSTEM\CurrentControlSet\Services";
const REG_DWORD: u32 = 4;
const START_NAME: [u16; 6] = [
    b'S' as u16,
    b'T' as u16,
    b'A' as u16,
    b'R' as u16,
    b'T' as u16,
    0,
];
const NAME_UNITS: usize = 256;
const MAX_SERVICES: usize = 65_536;

fn wide(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(std::iter::once(0)).collect()
}

fn open_root() -> Option<HKEY> {
    let path = wide(SERVICES);
    let mut key = HKEY::default();
    let status = unsafe {
        RegOpenKeyExW(
            HKEY_LOCAL_MACHINE,
            PCWSTR(path.as_ptr()),
            Some(0),
            KEY_READ,
            &mut key,
        )
    };
    (status == ERROR_SUCCESS).then_some(key)
}

fn service_state(root: HKEY, name: &[u16]) -> Option<(bool, Option<u32>)> {
    let mut path = [0u16; NAME_UNITS];
    path[..name.len()].copy_from_slice(name);
    let mut key = HKEY::default();
    let status = unsafe { RegOpenKeyExW(root, PCWSTR(path.as_ptr()), Some(0), KEY_READ, &mut key) };
    if status != ERROR_SUCCESS {
        return Some((false, None));
    }
    let mut value = 0u32;
    let mut kind = REG_VALUE_TYPE::default();
    let expected_bytes = std::mem::size_of::<u32>() as u32;
    let mut bytes = expected_bytes;
    let status = unsafe {
        RegQueryValueExW(
            key,
            PCWSTR(START_NAME.as_ptr()),
            None,
            Some(&mut kind),
            Some((&mut value as *mut u32).cast()),
            Some(&mut bytes),
        )
    };
    let _ = unsafe { RegCloseKey(key) };
    match status {
        ERROR_FILE_NOT_FOUND => Some((true, None)),
        ERROR_SUCCESS if kind.0 == REG_DWORD && bytes == expected_bytes => {
            Some((true, Some(value)))
        }
        ERROR_SUCCESS => None,
        ERROR_MORE_DATA => None,
        _ => Some((true, None)),
    }
}

fn ascii_lower(unit: u16) -> u16 {
    if (b'A' as u16..=b'Z' as u16).contains(&unit) {
        unit + 32
    } else {
        unit
    }
}

fn equals_ignore_ascii(units: &[u16], expected: &[u8]) -> bool {
    units.len() == expected.len()
        && units
            .iter()
            .zip(expected)
            .all(|(&unit, &byte)| ascii_lower(unit) == ascii_lower(u16::from(byte)))
}

fn starts_with_ignore_ascii(units: &[u16], prefix: &[u8]) -> bool {
    units.len() >= prefix.len() && equals_ignore_ascii(&units[..prefix.len()], prefix)
}

fn is_vendor_prefix(name: &[u16]) -> bool {
    starts_with_ignore_ascii(name, b"GoogleUpdaterService")
        || starts_with_ignore_ascii(name, b"GoogleUpdaterInternalService")
}

pub fn state_text() -> Option<String> {
    let root = open_root()?;
    let mut buffer = [0u16; NAME_UNITS];
    let mut index = 0u32;
    let mut service_count = 0usize;
    let mut vendor_present = 0u32;
    let mut vendor_tuned = 0u32;
    let mut lltdio = (false, None);
    let mut armoury = (false, None);
    let mut asus = (false, None);
    let mut asus_rog = (false, None);

    let result = (|| {
        loop {
            let mut units = buffer.len() as u32;
            let status = unsafe {
                RegEnumKeyExW(
                    root,
                    index,
                    Some(PWSTR(buffer.as_mut_ptr())),
                    &mut units,
                    None,
                    None,
                    None,
                    None,
                )
            };
            if status == ERROR_NO_MORE_ITEMS {
                break Some(());
            }
            if status == ERROR_MORE_DATA {
                break None;
            }
            if status != ERROR_SUCCESS {
                break None;
            }
            let written = (units as usize).min(buffer.len());
            let end = buffer[..written]
                .iter()
                .position(|unit| *unit == 0)
                .unwrap_or(written);
            let name = &buffer[..end];
            // .NET OrdinalIgnoreCase can fold non-ASCII to ASCII; defer those names.
            if end == NAME_UNITS || name.iter().any(|unit| *unit > 0x7f) {
                break None;
            }
            if is_vendor_prefix(name) {
                vendor_present += 1;
                let (_, start) = service_state(root, name)?;
                if start == Some(3) {
                    vendor_tuned += 1;
                }
            } else if equals_ignore_ascii(name, b"lltdio") {
                lltdio = service_state(root, name)?;
            } else if equals_ignore_ascii(name, b"ArmouryCrateDownloadTool") {
                armoury = service_state(root, name)?;
            } else if equals_ignore_ascii(name, b"asus") {
                asus = service_state(root, name)?;
            } else if equals_ignore_ascii(name, b"AsusROGLSLService") {
                asus_rog = service_state(root, name)?;
            }
            index += 1;
            service_count += 1;
            if service_count > MAX_SERVICES {
                break None;
            }
        }
    })();
    let _ = unsafe { RegCloseKey(root) };
    result?;

    vendor_present += u32::from(asus.0) + u32::from(asus_rog.0);
    vendor_tuned += u32::from(asus.1 == Some(3)) + u32::from(asus_rog.1 == Some(3));

    let mut text = String::with_capacity(32);
    let _ = writeln!(
        text,
        "{}\t{}\t{}\t{}\t{}",
        u8::from(lltdio.0 && lltdio.1 == Some(3)),
        u8::from(armoury.0),
        u8::from(armoury.0 && armoury.1 == Some(4)),
        vendor_present,
        vendor_tuned,
    );
    Some(text)
}
