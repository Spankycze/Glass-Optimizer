//! Native validation for Worker IPC output paths and root directory safety.
//!
//! Enforces the same security invariants as `WorkerIpcSecurity.cs`:
//! - Output path must resolve to a direct child of the IPC root directory.
//! - Filename must be a 32-hex-digit GUID ("N" format) followed by `.json` (case-insensitive).
//! - IPC root directory must not be a reparse point (junction or symlink).
//! - Output path must not already exist as a file or directory (no-clobber guard).

use std::panic::{catch_unwind, AssertUnwindSafe};


use windows::core::PCWSTR;

use windows::Win32::Foundation::{GetLastError, ERROR_FILE_NOT_FOUND, ERROR_PATH_NOT_FOUND};

use windows::Win32::Storage::FileSystem::{
    GetFileAttributesW, GetFullPathNameW, FILE_ATTRIBUTE_DIRECTORY, FILE_ATTRIBUTE_REPARSE_POINT,
    INVALID_FILE_ATTRIBUTES,
};


use crate::read_bounded_utf16_units;


const MAX_PATH_UNITS: usize = 32_767;

const BACKSLASH: u16 = b'\\' as u16;

const COLON: u16 = b':' as u16;

/// Validation status returned by [`spanky_worker_ipc_validate_output_path`].
pub const IPC_PATH_VALID: i32 = 0;

pub const IPC_PATH_INVALID_SHAPE: i32 = 1;

pub const IPC_PATH_ROOT_REPARSE_POINT: i32 = 2;

pub const IPC_PATH_ALREADY_EXISTS: i32 = 3;

pub const IPC_PATH_NO_VERDICT: i32 = -1;

/// Root safety status returned by [`spanky_worker_ipc_check_safe_root`].
pub const IPC_ROOT_SAFE: i32 = 0;

pub const IPC_ROOT_REPARSE_POINT: i32 = 1;

mod part1;
mod part2;

#[allow(unused_imports)]
pub(crate) use part1::{
    equal_path_ordinal_ignore_case, is_generated_guid_json_name, split_parent_and_file_name,
    trim_ending_directory_separator,
};
#[allow(unused_imports)]
pub use part2::{spanky_worker_ipc_check_safe_root, spanky_worker_ipc_validate_output_path};
#[cfg(test)]
mod tests;
