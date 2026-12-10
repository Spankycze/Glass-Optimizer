//! Durable atomic file writes and replacements for `AtomicFileService`.
//!
//! Creates a unique sidecar in the destination directory with `CREATE_NEW`,
//! writes all bytes, commits them to stable storage with `FlushFileBuffers`,
//! closes the handle, and atomically swaps via `ReplaceFileW` / `MoveFileExW`
//! with bounded retries for transient sharing locks.

use std::panic::catch_unwind;

use std::path::Path;

use std::sync::atomic::{AtomicU64, Ordering};

use std::thread;

use std::time::{Duration, SystemTime, UNIX_EPOCH};


use windows::core::PCWSTR;

use windows::Win32::Foundation::{
    CloseHandle, GetLastError, ERROR_ACCESS_DENIED, ERROR_ALREADY_EXISTS, ERROR_FILE_EXISTS,
    ERROR_FILE_NOT_FOUND, ERROR_INVALID_FUNCTION, ERROR_LOCK_VIOLATION, ERROR_NOT_SUPPORTED,
    ERROR_PATH_NOT_FOUND, ERROR_SHARING_VIOLATION, ERROR_UNABLE_TO_MOVE_REPLACEMENT,
    ERROR_UNABLE_TO_MOVE_REPLACEMENT_2, FILETIME, GENERIC_WRITE, HANDLE, INVALID_HANDLE_VALUE,
    WIN32_ERROR,
};

use windows::Win32::Storage::FileSystem::{
    CreateFileW, DeleteFileW, FindClose, FindFirstFileW, FindNextFileW, FlushFileBuffers,
    GetFileAttributesW, MoveFileExW, ReplaceFileW, WriteFile, CREATE_NEW, FILE_ATTRIBUTE_DIRECTORY,
    FILE_ATTRIBUTE_NORMAL, FILE_SHARE_NONE, INVALID_FILE_ATTRIBUTES, MOVEFILE_REPLACE_EXISTING,
    MOVE_FILE_FLAGS, REPLACEFILE_IGNORE_MERGE_ERRORS, WIN32_FIND_DATAW,
};


const MAX_PATH_UNITS: usize = 32_767;

const STALE_TEMP_AGE_SECS: u64 = 10 * 60;

const WINDOWS_TO_UNIX_EPOCH_SECS: u64 = 11_644_473_600;

const WRITE_CHUNK_BYTES: usize = 1024 * 1024;

const MAX_UNIQUE_ATTEMPTS: usize = 8;

const REPLACE_ATTEMPTS: u32 = 4;

pub const RC_OK: i32 = 0;

pub const RC_INVALID_OR_INTERNAL: i32 = -1;

pub const RC_ALREADY_EXISTS: i32 = -2;

static TEMP_COUNTER: AtomicU64 = AtomicU64::new(1);

struct OwnedHandle(HANDLE);

struct OwnedFindHandle(HANDLE);

struct TempFileGuard {
    wide_path: Vec<u16>,
    armed: bool,
}

mod part1;
mod part2;

#[cfg(test)]
mod tests;
