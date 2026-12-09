//! USB, USBSTOR and HID device power saving: what Windows has enabled and how to
//! switch it off.
//!
//! Split along its seams: the value-name and root tables plus the shared
//! registry primitives stay here, the read-only scan and its counters live in
//! `read`, the disable walk and its registry-tree seam in `disable`, the FFI
//! entry point in `exports` and the unit tests in `tests`. Every export and its
//! ABI stays unchanged.

mod disable;
mod exports;
mod read;
#[cfg(test)]
mod tests;

use windows::core::PCWSTR;
use windows::Win32::Foundation::{ERROR_SUCCESS, WIN32_ERROR};
use windows::Win32::System::Registry::{
    RegCloseKey, RegOpenKeyExW, HKEY, KEY_READ, KEY_WOW64_64KEY, REG_SAM_FLAGS,
};

pub(crate) use read::counts;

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
