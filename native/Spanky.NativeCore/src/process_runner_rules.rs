use crate::bounded_utf16_or_empty;


const MAX_PATH_UNITS: usize = 4096;

const MAX_ARGS_UNITS: usize = 32_768;

const MAX_ENV_UNITS: usize = 256;

/// 2 seconds in 100-nanosecond .NET `TimeSpan` ticks.
const SLOW_THRESHOLD_TICKS: i64 = 20_000_000;

/// 15 minutes in 100-nanosecond .NET `TimeSpan` ticks.
const TELEMETRY_SENTINEL_MAX_AGE_TICKS: i64 = 9_000_000_000;

const EXIT_DETAIL_MAX_CHARS: i32 = 1200;

pub const APPEND_ACTION_SKIP: i32 = 0;

pub const APPEND_ACTION_LINE: i32 = 1;

pub const APPEND_ACTION_TRUNCATED: i32 = 2;

pub const EXIT_CLASS_NORMAL: i32 = 0;

pub const EXIT_CLASS_ERROR: i32 = 1;

pub const EXIT_CLASS_SLOW: i32 = 2;

pub const DETAIL_SOURCE_NONE: u8 = 0;

pub const DETAIL_SOURCE_STDOUT: u8 = 1;

pub const DETAIL_SOURCE_STDERR: u8 = 2;

const TRUSTED_WINDOWS_TOOLS: &[&str] = &[
    "powercfg.exe",
    "netsh.exe",
    "pnputil.exe",
    "dism.exe",
    "sfc.exe",
    "schtasks.exe",
    "sc.exe",
    "reg.exe",
    "wevtutil.exe",
    "ipconfig.exe",
    "whoami.exe",
    "taskkill.exe",
    "cmd.exe",
    "powershell.exe",
    "bcdedit.exe",
    "fsutil.exe",
    "cleanmgr.exe",
    "defrag.exe",
];

use crate::write_utf8_buffer;

mod part1;
mod part2;

#[cfg(test)]
mod tests;
