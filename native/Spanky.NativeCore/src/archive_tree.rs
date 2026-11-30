use windows::Win32::Foundation::{ERROR_FILE_NOT_FOUND, ERROR_NO_MORE_FILES};
use windows::Win32::Storage::FileSystem::{
    FindClose, FindFirstFileW, FindNextFileW, GetFileAttributesW, FILE_ATTRIBUTE_DIRECTORY,
    FILE_ATTRIBUTE_REPARSE_POINT, INVALID_FILE_ATTRIBUTES, WIN32_FIND_DATAW,
};

use crate::dir_walk::{
    as_pcwstr, encode, entry_name, is_dot_entry, join, pattern_for, MAX_DEPTH, SEPARATOR,
};

const MAX_ENTRIES: u32 = 30_000;
const MAX_TOTAL_BYTES: u64 = 12 * 1024 * 1024 * 1024;

pub const VALID: i32 = 0;
pub const ROOT_REPARSE: i32 = 1;
pub const DIRECTORY_REJECTED: i32 = 2;
pub const FILE_REJECTED: i32 = 3;
pub const TOO_MANY_ENTRIES: i32 = 4;
pub const TOTAL_TOO_LARGE: i32 = 5;

fn win32_code(error: &windows::core::Error) -> u32 {
    let raw = error.code().0 as u32;
    if raw & 0xFFFF_0000 == 0x8007_0000 {
        raw & 0x0000_FFFF
    } else {
        raw
    }
}

fn attributes(path: &str) -> Option<u32> {
    let value = unsafe { GetFileAttributesW(as_pcwstr(&encode(path))) };
    if value == INVALID_FILE_ATTRIBUTES {
        None
    } else {
        Some(value)
    }
}

fn scan_directory<F>(dir: &str, directories_only: bool, mut visit: F) -> Result<Option<i32>, ()>
where
    F: FnMut(String, u32, u64) -> Option<i32>,
{
    let mut find = WIN32_FIND_DATAW::default();
    let handle = match unsafe { FindFirstFileW(as_pcwstr(&encode(&pattern_for(dir))), &mut find) } {
        Ok(handle) => handle,
        Err(error)
            if {
                let code = win32_code(&error);
                code == ERROR_FILE_NOT_FOUND.0 || code == ERROR_NO_MORE_FILES.0
            } =>
        {
            return match attributes(dir) {
                Some(flags)
                    if flags & FILE_ATTRIBUTE_DIRECTORY.0 != 0
                        && flags & FILE_ATTRIBUTE_REPARSE_POINT.0 == 0 =>
                {
                    Ok(None)
                }
                _ => Err(()),
            };
        }
        Err(_) => return Err(()),
    };

    loop {
        if !is_dot_entry(&find.cFileName) {
            let flags = find.dwFileAttributes;
            let is_directory = flags & FILE_ATTRIBUTE_DIRECTORY.0 != 0;
            if is_directory == directories_only {
                let size = (u64::from(find.nFileSizeHigh) << 32) | u64::from(find.nFileSizeLow);
                if let Some(verdict) = visit(join(dir, &entry_name(&find.cFileName)), flags, size) {
                    let _ = unsafe { FindClose(handle) };
                    return Ok(Some(verdict));
                }
            }
        }
        match unsafe { FindNextFileW(handle, &mut find) } {
            Ok(()) => {}
            Err(error) if win32_code(&error) == ERROR_NO_MORE_FILES.0 => break,
            Err(_) => {
                let _ = unsafe { FindClose(handle) };
                return Err(());
            }
        }
    }
    let _ = unsafe { FindClose(handle) };
    Ok(None)
}

pub fn validate(root: &str) -> Option<i32> {
    let flags = attributes(root)?;
    if flags & FILE_ATTRIBUTE_REPARSE_POINT.0 != 0 {
        return Some(ROOT_REPARSE);
    }
    if flags & FILE_ATTRIBUTE_DIRECTORY.0 == 0 {
        return None;
    }

    let root_prefix = format!("{}{}", root.trim_end_matches(SEPARATOR), SEPARATOR);
    let mut pending = vec![(root.to_owned(), 0usize)];
    let mut count = 0u32;
    let mut total = 0u64;
    while let Some((current, depth)) = pending.pop() {
        if depth >= MAX_DEPTH {
            return None;
        }
        match attributes(&current)? {
            flags if flags & FILE_ATTRIBUTE_REPARSE_POINT.0 != 0 => {
                return Some(ROOT_REPARSE);
            }
            flags if flags & FILE_ATTRIBUTE_DIRECTORY.0 == 0 => return None,
            _ => {}
        }

        if let Some(verdict) = scan_directory(&current, true, |path, flags, _| {
            if !path.starts_with(&root_prefix) || flags & FILE_ATTRIBUTE_REPARSE_POINT.0 != 0 {
                return Some(DIRECTORY_REJECTED);
            }
            count = match count.checked_add(1) {
                Some(value) => value,
                None => return Some(TOO_MANY_ENTRIES),
            };
            if count > MAX_ENTRIES {
                return Some(TOO_MANY_ENTRIES);
            }
            pending.push((path, depth + 1));
            None
        })
        .ok()?
        {
            return Some(verdict);
        }

        if let Some(verdict) = scan_directory(&current, false, |path, flags, size| {
            if !path.starts_with(&root_prefix) || flags & FILE_ATTRIBUTE_REPARSE_POINT.0 != 0 {
                return Some(FILE_REJECTED);
            }
            count = match count.checked_add(1) {
                Some(value) => value,
                None => return Some(TOO_MANY_ENTRIES),
            };
            if count > MAX_ENTRIES {
                return Some(TOO_MANY_ENTRIES);
            }
            total = match total.checked_add(size) {
                Some(value) => value,
                None => return Some(TOTAL_TOO_LARGE),
            };
            if total > MAX_TOTAL_BYTES {
                return Some(TOTAL_TOO_LARGE);
            }
            None
        })
        .ok()?
        {
            return Some(verdict);
        }
    }

    Some(VALID)
}
