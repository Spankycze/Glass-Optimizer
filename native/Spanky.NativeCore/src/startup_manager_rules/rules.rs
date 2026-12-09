//! Startup source classification, registry `Run`/`RunOnce` move admission, elevation,
//! startup folder admission and task-delete path guards.
//!
//! Limits, enum codes and registry paths sit at the top; every rule is pure and defers
//! ambiguous Unicode, path or value-kind cases to the managed fallback with `None`.

// ---------------------------------------------------------------------------
// Limits, codes and registry paths
// ---------------------------------------------------------------------------

pub(super) const MAX_NAME_UNITS: usize = 1024;
pub(super) const MAX_PATH_UNITS: usize = 4096;
pub(super) const MAX_COMMAND_UNITS: usize = 16_384;
pub(super) const MAX_SOURCE_KIND_UNITS: usize = 64;
pub(super) const MAX_DELTA_BYTES: usize = 4 * 1024 * 1024;
pub(super) const MAX_TARGET_NAMES_BYTES: usize = 1024 * 1024;

/// 12 hours in 100-nanosecond .NET `DateTime`/`TimeSpan` ticks.
pub(super) const DELTA_BASELINE_REFRESH_TICKS: i64 = 12 * 3600 * 10_000_000;

pub(super) const RUN_PATH: &str = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";
pub(super) const RUN_ONCE_PATH: &str = "Software\\Microsoft\\Windows\\CurrentVersion\\RunOnce";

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

// ---------------------------------------------------------------------------
// Source-kind classification
// ---------------------------------------------------------------------------

pub(super) fn classify_source_kind(kind: &str) -> i32 {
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

pub(super) fn is_legacy_desktop_ini(source_kind: &str, source_id: &str) -> bool {
    source_kind.eq_ignore_ascii_case("StartupFolder")
        && file_name_slice(source_id).eq_ignore_ascii_case("desktop.ini")
}

// ---------------------------------------------------------------------------
// Registry move admission, value kinds and elevation
// ---------------------------------------------------------------------------

pub(super) fn is_admissible_registry_move(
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

pub(super) fn is_movable_reg_value_kind(kind_code: i32) -> bool {
    kind_code == REG_KIND_STRING || kind_code == REG_KIND_EXPAND_STRING
}

pub(super) fn requires_elevation(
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

// ---------------------------------------------------------------------------
// Startup folder admission, task namespaces and target vacancy
// ---------------------------------------------------------------------------

pub(super) fn is_protected_task_delete_path(task_path: &str) -> bool {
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
pub(super) fn validate_folder_source(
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
pub(super) fn check_target_vacancy(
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
