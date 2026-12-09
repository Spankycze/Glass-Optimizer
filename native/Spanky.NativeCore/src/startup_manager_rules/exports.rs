//! FFI exports (ABI 0x000D8E00): classification, delta, admission, elevation, folder
//! admission, task-delete guards and rollback authorisation.

use crate::{bounded_utf16_or_empty, read_bounded_utf16_units};

use super::delta::{compute_delta, should_persist_delta_baseline, StartupDeltaNative};
use super::rules::{
    check_target_vacancy, classify_source_kind, is_admissible_registry_move,
    is_legacy_desktop_ini, is_movable_reg_value_kind, is_protected_task_delete_path,
    requires_elevation, validate_folder_source, MAX_COMMAND_UNITS, MAX_DELTA_BYTES, MAX_NAME_UNITS,
    MAX_PATH_UNITS, MAX_SOURCE_KIND_UNITS, MAX_TARGET_NAMES_BYTES,
};

/// Classifies a startup `SourceKind` string into `0` (Unknown), `1` (Registry),
/// `2` (StartupFolder), `3` (ScheduledTask), or `-1` on invalid pointer.
///
/// # Safety
/// `source_kind` must be null or a valid NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_startup_classify_source_kind(source_kind: *const u16) -> i32 {
    std::panic::catch_unwind(|| {
        let Some(kind) = bounded_utf16_or_empty(source_kind, MAX_SOURCE_KIND_UNITS) else {
            return -1;
        };
        classify_source_kind(&kind)
    })
    .unwrap_or(-1)
}

/// Returns `1` if the startup entry is a legacy Explorer `desktop.ini` item
/// inside `StartupFolder`, `0` otherwise, or `-1` on invalid pointers.
///
/// # Safety
/// `source_kind` and `source_id` must be null or valid NUL-terminated UTF-16 strings.
#[no_mangle]
pub unsafe extern "C" fn spanky_startup_is_legacy_desktop_ini(
    source_kind: *const u16,
    source_id: *const u16,
) -> i32 {
    std::panic::catch_unwind(|| {
        let Some(kind) = bounded_utf16_or_empty(source_kind, MAX_SOURCE_KIND_UNITS) else {
            return -1;
        };
        let Some(id) = bounded_utf16_or_empty(source_id, MAX_PATH_UNITS) else {
            return -1;
        };
        i32::from(is_legacy_desktop_ini(&kind, &id))
    })
    .unwrap_or(-1)
}

/// Evaluates whether the startup delta baseline snapshot should be persisted to disk.
/// Returns `1` (persist), `0` (skip), or `-1` on invalid flag/count arguments.
#[no_mangle]
pub extern "C" fn spanky_startup_should_persist_delta_baseline(
    committed_present: u8,
    committed_count: i32,
    current_count: i32,
    committed_utc_ticks: i64,
    now_utc_ticks: i64,
    sequence_equal: u8,
) -> i32 {
    std::panic::catch_unwind(|| {
        if committed_present > 1 || sequence_equal > 1 || committed_count < 0 || current_count < 0 {
            return -1;
        }
        i32::from(should_persist_delta_baseline(
            committed_present != 0,
            committed_count,
            current_count,
            committed_utc_ticks,
            now_utc_ticks,
            sequence_equal != 0,
        ))
    })
    .unwrap_or(-1)
}

/// Computes `(added, removed, changed)` between two binary-encoded startup snapshots.
/// Returns `1` on success, or `-1` on invalid input / non-ASCII fallback.
///
/// # Safety
/// When `prev_len > 0`, `prev_buf` must be valid for `prev_len` readable bytes.
/// When `curr_len > 0`, `curr_buf` must be valid for `curr_len` readable bytes.
/// `out_delta` must be non-null and valid for writing `StartupDeltaNative`.
#[no_mangle]
pub unsafe extern "C" fn spanky_startup_compute_delta(
    prev_buf: *const u8,
    prev_len: usize,
    curr_buf: *const u8,
    curr_len: usize,
    out_delta: *mut StartupDeltaNative,
) -> i32 {
    std::panic::catch_unwind(|| {
        if out_delta.is_null() || prev_len > MAX_DELTA_BYTES || curr_len > MAX_DELTA_BYTES {
            return -1;
        }
        let prev = if prev_len == 0 {
            &[]
        } else {
            if prev_buf.is_null() {
                return -1;
            }
            std::slice::from_raw_parts(prev_buf, prev_len)
        };
        let curr = if curr_len == 0 {
            &[]
        } else {
            if curr_buf.is_null() {
                return -1;
            }
            std::slice::from_raw_parts(curr_buf, curr_len)
        };
        let Some(delta) = compute_delta(prev, curr) else {
            return -1;
        };
        *out_delta = delta;
        1
    })
    .unwrap_or(-1)
}

/// Validates whether a registry startup entry is admissible for move/delete.
/// Returns `1` (admissible), `0` (rejected), or `-1` on invalid input.
///
/// # Safety
/// String pointers must be null or valid NUL-terminated UTF-16 strings.
#[no_mangle]
pub unsafe extern "C" fn spanky_startup_is_admissible_registry_move(
    source_kind: *const u16,
    can_toggle: u8,
    name: *const u16,
    command: *const u16,
    hive_code: i32,
    view_code: i32,
    run_path: *const u16,
) -> i32 {
    std::panic::catch_unwind(|| {
        if can_toggle > 1 {
            return -1;
        }
        let Some(kind) = bounded_utf16_or_empty(source_kind, MAX_SOURCE_KIND_UNITS) else {
            return -1;
        };
        let Some(name_str) = bounded_utf16_or_empty(name, MAX_NAME_UNITS) else {
            return -1;
        };
        let Some(cmd_str) = bounded_utf16_or_empty(command, MAX_COMMAND_UNITS) else {
            return -1;
        };
        let Some(path_str) = bounded_utf16_or_empty(run_path, MAX_PATH_UNITS) else {
            return -1;
        };
        i32::from(is_admissible_registry_move(
            &kind,
            can_toggle != 0,
            &name_str,
            &cmd_str,
            hive_code,
            view_code,
            &path_str,
        ))
    })
    .unwrap_or(-1)
}

/// Returns `1` if `kind_code` is `REG_SZ` (1) or `REG_EXPAND_SZ` (2), else `0`.
#[no_mangle]
pub extern "C" fn spanky_startup_is_movable_reg_value_kind(kind_code: i32) -> i32 {
    std::panic::catch_unwind(|| i32::from(is_movable_reg_value_kind(kind_code))).unwrap_or(-1)
}

/// Evaluates whether a startup toggle (`is_delete == 0`) or delete (`is_delete == 1`)
/// requires elevated privileges. Returns `1` (yes), `0` (no), or `-1` (fallback).
///
/// # Safety
/// String pointers must be null or valid NUL-terminated UTF-16 strings.
#[no_mangle]
pub unsafe extern "C" fn spanky_startup_requires_elevation(
    source_kind: *const u16,
    hive_code: i32,
    run_path: *const u16,
    common_startup: *const u16,
    is_delete: u8,
) -> i32 {
    std::panic::catch_unwind(|| {
        if is_delete > 1 {
            return -1;
        }
        let Some(kind) = bounded_utf16_or_empty(source_kind, MAX_SOURCE_KIND_UNITS) else {
            return -1;
        };
        let Some(path_str) = bounded_utf16_or_empty(run_path, MAX_PATH_UNITS) else {
            return -1;
        };
        let Some(common_str) = bounded_utf16_or_empty(common_startup, MAX_PATH_UNITS) else {
            return -1;
        };
        match requires_elevation(&kind, hive_code, &path_str, &common_str, is_delete != 0) {
            Some(v) => i32::from(v),
            None => -1,
        }
    })
    .unwrap_or(-1)
}

/// Returns `1` if `task_path` belongs to protected `\Microsoft\Windows\` or
/// `\SpankyhoOptimizer-` namespaces, `0` otherwise, or `-1` on invalid pointer.
///
/// # Safety
/// `task_path` must be null or a valid NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_startup_is_protected_task_delete_path(
    task_path: *const u16,
) -> i32 {
    std::panic::catch_unwind(|| {
        let Some(path) = bounded_utf16_or_empty(task_path, MAX_PATH_UNITS) else {
            return -1;
        };
        i32::from(is_protected_task_delete_path(&path))
    })
    .unwrap_or(-1)
}

/// Exact ordinal comparison of a registry value against an expected command.
/// Returns `1` (match), `0` (mismatch or non-string), or `-1` on invalid input.
///
/// # Safety
/// When `value_is_string == 1`, `current_value` must be a valid NUL-terminated UTF-16 string.
/// `expected_command` must be a valid NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_startup_matches_expected_command(
    value_is_string: u8,
    current_value: *const u16,
    expected_command: *const u16,
) -> i32 {
    std::panic::catch_unwind(|| {
        if value_is_string > 1 {
            return -1;
        }
        if value_is_string == 0 {
            return 0;
        }
        let Some(curr) = read_bounded_utf16_units(current_value, MAX_COMMAND_UNITS) else {
            return -1;
        };
        let Some(expected) = read_bounded_utf16_units(expected_command, MAX_COMMAND_UNITS) else {
            return -1;
        };
        i32::from(curr == expected)
    })
    .unwrap_or(-1)
}

/// Returns `1` if rollback is authorized to recreate the deleted source value,
/// `0` otherwise, or `-1` on invalid flags.
#[no_mangle]
pub extern "C" fn spanky_startup_may_recreate_source_rollback(
    source_deleted_by_us: u8,
    current_source_present: u8,
) -> i32 {
    std::panic::catch_unwind(|| {
        if source_deleted_by_us > 1 || current_source_present > 1 {
            return -1;
        }
        i32::from(source_deleted_by_us == 1 && current_source_present == 0)
    })
    .unwrap_or(-1)
}

/// Returns `1` if rollback is authorized to delete the written target value,
/// `0` otherwise, or `-1` on invalid input.
///
/// # Safety
/// When `target_is_string == 1`, `target_value` must be a valid NUL-terminated UTF-16 string.
/// `original_command` must be a valid NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_startup_may_delete_rollback_target(
    target_written_by_us: u8,
    source_restored: u8,
    target_is_string: u8,
    target_value: *const u16,
    target_kind: i32,
    original_command: *const u16,
    original_kind: i32,
) -> i32 {
    std::panic::catch_unwind(|| {
        if target_written_by_us > 1 || source_restored > 1 || target_is_string > 1 {
            return -1;
        }
        if target_written_by_us == 0
            || source_restored == 0
            || target_kind != original_kind
            || target_is_string == 0
        {
            return 0;
        }
        let Some(target) = read_bounded_utf16_units(target_value, MAX_COMMAND_UNITS) else {
            return -1;
        };
        let Some(orig) = read_bounded_utf16_units(original_command, MAX_COMMAND_UNITS) else {
            return -1;
        };
        i32::from(target == orig)
    })
    .unwrap_or(-1)
}

/// Validates that a startup folder item resides directly inside either the user or
/// common Windows Startup folder (or its `SpankyhoDisabled` subfolder when disabled).
/// Returns `1` (valid), `0` (rejected), or `-1` (defer to C# `Path.GetFullPath`).
///
/// # Safety
/// String pointers must be null or valid NUL-terminated UTF-16 strings.
#[no_mangle]
pub unsafe extern "C" fn spanky_startup_validate_folder_source(
    source_id: *const u16,
    run_path: *const u16,
    user_startup: *const u16,
    common_startup: *const u16,
    enabled: u8,
) -> i32 {
    std::panic::catch_unwind(|| {
        if enabled > 1 {
            return -1;
        }
        let Some(src) = bounded_utf16_or_empty(source_id, MAX_PATH_UNITS) else {
            return -1;
        };
        let Some(run) = bounded_utf16_or_empty(run_path, MAX_PATH_UNITS) else {
            return -1;
        };
        let Some(user) = bounded_utf16_or_empty(user_startup, MAX_PATH_UNITS) else {
            return -1;
        };
        let Some(common) = bounded_utf16_or_empty(common_startup, MAX_PATH_UNITS) else {
            return -1;
        };
        match validate_folder_source(&src, &run, &user, &common, enabled != 0) {
            Some(v) => i32::from(v),
            None => -1,
        }
    })
    .unwrap_or(-1)
}

/// Checks whether a registry move destination is vacant.
/// Returns `0` (vacant), `1` (name collision), `2` (late write detected),
/// or `-1` (invalid input / non-ASCII fallback).
///
/// # Safety
/// When `target_names_len > 0`, `target_names_utf8` must be valid for `target_names_len` bytes.
/// `entry_name` must be a valid NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_startup_check_target_vacancy(
    target_names_utf8: *const u8,
    target_names_len: usize,
    entry_name: *const u16,
    current_value_present: u8,
) -> i32 {
    std::panic::catch_unwind(|| {
        if current_value_present > 1 || target_names_len > MAX_TARGET_NAMES_BYTES {
            return -1;
        }
        let names = if target_names_len == 0 {
            &[]
        } else {
            if target_names_utf8.is_null() {
                return -1;
            }
            std::slice::from_raw_parts(target_names_utf8, target_names_len)
        };
        let Some(entry) = bounded_utf16_or_empty(entry_name, MAX_NAME_UNITS) else {
            return -1;
        };
        check_target_vacancy(names, &entry, current_value_present != 0).unwrap_or(-1)
    })
    .unwrap_or(-1)
}
