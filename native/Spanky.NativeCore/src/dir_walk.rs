//! Recursive directory usage walk through `kernel32` find APIs.
//!
//! The managed size scan enumerates a tree and then pays two more metadata
//! round trips per file — a reparse check and a length stat — even though the
//! directory record handed back by `FindNextFileW` already carries attributes
//! and the 64-bit size. This module answers the aggregate in a single
//! enumeration pass, which also avoids materialising every path in the tree.
//!
//! Only totals are reported. The callers that delete files still need the path
//! list and keep their own traversal, so this stays a read-only helper.

use windows::Win32::Storage::FileSystem::{
    FindClose, FindFirstFileW, FindNextFileW, GetFileAttributesW, FILE_ATTRIBUTE_DIRECTORY,
    FILE_ATTRIBUTE_REPARSE_POINT, INVALID_FILE_ATTRIBUTES, WIN32_FIND_DATAW,
};

/// Width of `WIN32_FIND_DATAW::cFileName`.
const FIND_NAME_UNITS: usize = 260;

/// Depth at which the walk stops descending and reports itself limited, so the
/// caller can fall back instead of accepting an undercount.
pub(crate) const MAX_DEPTH: usize = 128;

/// Native path separator, spelled numerically so this file has no escaped literal.
pub const SEPARATOR: char = '\u{5c}';

/// Extended-length prefix: disables path parsing, which is what lets the walk
/// survive the deep cache trees that a `MAX_PATH` build truncates.
pub const EXTENDED_PREFIX: &str = "\\\\?\\";

/// Aggregate totals for one rooted, reparse-safe recursive walk.
pub struct Usage {
    pub files: u64,
    pub bytes: u64,
    pub dirs: u64,
    pub reparse: u64,
    pub errors: u64,
    pub depth_limited: u64,
}

/// Builds the wildcard pattern for one directory.
pub(crate) fn pattern_for(dir: &str) -> String {
    if dir.starts_with(EXTENDED_PREFIX) {
        format!("{dir}{SEPARATOR}*")
    } else {
        format!("{EXTENDED_PREFIX}{dir}{SEPARATOR}*")
    }
}

/// Appends one entry without doubling a trailing separator.
pub(crate) fn join(dir: &str, name: &str) -> String {
    if dir.ends_with(SEPARATOR) {
        format!("{dir}{name}")
    } else {
        format!("{dir}{SEPARATOR}{name}")
    }
}

/// Reads a NUL-terminated UTF-16 entry name out of the find buffer.
pub(crate) fn entry_name(raw: &[u16; FIND_NAME_UNITS]) -> String {
    let end = raw.iter().position(|c| *c == 0).unwrap_or(raw.len());
    String::from_utf16_lossy(&raw[..end])
}

/// Tells the `.` and `..` records apart without materialising their name.
///
/// Files dominate a recursive scan and their names never leave the loop, so
/// only directories are worth a `String`; the dot records are the two cases
/// where even that allocation would be wasted.
pub(crate) fn is_dot_entry(raw: &[u16; FIND_NAME_UNITS]) -> bool {
    let mut len = 0usize;
    while len < raw.len() && raw[len] != 0 {
        len += 1;
    }
    let dot = u16::from(b'.');
    (len == 1 && raw[0] == dot) || (len == 2 && raw[0] == dot && raw[1] == dot)
}

/// Borrows a NUL-terminated UTF-16 buffer as a `PCWSTR`.
pub(crate) fn as_pcwstr(units: &[u16]) -> windows::core::PCWSTR {
    windows::core::PCWSTR(units.as_ptr())
}

/// Encodes a path with its terminating NUL for a Win32 wide call.
pub(crate) fn encode(path: &str) -> Vec<u16> {
    path.encode_utf16().chain(std::iter::once(0)).collect()
}

/// Walks `root` without following reparse points. `None` means the root itself
/// could not be inspected, so the caller must keep its own answer.
///
/// `cancel` is polled once per directory; a nonzero value aborts the walk.
pub fn walk(root: &str, cancel: *const i32) -> Option<Usage> {
    let mut usage = Usage {
        files: 0,
        bytes: 0,
        dirs: 0,
        reparse: 0,
        errors: 0,
        depth_limited: 0,
    };
    let attrs = unsafe { GetFileAttributesW(as_pcwstr(&encode(root))) };
    if attrs == INVALID_FILE_ATTRIBUTES {
        return None;
    }
    if attrs & FILE_ATTRIBUTE_REPARSE_POINT.0 != 0 {
        return Some(usage);
    }
    if attrs & FILE_ATTRIBUTE_DIRECTORY.0 == 0 {
        usage.files = 1;
        return Some(usage);
    }

    let mut find = WIN32_FIND_DATAW::default();
    let mut stack: Vec<(String, usize)> = vec![(root.to_owned(), 0)];
    while let Some((dir, depth)) = stack.pop() {
        if !cancel.is_null() && unsafe { std::ptr::read_volatile(cancel) } != 0 {
            return None;
        }
        if depth >= MAX_DEPTH {
            usage.depth_limited += 1;
            continue;
        }
        let pattern = encode(&pattern_for(&dir));
        let Ok(handle) = (unsafe { FindFirstFileW(as_pcwstr(&pattern), &mut find) }) else {
            usage.errors += 1;
            continue;
        };
        let mut first = true;
        loop {
            if first {
                first = false;
            } else if !is_dot_entry(&find.cFileName) {
                let flags = find.dwFileAttributes;
                if flags & FILE_ATTRIBUTE_REPARSE_POINT.0 != 0 {
                    usage.reparse += 1;
                } else if flags & FILE_ATTRIBUTE_DIRECTORY.0 != 0 {
                    usage.dirs += 1;
                    stack.push((join(&dir, &entry_name(&find.cFileName)), depth + 1));
                } else {
                    usage.files += 1;
                    usage.bytes +=
                        (u64::from(find.nFileSizeHigh) << 32) | u64::from(find.nFileSizeLow);
                }
            }
            if unsafe { FindNextFileW(handle, &mut find) }.is_err() {
                break;
            }
        }
        let _ = unsafe { FindClose(handle) };
    }
    Some(usage)
}
