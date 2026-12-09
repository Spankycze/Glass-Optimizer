use std::panic::{catch_unwind, AssertUnwindSafe};

use windows::core::{PCWSTR, PWSTR};
use windows::Win32::Foundation::{
    ERROR_ACCESS_DENIED, ERROR_FILE_NOT_FOUND, ERROR_MORE_DATA, ERROR_NO_MORE_ITEMS,
    ERROR_PATH_NOT_FOUND, ERROR_SUCCESS, WIN32_ERROR,
};
use windows::Win32::System::Registry::{
    RegCloseKey, RegEnumKeyExW, RegOpenKeyExW, RegQueryValueExW, RegSetValueExW, HKEY,
    HKEY_LOCAL_MACHINE, KEY_READ, KEY_SET_VALUE, KEY_WOW64_64KEY, REG_DWORD, REG_SAM_FLAGS,
    REG_VALUE_TYPE,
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

pub(crate) struct Key(HKEY);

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

fn open_with_access(parent: HKEY, path: &[u16], access: REG_SAM_FLAGS) -> Result<Key, WIN32_ERROR> {
    let mut key = HKEY::default();
    let status = unsafe { RegOpenKeyExW(parent, PCWSTR(path.as_ptr()), Some(0), access, &mut key) };
    if status == ERROR_SUCCESS {
        Ok(Key(key))
    } else {
        Err(status)
    }
}

fn open(parent: HKEY, path: &[u16]) -> Result<Key, WIN32_ERROR> {
    open_with_access(parent, path, KEY_READ | KEY_WOW64_64KEY)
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

/// Return codes for [`spanky_usb_power_disable_device_power_saving`].
pub const USB_POWER_OK: i32 = 0;

pub const USB_POWER_ACCESS_DENIED: i32 = 1;

pub const USB_POWER_ERROR: i32 = -1;

fn is_not_found(err: WIN32_ERROR) -> bool {
    err == ERROR_FILE_NOT_FOUND || err == ERROR_PATH_NOT_FOUND
}

fn build_device_parameters_path(instance_nul: &[u16]) -> Option<([u16; 600], usize)> {
    let count = instance_nul.len().saturating_sub(1);
    if count == 0 || count + SUFFIX.len() > 600 {
        return None;
    }
    let mut path = [0u16; 600];
    path[..count].copy_from_slice(&instance_nul[..count]);
    path[count..count + SUFFIX.len()].copy_from_slice(SUFFIX);
    Some((path, count + SUFFIX.len()))
}

mod disable;
mod exports;
mod read;
#[cfg(test)]
mod tests;

pub(crate) use read::counts;
