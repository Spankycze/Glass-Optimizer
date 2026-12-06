use windows::core::{PCWSTR, PWSTR};
use windows::Win32::Foundation::{
    ERROR_FILE_NOT_FOUND, ERROR_MORE_DATA, ERROR_NO_MORE_ITEMS, ERROR_PATH_NOT_FOUND,
    ERROR_SUCCESS, WIN32_ERROR,
};
use windows::Win32::System::Registry::{
    RegCloseKey, RegEnumKeyExW, RegOpenKeyExW, RegQueryValueExW, HKEY, HKEY_LOCAL_MACHINE,
    KEY_READ, KEY_WOW64_64KEY, REG_VALUE_TYPE,
};

const VALUE_NAMES: [&str; 3] = [
    "EnhancedPowerManagementEnabled",
    "SelectiveSuspendEnabled",
    "DeviceSelectiveSuspended",
];
const ROOTS: [&str; 3] = [
    r"SYSTEM\CurrentControlSet\Enum\USB",
    r"SYSTEM\CurrentControlSet\Enum\USBSTOR",
    r"SYSTEM\CurrentControlSet\Enum\HID",
];
const SUFFIX: &[u16] = &[
    b'\\' as u16,
    b'D' as u16,
    b'e' as u16,
    b'v' as u16,
    b'i' as u16,
    b'c' as u16,
    b'e' as u16,
    b' ' as u16,
    b'P' as u16,
    b'a' as u16,
    b'r' as u16,
    b'a' as u16,
    b'm' as u16,
    b'e' as u16,
    b't' as u16,
    b'e' as u16,
    b'r' as u16,
    b's' as u16,
    0,
];
const MAX_VALUE_BYTES: usize = 64 * 1024;

struct Key(HKEY);

impl Drop for Key {
    fn drop(&mut self) {
        unsafe {
            let _ = RegCloseKey(self.0);
        }
    }
}

fn wide_small<const N: usize>(text: &str) -> Option<[u16; N]> {
    let mut units = [0u16; N];
    for (index, unit) in text.encode_utf16().enumerate() {
        if index + 1 >= N {
            return None;
        }
        units[index] = unit;
    }
    Some(units)
}

fn open(parent: HKEY, path: &[u16]) -> Result<Key, WIN32_ERROR> {
    let mut key = HKEY::default();
    let status = unsafe {
        RegOpenKeyExW(
            parent,
            PCWSTR(path.as_ptr()),
            Some(0),
            KEY_READ | KEY_WOW64_64KEY,
            &mut key,
        )
    };
    if status == ERROR_SUCCESS {
        Ok(Key(key))
    } else {
        Err(status)
    }
}

fn enum_subkeys(parent: HKEY, mut visit: impl FnMut(&[u16]) -> Option<()>) -> Option<()> {
    let mut buffer = [0u16; 512];
    let mut index = 0u32;
    loop {
        let mut units = buffer.len() as u32;
        let status = unsafe {
            RegEnumKeyExW(
                parent,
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
            return Some(());
        }
        if status != ERROR_SUCCESS {
            return None;
        }
        let written = (units as usize).min(buffer.len().saturating_sub(1));
        visit(&buffer[..=written])?;
        index += 1;
        if index >= 100_000 {
            return None;
        }
    }
}

#[derive(Clone, Copy)]
enum ValueRead {
    Absent,
    Present(bool),
    PresentOther,
    Error,
}

fn parse_i32_units(units: &[u16]) -> Option<i32> {
    let mut units = units;
    while let Some((&first, rest)) = units.split_first() {
        if !matches!(first, 9..=13 | 32) {
            break;
        }
        units = rest;
    }
    while let Some((&last, rest)) = units.split_last() {
        if !matches!(last, 9..=13 | 32) {
            break;
        }
        units = rest;
    }
    let (negative, digits) = match units.split_first() {
        Some((&unit, rest)) if unit == b'-' as u16 => (true, rest),
        Some((&unit, rest)) if unit == b'+' as u16 => (false, rest),
        _ => (false, units),
    };
    if digits.is_empty() {
        return None;
    }
    let mut magnitude = 0i64;
    for &unit in digits {
        if !(b'0' as u16..=b'9' as u16).contains(&unit) {
            return None;
        }
        magnitude = magnitude
            .checked_mul(10)?
            .checked_add((unit - b'0' as u16) as i64)?;
    }
    if negative {
        if magnitude == i32::MAX as i64 + 1 {
            Some(i32::MIN)
        } else if magnitude <= i32::MAX as i64 {
            Some(-(magnitude as i32))
        } else {
            None
        }
    } else if magnitude <= i32::MAX as i64 {
        Some(magnitude as i32)
    } else {
        None
    }
}

fn read_nonzero(key: &Key, name: &[u16]) -> ValueRead {
    let mut inline = [0u8; 8];
    let mut heap = None;
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = inline.len() as u32;
    let mut status = unsafe {
        RegQueryValueExW(
            key.0,
            PCWSTR(name.as_ptr()),
            None,
            Some(&mut kind),
            Some(inline.as_mut_ptr()),
            Some(&mut bytes),
        )
    };
    if status == ERROR_FILE_NOT_FOUND {
        return ValueRead::Absent;
    }
    if status == ERROR_MORE_DATA {
        let needed = bytes as usize;
        if needed == 0 || needed > MAX_VALUE_BYTES {
            return if matches!(kind.0, 1 | 2) {
                ValueRead::PresentOther
            } else {
                ValueRead::Error
            };
        }
        let heap_buf = heap.insert(vec![0u8; needed]);
        bytes = needed as u32;
        status = unsafe {
            RegQueryValueExW(
                key.0,
                PCWSTR(name.as_ptr()),
                None,
                Some(&mut kind),
                Some(heap_buf.as_mut_ptr()),
                Some(&mut bytes),
            )
        };
    }
    if status == ERROR_FILE_NOT_FOUND {
        return ValueRead::Absent;
    }
    if status != ERROR_SUCCESS {
        return ValueRead::Error;
    }
    let data = heap.as_deref().unwrap_or(&inline[..]);
    let taken = (bytes as usize).min(data.len());
    let data = &data[..taken];
    match kind.0 {
        4 if data.len() == 4 => {
            ValueRead::Present(u32::from_le_bytes(data.try_into().unwrap_or([0; 4])) != 0)
        }
        11 if data.len() == 8 => {
            let value = i64::from_le_bytes(data.try_into().unwrap_or([0; 8]));
            if !(i32::MIN as i64..=i32::MAX as i64).contains(&value) {
                ValueRead::PresentOther
            } else {
                ValueRead::Present(value != 0)
            }
        }
        1 | 2 if data.len().is_multiple_of(2) => {
            let mut units: Vec<u16> = data
                .as_chunks::<2>()
                .0
                .iter()
                .map(|pair| u16::from_le_bytes(*pair))
                .collect();
            if units.last() == Some(&0) {
                units.pop();
            }
            parse_i32_units(&units)
                .map(|value| ValueRead::Present(value != 0))
                .unwrap_or(ValueRead::PresentOther)
        }
        4 | 11 => ValueRead::Error,
        _ => ValueRead::PresentOther,
    }
}

pub(crate) fn counts() -> Option<(u32, u32)> {
    let mut total = 0u32;
    let mut enabled = 0u32;
    for root in ROOTS {
        let root_path = wide_small::<128>(root)?;
        let root_key = match open(HKEY_LOCAL_MACHINE, &root_path) {
            Ok(key) => key,
            Err(error) if error == ERROR_FILE_NOT_FOUND || error == ERROR_PATH_NOT_FOUND => {
                continue
            }
            Err(_) => return None,
        };
        enum_subkeys(root_key.0, |a| {
            let a_key = match open(root_key.0, a) {
                Ok(key) => key,
                Err(error) if error == ERROR_FILE_NOT_FOUND || error == ERROR_PATH_NOT_FOUND => {
                    return Some(());
                }
                Err(_) => return None,
            };
            enum_subkeys(a_key.0, |b| {
                let mut path = [0u16; 600];
                let count = b.len().saturating_sub(1);
                if count + SUFFIX.len() > path.len() {
                    return None;
                }
                path[..count].copy_from_slice(&b[..count]);
                path[count..count + SUFFIX.len()].copy_from_slice(SUFFIX);
                let dp = match open(a_key.0, &path[..count + SUFFIX.len()]) {
                    Ok(key) => key,
                    Err(_) => return Some(()),
                };
                let mut has_any = false;
                let mut any_enabled = false;
                for value_name in VALUE_NAMES {
                    let name = wide_small::<64>(value_name)?;
                    match read_nonzero(&dp, &name) {
                        ValueRead::Absent => {}
                        ValueRead::Present(false) => has_any = true,
                        ValueRead::Present(true) => {
                            has_any = true;
                            any_enabled = true;
                        }
                        ValueRead::PresentOther => has_any = true,
                        ValueRead::Error => return Some(()),
                    }
                }
                if has_any {
                    total += 1;
                    if any_enabled {
                        enabled += 1;
                    }
                }
                Some(())
            })
        })?;
    }
    Some((total, enabled))
}
