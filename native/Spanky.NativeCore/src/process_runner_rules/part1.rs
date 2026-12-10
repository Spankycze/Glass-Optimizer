use super::*;

pub(super) fn file_name_slice(path: &str) -> &str {
    match path.rfind(['\\', '/']) {
        Some(idx) => &path[idx + 1..],
        None => path,
    }
}

pub(super) fn is_path_rooted(path: &str) -> bool {
    let bytes = path.as_bytes();
    if bytes.is_empty() {
        return false;
    }
    if bytes[0] == b'\\' || bytes[0] == b'/' {
        return true;
    }
    bytes.len() >= 2 && bytes[0].is_ascii_alphabetic() && bytes[1] == b':'
}

pub(super) fn is_trusted_windows_tool(file_name: &str, extract_basename: bool) -> bool {
    let candidate = if extract_basename {
        file_name_slice(file_name)
    } else {
        file_name
    };
    TRUSTED_WINDOWS_TOOLS
        .iter()
        .any(|tool| candidate.eq_ignore_ascii_case(tool))
}

pub(super) fn join_windows_path(base: &str, child: &str) -> String {
    if base.is_empty() {
        return child.to_string();
    }
    let needs_sep = !base.ends_with('\\') && !base.ends_with('/');
    let mut out = String::with_capacity(base.len() + usize::from(needs_sep) + child.len());
    out.push_str(base);
    if needs_sep {
        out.push('\\');
    }
    out.push_str(child);
    out
}

pub(super) fn resolve_trusted_path(file: &str, system32: &str) -> Option<String> {
    if is_path_rooted(file) || !is_trusted_windows_tool(file, false) {
        return None;
    }
    if file.eq_ignore_ascii_case("powershell.exe") {
        Some(join_windows_path(
            system32,
            "WindowsPowerShell\\v1.0\\powershell.exe",
        ))
    } else {
        Some(join_windows_path(system32, file))
    }
}

pub(super) fn harden_arguments(resolved_file: &str, arguments: &str) -> Option<String> {
    if !file_name_slice(resolved_file).eq_ignore_ascii_case("cmd.exe") {
        return None;
    }
    let trimmed = arguments.trim_start();
    if trimmed
        .as_bytes()
        .get(..2)
        .is_some_and(|prefix| prefix.eq_ignore_ascii_case(b"/D"))
    {
        return None;
    }
    let mut out = String::with_capacity(3 + arguments.len());
    out.push_str("/D ");
    out.push_str(arguments);
    Some(out)
}

pub(super) fn build_hardened_path(windows: &str, system32: &str, file_name: &str) -> (String, bool) {
    let wbem = join_windows_path(system32, "Wbem");
    let powershell = join_windows_path(system32, "WindowsPowerShell\\v1.0");
    let mut path = String::with_capacity(
        system32.len() + windows.len() + wbem.len() + powershell.len() + 3,
    );
    path.push_str(system32);
    path.push(';');
    path.push_str(windows);
    path.push(';');
    path.push_str(&wbem);
    path.push(';');
    path.push_str(&powershell);
    let is_ps = file_name_slice(file_name).eq_ignore_ascii_case("powershell.exe");
    (path, is_ps)
}

pub(super) fn bounded_append_plan(
    current_len: i32,
    line_len: i32,
    newline_len: i32,
    max_chars: i32,
) -> Option<(i32, i32)> {
    if current_len < 0 || line_len < 0 || newline_len < 0 || max_chars < 0 {
        return None;
    }
    if current_len >= max_chars {
        return Some((APPEND_ACTION_SKIP, 0));
    }
    let remaining = max_chars - current_len;
    if line_len.saturating_add(newline_len) <= remaining {
        Some((APPEND_ACTION_LINE, line_len))
    } else if remaining > 0 {
        Some((APPEND_ACTION_TRUNCATED, line_len.min(remaining)))
    } else {
        Some((APPEND_ACTION_SKIP, 0))
    }
}

pub(super) fn classify_exit(
    exit_code: i32,
    elapsed_ticks: i64,
    log_non_zero_as_error: bool,
    stderr_len: i32,
    stdout_len: i32,
) -> Option<(i32, u8, i32)> {
    if elapsed_ticks < 0 || stderr_len < 0 || stdout_len < 0 {
        return None;
    }
    if exit_code != 0 && log_non_zero_as_error {
        let source = if stderr_len > 0 {
            DETAIL_SOURCE_STDERR
        } else {
            DETAIL_SOURCE_STDOUT
        };
        Some((EXIT_CLASS_ERROR, source, EXIT_DETAIL_MAX_CHARS))
    } else if elapsed_ticks > SLOW_THRESHOLD_TICKS {
        Some((EXIT_CLASS_SLOW, DETAIL_SOURCE_NONE, 0))
    } else {
        Some((EXIT_CLASS_NORMAL, DETAIL_SOURCE_NONE, 0))
    }
}

pub(super) fn classify_cancellation(
    caller_canceled: bool,
    has_timeout: bool,
    linked_canceled: bool,
    is_queue_stage: bool,
) -> bool {
    if is_queue_stage {
        !caller_canceled && has_timeout && linked_canceled
    } else {
        !caller_canceled && has_timeout
    }
}

pub(super) fn is_telemetry_enabled(
    sentinel_exists: bool,
    sentinel_write_utc_ticks: i64,
    now_utc_ticks: i64,
    env_value: &str,
) -> bool {
    let sentinel_fresh = sentinel_exists
        && now_utc_ticks.saturating_sub(sentinel_write_utc_ticks)
            <= TELEMETRY_SENTINEL_MAX_AGE_TICKS;
    sentinel_fresh || env_value == "1"
}

// ============================================================================
// FFI Exports (ABI 0x000D8E00)
// ============================================================================

/// Computes the bounded process concurrency permit count (`clamp(cores / 2, 4, 6)`).
#[no_mangle]
pub extern "C" fn spanky_proc_concurrency_limit(processor_count: i32) -> i32 {
    std::panic::catch_unwind(|| {
        if processor_count <= 0 {
            return 4;
        }
        (processor_count / 2).clamp(4, 6)
    })
    .unwrap_or(4)
}

/// Returns `1` if `file_name` (or its basename when `extract_basename == 1`) is a
/// trusted Windows system tool, `0` otherwise, or `-1` on invalid input.
///
/// # Safety
/// `file_name` must be null or a valid NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_proc_is_trusted_windows_tool(
    file_name: *const u16,
    extract_basename: u8,
) -> i32 {
    std::panic::catch_unwind(|| {
        if extract_basename > 1 {
            return -1;
        }
        let Some(name) = bounded_utf16_or_empty(file_name, MAX_PATH_UNITS) else {
            return -1;
        };
        i32::from(is_trusted_windows_tool(&name, extract_basename != 0))
    })
    .unwrap_or(-1)
}

/// Resolves an unrooted trusted Windows tool name to its hardened `System32` path.
/// Sets `*out_requires_exists_check = 1` and writes UTF-8 path when resolved;
/// sets `*out_requires_exists_check = 0` and returns `0` when the caller should keep `file` unchanged.
/// Returns byte length `>= 0`, `<= -2` for required buffer size, or `-1` on error.
///
/// # Safety
/// `file` and `system32` must be valid NUL-terminated UTF-16 strings.
/// `out_buf` must be null or valid for `out_cap` writable bytes.
/// `out_requires_exists_check` must be null or valid for writing a `u8`.
#[no_mangle]
pub unsafe extern "C" fn spanky_proc_resolve_trusted_path_utf8(
    file: *const u16,
    system32: *const u16,
    out_buf: *mut u8,
    out_cap: usize,
    out_requires_exists_check: *mut u8,
) -> isize {
    std::panic::catch_unwind(|| {
        let Some(file_str) = bounded_utf16_or_empty(file, MAX_PATH_UNITS) else {
            return -1;
        };
        let Some(sys32_str) = bounded_utf16_or_empty(system32, MAX_PATH_UNITS) else {
            return -1;
        };
        match resolve_trusted_path(&file_str, &sys32_str) {
            None => {
                if !out_requires_exists_check.is_null() {
                    *out_requires_exists_check = 0;
                }
                0
            }
            Some(resolved) => {
                if !out_requires_exists_check.is_null() {
                    *out_requires_exists_check = 1;
                }
                write_utf8_buffer(&resolved, out_buf, out_cap)
            }
        }
    })
    .unwrap_or(-1)
}
