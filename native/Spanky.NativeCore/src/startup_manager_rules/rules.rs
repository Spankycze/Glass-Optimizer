use super::*;

pub(crate) fn classify_source_kind(kind: &str) -> i32 {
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

pub(crate) fn file_name_slice(path: &str) -> &str {
    match path.rfind(['\\', '/']) {
        Some(idx) => &path[idx + 1..],
        None => path,
    }
}

pub(crate) fn is_legacy_desktop_ini(source_kind: &str, source_id: &str) -> bool {
    source_kind.eq_ignore_ascii_case("StartupFolder")
        && file_name_slice(source_id).eq_ignore_ascii_case("desktop.ini")
}

pub(crate) fn is_admissible_registry_move(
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

pub(crate) fn is_movable_reg_value_kind(kind_code: i32) -> bool {
    kind_code == REG_KIND_STRING || kind_code == REG_KIND_EXPAND_STRING
}

pub(crate) fn requires_elevation(
    source_kind: &str,
    hive_code: i32,
    run_path: &str,
    common_startup: &str,
    is_delete: bool,
) -> Option<bool> {
    if is_delete {
        return delete_requires_elevation(source_kind, hive_code, run_path, common_startup);
    }
    if hive_code != HIVE_CURRENT_USER {
        return Some(true);
    }
    if !source_kind.eq_ignore_ascii_case("StartupFolder") {
        return Some(false);
    }
    folder_requires_elevation(run_path, common_startup)
}

/// A delete in a machine-wide location needs elevation; a user location does not,
/// and a scheduled task always does.
fn delete_requires_elevation(
    source_kind: &str,
    hive_code: i32,
    run_path: &str,
    common_startup: &str,
) -> Option<bool> {
    match classify_source_kind(source_kind) {
        SOURCE_KIND_REGISTRY => Some(hive_code != HIVE_CURRENT_USER),
        SOURCE_KIND_STARTUP_FOLDER => folder_requires_elevation(run_path, common_startup),
        SOURCE_KIND_SCHEDULED_TASK => Some(true),
        _ => Some(false),
    }
}

/// A startup-folder entry in the all-users folder needs elevation. A path that
/// cannot be compared as ASCII is deferred to the managed path resolver.
fn folder_requires_elevation(run_path: &str, common_startup: &str) -> Option<bool> {
    if !run_path.is_ascii() || !common_startup.is_ascii() {
        return None;
    }
    Some(run_path.eq_ignore_ascii_case(common_startup))
}

pub(crate) fn is_protected_task_delete_path(task_path: &str) -> bool {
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

pub(crate) fn is_clean_windows_drive_path(path: &str) -> Option<bool> {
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

pub(crate) fn trim_ending_backslash(path: &str) -> &str {
    if path.len() > 3 {
        path.trim_end_matches('\\')
    } else {
        path
    }
}

/// Validates startup folder source admission for clean ASCII drive paths.
/// Returns `Some(true/false)` for definitive verdicts, or `None` to defer to C# `Path.GetFullPath`.
pub(crate) fn validate_folder_source(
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
pub(crate) fn check_target_vacancy(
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
