use windows::Win32::Foundation::{ERROR_FILE_NOT_FOUND, ERROR_NO_MORE_FILES};
use windows::Win32::Storage::FileSystem::{
    FindClose, FindFirstFileW, FindNextFileW, GetFileAttributesW, FILE_ATTRIBUTE_DIRECTORY,
    FILE_ATTRIBUTE_REPARSE_POINT, INVALID_FILE_ATTRIBUTES, WIN32_FIND_DATAW,
};

use crate::dir_walk::{
    as_pcwstr, encode, entry_name, is_dot_entry, join, pattern_for, MAX_DEPTH, SEPARATOR,
};
use crate::event_log::win32_code;

const MAX_ENTRIES: u32 = 30_000;
const MAX_TOTAL_BYTES: u64 = 12 * 1024 * 1024 * 1024;

pub const VALID: i32 = 0;
pub const ROOT_REPARSE: i32 = 1;
pub const DIRECTORY_REJECTED: i32 = 2;
pub const FILE_REJECTED: i32 = 3;
pub const TOO_MANY_ENTRIES: i32 = 4;
pub const TOTAL_TOO_LARGE: i32 = 5;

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
    match directory_state(root) {
        DirectoryState::Readable => {}
        DirectoryState::Verdict(verdict) => return Some(verdict),
        DirectoryState::Unreadable => return None,
    }

    let root_prefix = format!("{}{}", root.trim_end_matches(SEPARATOR), SEPARATOR);
    let mut pending = vec![(root.to_owned(), 0usize)];
    let mut tally = Tally::default();
    while let Some((current, depth)) = pending.pop() {
        if depth >= MAX_DEPTH {
            return None;
        }
        match directory_state(&current) {
            DirectoryState::Readable => {}
            DirectoryState::Verdict(verdict) => return Some(verdict),
            DirectoryState::Unreadable => return None,
        }
        if let Some(verdict) =
            scan_subdirectories(&current, depth, &root_prefix, &mut pending, &mut tally).ok()?
        {
            return Some(verdict);
        }
        if let Some(verdict) = scan_files(&current, &root_prefix, &mut tally).ok()? {
            return Some(verdict);
        }
    }

    Some(VALID)
}

/// What one directory is, before the walk reads it.
enum DirectoryState {
    Readable,
    /// The walk stops with this verdict.
    Verdict(i32),
    /// The walk cannot continue and answers `None`.
    Unreadable,
}

/// Classifies a directory the same way for the root and for every directory the
/// walk reaches: a reparse point is a verdict, a path that is not a readable
/// directory ends the walk.
fn directory_state(path: &str) -> DirectoryState {
    let Some(flags) = attributes(path) else {
        return DirectoryState::Unreadable;
    };
    if flags & FILE_ATTRIBUTE_REPARSE_POINT.0 != 0 {
        return DirectoryState::Verdict(ROOT_REPARSE);
    }
    if flags & FILE_ATTRIBUTE_DIRECTORY.0 == 0 {
        return DirectoryState::Unreadable;
    }
    DirectoryState::Readable
}

/// The entry count and byte total the walk carries across directories.
#[derive(Default)]
struct Tally {
    entries: u32,
    total_bytes: u64,
}

impl Tally {
    /// Counts one entry; a verdict means the batch is already too large.
    fn add_entry(&mut self) -> Option<i32> {
        self.entries = match self.entries.checked_add(1) {
            Some(value) => value,
            None => return Some(TOO_MANY_ENTRIES),
        };
        if self.entries > MAX_ENTRIES {
            return Some(TOO_MANY_ENTRIES);
        }
        None
    }

    /// Adds one file's size; a verdict means the batch is already too large.
    fn add_bytes(&mut self, size: u64) -> Option<i32> {
        self.total_bytes = match self.total_bytes.checked_add(size) {
            Some(value) => value,
            None => return Some(TOTAL_TOO_LARGE),
        };
        if self.total_bytes > MAX_TOTAL_BYTES {
            return Some(TOTAL_TOO_LARGE);
        }
        None
    }
}

/// Queues the child directories of one directory, refusing a path that left the
/// root or a reparse point.
fn scan_subdirectories(
    dir: &str,
    depth: usize,
    root_prefix: &str,
    pending: &mut Vec<(String, usize)>,
    tally: &mut Tally,
) -> Result<Option<i32>, ()> {
    scan_directory(dir, true, |path, flags, _| {
        if !path.starts_with(root_prefix) || flags & FILE_ATTRIBUTE_REPARSE_POINT.0 != 0 {
            return Some(DIRECTORY_REJECTED);
        }
        if let Some(verdict) = tally.add_entry() {
            return Some(verdict);
        }
        pending.push((path, depth + 1));
        None
    })
}

/// Counts the files of one directory, refusing a path that left the root, a
/// reparse point, or a total the caller could not stage.
fn scan_files(dir: &str, root_prefix: &str, tally: &mut Tally) -> Result<Option<i32>, ()> {
    scan_directory(dir, false, |path, flags, size| {
        if !path.starts_with(root_prefix) || flags & FILE_ATTRIBUTE_REPARSE_POINT.0 != 0 {
            return Some(FILE_REJECTED);
        }
        if let Some(verdict) = tally.add_entry() {
            return Some(verdict);
        }
        tally.add_bytes(size)
    })
}

#[cfg(test)]
mod tests;
