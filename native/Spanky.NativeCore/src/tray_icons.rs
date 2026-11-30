use windows::core::{PCWSTR, PWSTR};
use windows::Win32::Foundation::{
    ERROR_FILE_NOT_FOUND, ERROR_NO_MORE_ITEMS, ERROR_PATH_NOT_FOUND, ERROR_SUCCESS,
};
use windows::Win32::System::Registry::{
    RegCloseKey, RegEnumKeyExW, RegOpenKeyExW, RegQueryValueExW, HKEY, HKEY_CURRENT_USER, KEY_READ,
    REG_DWORD, REG_VALUE_TYPE,
};

const ROOT: PCWSTR = windows::core::w!(r"Control Panel\NotifyIconSettings");
const VALUE: PCWSTR = windows::core::w!("IsPromoted");
const MAX_ICON_KEYS: u32 = 4096;

struct Key(HKEY);

impl Drop for Key {
    fn drop(&mut self) {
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
    let status = unsafe { RegOpenKeyExW(parent, path, Some(0), KEY_READ, &mut handle) };
    if status == ERROR_SUCCESS {
        Ok(Key(handle))
    } else {
        Err(status.0)
    }
}

fn is_promoted(key: &Key) -> Option<bool> {
    let mut value = 0u32;
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = std::mem::size_of_val(&value) as u32;
    let status = unsafe {
        RegQueryValueExW(
            key.0,
            VALUE,
            None,
            Some(&mut kind),
            Some((&mut value as *mut u32).cast::<u8>()),
            Some(&mut bytes),
        )
    };
    match status {
        ERROR_FILE_NOT_FOUND => Some(false),
        ERROR_SUCCESS if kind.0 == REG_DWORD.0 && bytes as usize == std::mem::size_of::<u32>() => {
            Some(value == 1)
        }
        _ => None,
    }
}

pub(crate) fn all_promoted(cancel: *const i32) -> Option<bool> {
    if cancelled(cancel) {
        return None;
    }
    let root = match open(HKEY_CURRENT_USER, ROOT) {
        Ok(key) => key,
        Err(status) if status == ERROR_FILE_NOT_FOUND.0 || status == ERROR_PATH_NOT_FOUND.0 => {
            return Some(false);
        }
        Err(_) => return None,
    };

    let mut name = [0u16; 256];
    let mut index = 0u32;
    loop {
        if cancelled(cancel) {
            return None;
        }
        let mut units = name.len() as u32;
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
        if status == ERROR_NO_MORE_ITEMS {
            return Some(true);
        }
        if status != ERROR_SUCCESS || units == 0 || units as usize >= name.len() {
            return None;
        }
        let child = match open(root.0, PCWSTR(name.as_ptr())) {
            Ok(key) => key,
            Err(_) => return Some(false),
        };
        if !is_promoted(&child)? {
            return Some(false);
        }
        index += 1;
        if index >= MAX_ICON_KEYS {
            return None;
        }
    }
}
