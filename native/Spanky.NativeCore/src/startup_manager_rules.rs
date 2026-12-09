use std::collections::{HashMap, HashSet};

use crate::{bounded_utf16_or_empty, read_bounded_utf16_units};

const MAX_NAME_UNITS: usize = 1024;
const MAX_PATH_UNITS: usize = 4096;
const MAX_COMMAND_UNITS: usize = 16_384;
const MAX_SOURCE_KIND_UNITS: usize = 64;
const MAX_DELTA_BYTES: usize = 4 * 1024 * 1024;
const MAX_TARGET_NAMES_BYTES: usize = 1024 * 1024;

/// 12 hours in 100-nanosecond .NET `DateTime`/`TimeSpan` ticks.
const DELTA_BASELINE_REFRESH_TICKS: i64 = 12 * 3600 * 10_000_000;

const RUN_PATH: &str = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";
const RUN_ONCE_PATH: &str = "Software\\Microsoft\\Windows\\CurrentVersion\\RunOnce";

pub const SOURCE_KIND_UNKNOWN: i32 = 0;
pub const SOURCE_KIND_REGISTRY: i32 = 1;
pub const SOURCE_KIND_STARTUP_FOLDER: i32 = 2;
pub const SOURCE_KIND_SCHEDULED_TASK: i32 = 3;

pub const HIVE_CURRENT_USER: i32 = 1;
pub const HIVE_LOCAL_MACHINE: i32 = 2;

pub const VIEW_REGISTRY_32: i32 = 32;
pub const VIEW_REGISTRY_64: i32 = 64;

/// Matches `Microsoft.Win32.RegistryValueKind.String` (`REG_SZ`).
pub const REG_KIND_STRING: i32 = 1;
/// Matches `Microsoft.Win32.RegistryValueKind.ExpandString` (`REG_EXPAND_SZ`).
pub const REG_KIND_EXPAND_STRING: i32 = 2;

#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct StartupDeltaNative {
    pub added: i32,
    pub removed: i32,
    pub changed: i32,
}

mod delta;
mod exports;
mod rules;

pub(crate) use delta::{compute_delta, should_persist_delta_baseline};
pub(crate) use rules::{
    check_target_vacancy, classify_source_kind, is_admissible_registry_move, is_legacy_desktop_ini,
    is_movable_reg_value_kind, is_protected_task_delete_path, requires_elevation,
    validate_folder_source,
};

#[cfg(test)]
mod tests;
