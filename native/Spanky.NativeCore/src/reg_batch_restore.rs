//! Read-only batch registry value queries (`RegistryBatchScope`) and pure
//! missing-value restore planning (`RegistryBackupStore.RestoreOriginalKey`).

use std::ffi::c_void;

use std::panic::catch_unwind;


use windows::core::PCWSTR;

use windows::Win32::Foundation::{
    ERROR_FILE_NOT_FOUND, ERROR_MORE_DATA, ERROR_PATH_NOT_FOUND, ERROR_SUCCESS, WIN32_ERROR,
};

use windows::Win32::System::Registry::{
    RegCloseKey, RegOpenKeyExW, RegQueryValueExW, HKEY, HKEY_CLASSES_ROOT, HKEY_CURRENT_CONFIG,
    HKEY_CURRENT_USER, HKEY_LOCAL_MACHINE, HKEY_PERFORMANCE_DATA, HKEY_USERS, KEY_READ,
    KEY_WOW64_64KEY, REG_DWORD, REG_SZ, REG_VALUE_TYPE,
};


const MAX_SUBKEY_UNITS: usize = 32_767;

const MAX_VALUE_NAME_UNITS: usize = 16_383;

const INITIAL_STRING_UNITS: usize = 256;

const MAX_STRING_UNITS: usize = 1_048_576;

pub const RC_ERROR: i32 = -1;

pub const RC_ABSENT_OR_MISMATCH: i32 = 0;

pub const RC_PRESENT: i32 = 1;

pub const RC_BUFFER_TOO_SMALL: i32 = 2;

pub const ACTION_ALREADY_RESTORED: i32 = 0;

pub const ACTION_REMOVE_ONLY_VALUE: i32 = 1;

pub const ACTION_REMOVE_OWNED_LEAF: i32 = 2;

pub const ACTION_REFUSE: i32 = 3;

pub const MATCH_NULL: i32 = -1;

pub const MATCH_FALSE: i32 = 0;

pub const MATCH_TRUE: i32 = 1;

pub const MATCH_INVALID: i32 = -2;

struct OwnedHkey(HKEY);

mod part1;
mod part2;

#[cfg(test)]
mod tests;
