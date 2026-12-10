//! Startup crash-loop failure counter state machine and HKCU mirror
//! for `CrashLoopGuardService`.

use std::panic::catch_unwind;


use windows::core::PCWSTR;

use windows::Win32::Foundation::{
    ERROR_FILE_NOT_FOUND, ERROR_PATH_NOT_FOUND, ERROR_SUCCESS, WIN32_ERROR,
};

use windows::Win32::System::Registry::{
    RegCloseKey, RegCreateKeyExW, RegOpenKeyExW, RegQueryValueExW, RegSetValueExW, HKEY,
    HKEY_CURRENT_USER, KEY_READ, KEY_SET_VALUE, REG_DWORD, REG_OPTION_NON_VOLATILE, REG_QWORD,
    REG_SZ, REG_VALUE_TYPE,
};


const MAX_SUBKEY_UNITS: usize = 512;

const MAX_VERSION_UNITS: usize = 256;

const SAFE_MODE_FAILURE_THRESHOLD: i32 = 3;

pub const RC_ERROR: i32 = -1;

pub const RC_ABSENT: i32 = 0;

pub const RC_PRESENT: i32 = 1;

pub const RC_OK: i32 = 0;

/// Result of evaluating a startup transition against the previous persisted state.
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct CrashLoopEvaluation {
    pub consecutive_failures: i32,
    pub safe_mode: u8,
    pub previous_incomplete: u8,
    pub version_matched: u8,
    pub _reserved: u8,
}

struct OwnedHkey(HKEY);

struct PersistedRegistryState {
    version_units: Vec<u16>,
    consecutive_failures: i32,
    last_start_binary: i64,
    last_complete_binary: i64,
}

mod part1;
mod part2;

#[cfg(test)]
mod tests;
