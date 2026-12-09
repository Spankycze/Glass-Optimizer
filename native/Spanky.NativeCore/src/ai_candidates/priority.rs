//! Search/indexer priority targets and trusted install-path recognition.

use super::text::{ascii_equal, ordinal_equal, text};
use super::MAX_NAME;

pub(super) fn priority_search_ui(name: &[u16]) -> bool {
    [
        b"SearchHost".as_slice(),
        b"SearchApp",
        b"SearchUI",
        b"StartMenuExperienceHost",
    ]
    .iter()
    .any(|expected| ascii_equal(name, expected))
}

pub(super) fn priority_indexer(name: &[u16]) -> bool {
    [
        b"SearchIndexer".as_slice(),
        b"SearchProtocolHost",
        b"SearchFilterHost",
    ]
    .iter()
    .any(|expected| ascii_equal(name, expected))
}

pub(super) unsafe fn priority_text<'a>(name: *const u16, length: u32) -> Option<&'a [u16]> {
    if length == 0 {
        Some(&[])
    } else {
        text(name, length, MAX_NAME)
    }
}

fn priority_path_matches(path: &[u16], root: &[u16], suffix: &[u8]) -> bool {
    if root.is_empty() {
        return false;
    }
    let separator = !matches!(root.last(), Some(0x2f | 0x5c));
    let offset = root.len() + usize::from(separator);
    path.len() == offset + suffix.len()
        && ordinal_equal(&path[..root.len()], root)
        && (!separator || path[root.len()] == 0x5c)
        && ascii_equal(&path[offset..], suffix)
}
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_priority_trusted_path(
    name: *const u16,
    name_len: u32,
    path: *const u16,
    path_len: u32,
    windows: *const u16,
    windows_len: u32,
    program_files: *const u16,
    program_files_len: u32,
    program_files_x86: *const u16,
    program_files_x86_len: u32,
    local: *const u16,
    local_len: u32,
) -> i32 {
    let (
        Some(name),
        Some(path),
        Some(windows),
        Some(program_files),
        Some(program_files_x86),
        Some(local),
    ) = (
        priority_text(name, name_len),
        priority_text(path, path_len),
        priority_text(windows, windows_len),
        priority_text(program_files, program_files_len),
        priority_text(program_files_x86, program_files_x86_len),
        priority_text(local, local_len),
    )
    else {
        return -1;
    };
    for (process, executable) in [
        (
            b"SearchIndexer".as_slice(),
            b"System32\\SearchIndexer.exe".as_slice(),
        ),
        (b"SearchProtocolHost", b"System32\\SearchProtocolHost.exe"),
        (b"SearchFilterHost", b"System32\\SearchFilterHost.exe"),
    ] {
        if ascii_equal(name, process) {
            return i32::from(priority_path_matches(path, windows, executable));
        }
    }
    let (suffix, local_suffix): (&[u8], &[u8]) = if ascii_equal(name, b"qbittorrent") {
        (b"qBittorrent\\qbittorrent.exe", b"")
    } else if ascii_equal(name, b"OneDrive") {
        (
            b"Microsoft OneDrive\\OneDrive.exe",
            b"Microsoft\\OneDrive\\OneDrive.exe",
        )
    } else if ascii_equal(name, b"Dropbox") {
        (
            b"Dropbox\\Client\\Dropbox.exe",
            b"Dropbox\\Client\\Dropbox.exe",
        )
    } else {
        return 0;
    };
    i32::from(
        priority_path_matches(path, program_files, suffix)
            || priority_path_matches(path, program_files_x86, suffix)
            || (!local_suffix.is_empty() && priority_path_matches(path, local, local_suffix)),
    )
}
