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

fn classify_source_kind(kind: &str) -> i32 {
    if kind.eq_ignore_ascii_case("Registry") {
        SOURCE_KIND_REGISTRY
    } else if kind.eq_ignore_ascii_case("StartupFolder") {
        SOURCE_KIND_STARTUP_FOLDER
    } else if kind.eq_ignore_ascii_case("ScheduledTask") {
        SOURCE_KIND_SCHEDULED_TASK
    } else {
        SOURCE_KIND_UNKNOWN
    }
}

fn file_name_slice(path: &str) -> &str {
    match path.rfind(['\\', '/']) {
        Some(idx) => &path[idx + 1..],
        None => path,
    }
}

fn is_legacy_desktop_ini(source_kind: &str, source_id: &str) -> bool {
    source_kind.eq_ignore_ascii_case("StartupFolder")
        && file_name_slice(source_id).eq_ignore_ascii_case("desktop.ini")
}

fn should_persist_delta_baseline(
    committed_present: bool,
    committed_count: i32,
    current_count: i32,
    committed_utc_ticks: i64,
    now_utc_ticks: i64,
    sequence_equal: bool,
) -> bool {
    !committed_present
        || committed_count != current_count
        || committed_utc_ticks == 0
        || now_utc_ticks <= committed_utc_ticks
        || now_utc_ticks.saturating_sub(committed_utc_ticks) >= DELTA_BASELINE_REFRESH_TICKS
        || !sequence_equal
}

struct DecodedDeltaRow<'a> {
    enabled: bool,
    id: &'a str,
    command: &'a str,
    file_path: Option<&'a str>,
}

fn read_u32_le(buf: &[u8], cursor: &mut usize) -> Option<u32> {
    let end = cursor.checked_add(4)?;
    let bytes: [u8; 4] = buf.get(*cursor..end)?.try_into().ok()?;
    *cursor = end;
    Some(u32::from_le_bytes(bytes))
}

fn read_utf8_len_prefixed<'a>(buf: &'a [u8], cursor: &mut usize) -> Option<&'a str> {
    let len = read_u32_le(buf, cursor)? as usize;
    let end = cursor.checked_add(len)?;
    let slice = buf.get(*cursor..end)?;
    *cursor = end;
    std::str::from_utf8(slice).ok()
}

fn read_opt_utf8_len_prefixed<'a>(buf: &'a [u8], cursor: &mut usize) -> Option<Option<&'a str>> {
    let raw_len = read_u32_le(buf, cursor)?;
    if raw_len == u32::MAX {
        return Some(None);
    }
    let len = raw_len as usize;
    let end = cursor.checked_add(len)?;
    let slice = buf.get(*cursor..end)?;
    *cursor = end;
    Some(Some(std::str::from_utf8(slice).ok()?))
}

fn decode_delta_rows(buf: &[u8]) -> Option<Vec<DecodedDeltaRow<'_>>> {
    if buf.is_empty() {
        return Some(Vec::new());
    }
    let mut cursor = 0usize;
    let count = read_u32_le(buf, &mut cursor)? as usize;
    if count > 100_000 {
        return None;
    }
    let mut rows = Vec::with_capacity(count.min(1024));
    for _ in 0..count {
        let enabled_byte = *buf.get(cursor)?;
        if enabled_byte > 1 {
            return None;
        }
        cursor += 1;
        let id = read_utf8_len_prefixed(buf, &mut cursor)?;
        let command = read_utf8_len_prefixed(buf, &mut cursor)?;
        let file_path = read_opt_utf8_len_prefixed(buf, &mut cursor)?;
        // Abstain on non-ASCII IDs or file paths so C# StringComparer.OrdinalIgnoreCase
        // remains the single authority for Unicode case folding.
        if !id.is_ascii() || file_path.is_some_and(|p| !p.is_ascii()) {
            return None;
        }
        rows.push(DecodedDeltaRow {
            enabled: enabled_byte != 0,
            id,
            command,
            file_path,
        });
    }
    if cursor != buf.len() {
        return None;
    }
    Some(rows)
}

fn compute_delta(prev_buf: &[u8], curr_buf: &[u8]) -> Option<StartupDeltaNative> {
    let prev = decode_delta_rows(prev_buf)?;
    let curr = decode_delta_rows(curr_buf)?;

    let mut old_map: HashMap<String, (bool, &str, Option<&str>)> =
        HashMap::with_capacity(prev.len());
    for item in prev {
        let key = item.id.to_ascii_lowercase();
        old_map
            .entry(key)
            .or_insert((item.enabled, item.command, item.file_path));
    }

    let mut seen_current: HashSet<String> = HashSet::with_capacity(curr.len());
    let mut added: i32 = 0;
    let mut changed: i32 = 0;

    for item in curr {
        let key = item.id.to_ascii_lowercase();
        if !seen_current.insert(key.clone()) {
            continue;
        }
        match old_map.remove(&key) {
            None => {
                added = added.saturating_add(1);
            }
            Some((old_enabled, old_cmd, old_path)) => {
                let path_changed = match (old_path, item.file_path) {
                    (None, None) => false,
                    (Some(a), Some(b)) => !a.eq_ignore_ascii_case(b),
                    _ => true,
                };
                if old_cmd != item.command || old_enabled != item.enabled || path_changed {
                    changed = changed.saturating_add(1);
                }
            }
        }
    }

    let removed = i32::try_from(old_map.len()).ok()?;
    Some(StartupDeltaNative {
        added,
        removed,
        changed,
    })
}

fn is_admissible_registry_move(
    source_kind: &str,
    can_toggle: bool,
    name: &str,
    command: &str,
    hive_code: i32,
    view_code: i32,
    run_path: &str,
) -> bool {
    source_kind.eq_ignore_ascii_case("Registry")
        && can_toggle
        && !name.trim().is_empty()
        && !command.trim().is_empty()
        && (hive_code == HIVE_CURRENT_USER || hive_code == HIVE_LOCAL_MACHINE)
        && (view_code == VIEW_REGISTRY_32 || view_code == VIEW_REGISTRY_64)
        && (run_path.eq_ignore_ascii_case(RUN_PATH) || run_path.eq_ignore_ascii_case(RUN_ONCE_PATH))
}

fn is_movable_reg_value_kind(kind_code: i32) -> bool {
    kind_code == REG_KIND_STRING || kind_code == REG_KIND_EXPAND_STRING
}

fn requires_elevation(
    source_kind: &str,
    hive_code: i32,
    run_path: &str,
    common_startup: &str,
    is_delete: bool,
) -> Option<bool> {
    if is_delete {
        match classify_source_kind(source_kind) {
            SOURCE_KIND_REGISTRY => Some(hive_code != HIVE_CURRENT_USER),
            SOURCE_KIND_STARTUP_FOLDER => {
                if !run_path.is_ascii() || !common_startup.is_ascii() {
                    return None;
                }
                Some(run_path.eq_ignore_ascii_case(common_startup))
            }
            SOURCE_KIND_SCHEDULED_TASK => Some(true),
            _ => Some(false),
        }
    } else {
        if hive_code != HIVE_CURRENT_USER {
            return Some(true);
        }
        if source_kind.eq_ignore_ascii_case("StartupFolder") {
            if !run_path.is_ascii() || !common_startup.is_ascii() {
                return None;
            }
            return Some(run_path.eq_ignore_ascii_case(common_startup));
        }
        Some(false)
    }
}

fn is_protected_task_delete_path(task_path: &str) -> bool {
    const WINDOWS_PREFIX: &[u8] = b"\\Microsoft\\Windows\\";
    const SPANKY_PREFIX: &[u8] = b"\\SpankyhoOptimizer-";
    let bytes = task_path.as_bytes();
    bytes
        .get(..WINDOWS_PREFIX.len())
        .is_some_and(|p| p.eq_ignore_ascii_case(WINDOWS_PREFIX))
        || bytes
            .get(..SPANKY_PREFIX.len())
            .is_some_and(|p| p.eq_ignore_ascii_case(SPANKY_PREFIX))
}

fn is_clean_windows_drive_path(path: &str) -> Option<bool> {
    let bytes = path.as_bytes();
    if bytes.len() < 3 || !bytes[0].is_ascii_alphabetic() || bytes[1] != b':' || bytes[2] != b'\\' {
        // Clearly not a drive-qualified backslash path; abstain on forward slashes or UNC
        // so C# Path.IsPathFullyQualified / Path.GetFullPath handles edge cases.
        if path.starts_with("\\\\") || path.contains('/') {
            return None;
        }
        return Some(false);
    }
    if !path.is_ascii() || path.contains('/') || path.contains("\\\\") {
        return None;
    }
    // Abstain if relative traversal segments appear so Path.GetFullPath resolves them.
    for seg in path[3..].split('\\') {
        if seg == "." || seg == ".." {
            return None;
        }
    }
    Some(true)
}

fn trim_ending_backslash(path: &str) -> &str {
    if path.len() > 3 {
        path.trim_end_matches('\\')
    } else {
        path
    }
}

/// Validates startup folder source admission for clean ASCII drive paths.
/// Returns `Some(true/false)` for definitive verdicts, or `None` to defer to C# `Path.GetFullPath`.
fn validate_folder_source(
    source_id: &str,
    run_path: &str,
    user_startup: &str,
    common_startup: &str,
    enabled: bool,
) -> Option<bool> {
    if source_id.trim().is_empty() || run_path.trim().is_empty() {
        return Some(false);
    }
    if !is_clean_windows_drive_path(source_id)? || !is_clean_windows_drive_path(run_path)? {
        return Some(false);
    }
    if !user_startup.is_ascii() || !common_startup.is_ascii() {
        return None;
    }
    if user_startup.contains('/') || common_startup.contains('/') {
        return None;
    }

    let root = trim_ending_backslash(run_path);
    let user_root = trim_ending_backslash(user_startup);
    let common_root = trim_ending_backslash(common_startup);
    if !root.eq_ignore_ascii_case(user_root) && !root.eq_ignore_ascii_case(common_root) {
        return Some(false);
    }

    let sep = source_id.rfind('\\')?;
    let actual_parent = trim_ending_backslash(&source_id[..sep]);
    let file_name = &source_id[sep + 1..];
    if file_name.trim().is_empty() || file_name.eq_ignore_ascii_case("desktop.ini") {
        return Some(false);
    }

    if enabled {
        Some(actual_parent.eq_ignore_ascii_case(root))
    } else {
        let mut expected = String::with_capacity(root.len() + 1 + "SpankyhoDisabled".len());
        expected.push_str(root);
        expected.push('\\');
        expected.push_str("SpankyhoDisabled");
        Some(actual_parent.eq_ignore_ascii_case(&expected))
    }
}

/// Checks whether `entry_name` collides with any NUL-delimited UTF-8 name in `target_names`
/// or whether a late value write was observed.
/// Returns `Some(0)` if vacant, `Some(1)` on name collision, `Some(2)` on late write,
/// or `None` on non-ASCII / invalid UTF-8 (defer to C#).
fn check_target_vacancy(
    target_names: &[u8],
    entry_name: &str,
    current_value_present: bool,
) -> Option<i32> {
    if !entry_name.is_ascii() {
        return None;
    }
    if !target_names.is_empty() {
        let text = std::str::from_utf8(target_names).ok()?;
        if !text.is_ascii() {
            return None;
        }
        for existing in text.split('\0') {
            if !existing.is_empty() && existing.eq_ignore_ascii_case(entry_name) {
                return Some(1);
            }
        }
    }
    if current_value_present {
        return Some(2);
    }
    Some(0)
}

// ============================================================================
// FFI Exports (ABI 0x000D8E00)
// ============================================================================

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

#[cfg(test)]
mod tests {
    use super::*;

    fn to_wide(s: &str) -> Vec<u16> {
        s.encode_utf16().chain(std::iter::once(0)).collect()
    }

    fn encode_rows(rows: &[(bool, &str, &str, Option<&str>)]) -> Vec<u8> {
        let mut out = Vec::new();
        out.extend_from_slice(&(rows.len() as u32).to_le_bytes());
        for &(enabled, id, cmd, path) in rows {
            out.push(u8::from(enabled));
            out.extend_from_slice(&(id.len() as u32).to_le_bytes());
            out.extend_from_slice(id.as_bytes());
            out.extend_from_slice(&(cmd.len() as u32).to_le_bytes());
            out.extend_from_slice(cmd.as_bytes());
            match path {
                None => out.extend_from_slice(&u32::MAX.to_le_bytes()),
                Some(p) => {
                    out.extend_from_slice(&(p.len() as u32).to_le_bytes());
                    out.extend_from_slice(p.as_bytes());
                }
            }
        }
        out
    }

    #[test]
    fn source_kind_and_desktop_ini_classification() {
        assert_eq!(classify_source_kind("Registry"), SOURCE_KIND_REGISTRY);
        assert_eq!(classify_source_kind("startupfolder"), SOURCE_KIND_STARTUP_FOLDER);
        assert_eq!(classify_source_kind("SCHEDULEDTASK"), SOURCE_KIND_SCHEDULED_TASK);
        assert_eq!(classify_source_kind("Other"), SOURCE_KIND_UNKNOWN);

        assert!(is_legacy_desktop_ini(
            "StartupFolder",
            r"C:\Users\Test\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup\desktop.ini"
        ));
        assert!(is_legacy_desktop_ini("startupfolder", "DESKTOP.INI"));
        assert!(!is_legacy_desktop_ini("Registry", "desktop.ini"));
        assert!(!is_legacy_desktop_ini("StartupFolder", r"C:\Startup\app.lnk"));
    }

    #[test]
    fn delta_baseline_persistence_rules() {
        let base: i64 = 638_000_000_000_000_000;
        let two_min: i64 = 2 * 60 * 10_000_000;
        assert!(!should_persist_delta_baseline(true, 3, 3, base, base + two_min, true));
        assert!(should_persist_delta_baseline(false, 0, 3, base, base + two_min, true));
        assert!(should_persist_delta_baseline(true, 2, 3, base, base + two_min, true));
        assert!(should_persist_delta_baseline(true, 3, 3, 0, base + two_min, true));
        assert!(should_persist_delta_baseline(true, 3, 3, base, base - 1, true));
        assert!(should_persist_delta_baseline(true, 3, 3, base, base, true));
        assert!(should_persist_delta_baseline(
            true,
            3,
            3,
            base,
            base + DELTA_BASELINE_REFRESH_TICKS,
            true
        ));
        assert!(should_persist_delta_baseline(true, 3, 3, base, base + two_min, false));
    }

    #[test]
    fn delta_computation_matches_managed_semantics() {
        let prev = encode_rows(&[
            (true, "A", "a.exe", None),
            (true, "B", "b.exe", None),
            (false, "C", "c.exe", None),
        ]);
        let curr = encode_rows(&[
            (true, "a", "a2.exe", None),
            (false, "C", "c.exe", None),
            (true, "D", "d.exe", None),
        ]);
        let delta = compute_delta(&prev, &curr).expect("ASCII delta");
        assert_eq!(
            delta,
            StartupDeltaNative {
                added: 1,
                removed: 1,
                changed: 1
            }
        );

        // Duplicate IDs ignored without skewing counts
        let dup_prev = encode_rows(&[
            (true, "A", "a.exe", None),
            (true, "a", "a-dup.exe", None),
            (true, "B", "b.exe", None),
        ]);
        let dup_curr = encode_rows(&[
            (true, "B", "b.exe", None),
            (true, "b", "b-dup.exe", None),
            (false, "A", "a.exe", None),
        ]);
        let dup_delta = compute_delta(&dup_prev, &dup_curr).expect("dup delta");
        assert_eq!(
            dup_delta,
            StartupDeltaNative {
                added: 0,
                removed: 0,
                changed: 1
            }
        );

        // Path case-only change is NOT a delta change
        let path_prev = encode_rows(&[(true, "p1", "tool.exe", Some(r"C:\Apps\Tool.exe"))]);
        let path_curr = encode_rows(&[(true, "p1", "tool.exe", Some(r"c:\apps\TOOL.EXE"))]);
        assert_eq!(
            compute_delta(&path_prev, &path_curr),
            Some(StartupDeltaNative {
                added: 0,
                removed: 0,
                changed: 0
            })
        );

        // None vs Some("") IS a change
        let null_prev = encode_rows(&[(true, "p1", "tool.exe", None)]);
        let empty_curr = encode_rows(&[(true, "p1", "tool.exe", Some(""))]);
        assert_eq!(
            compute_delta(&null_prev, &empty_curr),
            Some(StartupDeltaNative {
                added: 0,
                removed: 0,
                changed: 1
            })
        );

        // Non-ASCII ID abstains for C# fallback
        let non_ascii = encode_rows(&[(true, "Příliš", "a.exe", None)]);
        assert_eq!(compute_delta(&non_ascii, &non_ascii), None);
    }

    #[test]
    fn registry_admissibility_and_elevation_rules() {
        assert!(is_admissible_registry_move(
            "Registry",
            true,
            "Spotify",
            "\"C:\\Apps\\Spotify.exe\" --silent",
            HIVE_CURRENT_USER,
            VIEW_REGISTRY_64,
            RUN_PATH
        ));
        assert!(is_admissible_registry_move(
            "registry",
            true,
            "Updater",
            "app.exe",
            HIVE_LOCAL_MACHINE,
            VIEW_REGISTRY_32,
            RUN_ONCE_PATH
        ));
        assert!(!is_admissible_registry_move(
            "Registry",
            false,
            "Spotify",
            "app.exe",
            HIVE_CURRENT_USER,
            VIEW_REGISTRY_64,
            RUN_PATH
        ));
        assert!(!is_admissible_registry_move(
            "Registry",
            true,
            " ",
            "app.exe",
            HIVE_CURRENT_USER,
            VIEW_REGISTRY_64,
            RUN_PATH
        ));
        assert!(!is_admissible_registry_move(
            "Registry",
            true,
            "Spotify",
            "app.exe",
            HIVE_CURRENT_USER,
            VIEW_REGISTRY_64,
            "Software\\Microsoft\\Windows\\CurrentVersion\\Run\\SpankyhoDisabled"
        ));
        assert!(!is_admissible_registry_move(
            "ScheduledTask",
            true,
            "Spotify",
            "app.exe",
            HIVE_CURRENT_USER,
            VIEW_REGISTRY_64,
            RUN_PATH
        ));

        assert!(is_movable_reg_value_kind(REG_KIND_STRING));
        assert!(is_movable_reg_value_kind(REG_KIND_EXPAND_STRING));
        assert!(!is_movable_reg_value_kind(4));
        assert!(!is_movable_reg_value_kind(7));

        let common = r"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Startup";
        let user = r"C:\Users\Test\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup";
        assert_eq!(
            requires_elevation("Registry", HIVE_CURRENT_USER, RUN_PATH, common, false),
            Some(false)
        );
        assert_eq!(
            requires_elevation("Registry", HIVE_LOCAL_MACHINE, RUN_PATH, common, false),
            Some(true)
        );
        assert_eq!(
            requires_elevation("StartupFolder", HIVE_CURRENT_USER, common, common, false),
            Some(true)
        );
        assert_eq!(
            requires_elevation("StartupFolder", HIVE_CURRENT_USER, user, common, true),
            Some(false)
        );
        assert_eq!(
            requires_elevation("ScheduledTask", HIVE_CURRENT_USER, "", common, true),
            Some(true)
        );
    }

    #[test]
    fn folder_source_and_task_delete_guards() {
        let user = r"C:\Users\Test\Startup";
        let common = r"C:\ProgramData\Startup";
        assert_eq!(
            validate_folder_source(r"C:\Users\Test\Startup\app.lnk", user, user, common, true),
            Some(true)
        );
        assert_eq!(
            validate_folder_source(
                r"C:\Users\Test\Startup\SpankyhoDisabled\app.lnk",
                user,
                user,
                common,
                false
            ),
            Some(true)
        );
        assert_eq!(
            validate_folder_source(r"C:\Users\Test\Startup\app.lnk", user, user, common, false),
            Some(false)
        );
        assert_eq!(
            validate_folder_source(
                r"C:\Users\Test\Startup\Sub\app.lnk",
                user,
                user,
                common,
                true
            ),
            Some(false)
        );
        assert_eq!(
            validate_folder_source(
                r"C:\Users\Test\Startup\desktop.ini",
                user,
                user,
                common,
                true
            ),
            Some(false)
        );
        assert_eq!(
            validate_folder_source(r"fixture.lnk", user, user, common, true),
            Some(false)
        );
        assert_eq!(
            validate_folder_source(
                r"C:\Users\Test\Startup\..\Startup\app.lnk",
                user,
                user,
                common,
                true
            ),
            None
        );

        assert!(is_protected_task_delete_path(r"\Microsoft\Windows\Defrag\ScheduledDefrag"));
        assert!(is_protected_task_delete_path(r"\spankyhooptimizer-Boot"));
        assert!(!is_protected_task_delete_path(r"\ThirdParty\Updater"));
    }

    #[test]
    fn ffi_entry_points_validate_and_roundtrip() {
        unsafe {
            let reg = to_wide("Registry");
            let folder = to_wide("StartupFolder");
            let desktop = to_wide(r"C:\Startup\desktop.ini");
            assert_eq!(spanky_startup_classify_source_kind(reg.as_ptr()), 1);
            assert_eq!(spanky_startup_classify_source_kind(std::ptr::null()), 0);
            assert_eq!(
                spanky_startup_is_legacy_desktop_ini(folder.as_ptr(), desktop.as_ptr()),
                1
            );

            assert_eq!(
                spanky_startup_should_persist_delta_baseline(2, 0, 0, 0, 0, 1),
                -1
            );
            assert_eq!(
                spanky_startup_should_persist_delta_baseline(1, 3, 3, 100, 200, 1),
                0
            );

            let prev = encode_rows(&[(true, "One", "one.exe", None)]);
            let curr = encode_rows(&[(true, "Two", "two.exe", None)]);
            let mut out = StartupDeltaNative::default();
            assert_eq!(
                spanky_startup_compute_delta(
                    prev.as_ptr(),
                    prev.len(),
                    curr.as_ptr(),
                    curr.len(),
                    &mut out
                ),
                1
            );
            assert_eq!(out, StartupDeltaNative { added: 1, removed: 1, changed: 0 });
            assert_eq!(
                spanky_startup_compute_delta(
                    prev.as_ptr(),
                    prev.len(),
                    curr.as_ptr(),
                    curr.len(),
                    std::ptr::null_mut()
                ),
                -1
            );

            let cmd_a = to_wide("app.exe --silent");
            let cmd_b = to_wide("APP.exe --silent");
            assert_eq!(
                spanky_startup_matches_expected_command(1, cmd_a.as_ptr(), cmd_a.as_ptr()),
                1
            );
            assert_eq!(
                spanky_startup_matches_expected_command(1, cmd_b.as_ptr(), cmd_a.as_ptr()),
                0
            );
            assert_eq!(
                spanky_startup_matches_expected_command(0, std::ptr::null(), cmd_a.as_ptr()),
                0
            );

            assert_eq!(spanky_startup_may_recreate_source_rollback(1, 0), 1);
            assert_eq!(spanky_startup_may_recreate_source_rollback(1, 1), 0);
            assert_eq!(spanky_startup_may_recreate_source_rollback(0, 0), 0);
            assert_eq!(spanky_startup_may_recreate_source_rollback(2, 0), -1);

            assert_eq!(
                spanky_startup_may_delete_rollback_target(
                    1,
                    1,
                    1,
                    cmd_a.as_ptr(),
                    REG_KIND_STRING,
                    cmd_a.as_ptr(),
                    REG_KIND_STRING
                ),
                1
            );
            assert_eq!(
                spanky_startup_may_delete_rollback_target(
                    1,
                    1,
                    1,
                    cmd_a.as_ptr(),
                    REG_KIND_EXPAND_STRING,
                    cmd_a.as_ptr(),
                    REG_KIND_STRING
                ),
                0
            );

            let names = b"Spotify\0Notion";
            let entry = to_wide("SPOTIFY");
            let other = to_wide("Discord");
            assert_eq!(
                spanky_startup_check_target_vacancy(names.as_ptr(), names.len(), entry.as_ptr(), 0),
                1
            );
            assert_eq!(
                spanky_startup_check_target_vacancy(names.as_ptr(), names.len(), other.as_ptr(), 1),
                2
            );
            assert_eq!(
                spanky_startup_check_target_vacancy(names.as_ptr(), names.len(), other.as_ptr(), 0),
                0
            );
        }
    }
}
