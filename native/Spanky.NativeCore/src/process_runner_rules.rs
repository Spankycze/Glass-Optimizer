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

/// Writes a NUL-terminated UTF-8 string into `out_buf`.
/// Returns byte count `>= 0` on success, or `<= -2` for required buffer capacity
/// (keeping `-1` exclusively reserved for errors/fallbacks).
///
/// # Safety
/// When `out_buf` is non-null, it must be valid for writes of `out_cap` bytes.
unsafe fn write_utf8_buffer(text: &str, out_buf: *mut u8, out_cap: usize) -> isize {
    let bytes = text.as_bytes();
    let required = bytes.len().saturating_add(1);
    if out_buf.is_null() || out_cap < required {
        return -(required.max(2) as isize);
    }
    if !bytes.is_empty() {
        std::ptr::copy_nonoverlapping(bytes.as_ptr(), out_buf, bytes.len());
    }
    *out_buf.add(bytes.len()) = 0;
    bytes.len() as isize
}

fn file_name_slice(path: &str) -> &str {
    match path.rfind(['\\', '/']) {
        Some(idx) => &path[idx + 1..],
        None => path,
    }
}

fn is_path_rooted(path: &str) -> bool {
    let bytes = path.as_bytes();
    if bytes.is_empty() {
        return false;
    }
    if bytes[0] == b'\\' || bytes[0] == b'/' {
        return true;
    }
    bytes.len() >= 2 && bytes[0].is_ascii_alphabetic() && bytes[1] == b':'
}

fn is_trusted_windows_tool(file_name: &str, extract_basename: bool) -> bool {
    let candidate = if extract_basename {
        file_name_slice(file_name)
    } else {
        file_name
    };
    TRUSTED_WINDOWS_TOOLS
        .iter()
        .any(|tool| candidate.eq_ignore_ascii_case(tool))
}

fn join_windows_path(base: &str, child: &str) -> String {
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

fn resolve_trusted_path(file: &str, system32: &str) -> Option<String> {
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

fn harden_arguments(resolved_file: &str, arguments: &str) -> Option<String> {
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

fn build_hardened_path(windows: &str, system32: &str, file_name: &str) -> (String, bool) {
    let wbem = join_windows_path(system32, "Wbem");
    let powershell = join_windows_path(system32, "WindowsPowerShell\\v1.0");
    let mut path =
        String::with_capacity(system32.len() + windows.len() + wbem.len() + powershell.len() + 3);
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

fn bounded_append_plan(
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

fn classify_exit(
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

fn classify_cancellation(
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

fn is_telemetry_enabled(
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

/// Prepends `/D ` to `cmd.exe` arguments when not already present.
/// Sets `*out_modified = 0` and returns `0` if unchanged; otherwise sets `*out_modified = 1`
/// and writes UTF-8 hardened arguments into `out_buf`.
///
/// # Safety
/// `resolved_file` and `arguments` must be null or valid NUL-terminated UTF-16 strings.
/// `out_buf` must be null or valid for `out_cap` writable bytes.
/// `out_modified` must be null or valid for writing a `u8`.
#[no_mangle]
pub unsafe extern "C" fn spanky_proc_harden_arguments_utf8(
    resolved_file: *const u16,
    arguments: *const u16,
    out_buf: *mut u8,
    out_cap: usize,
    out_modified: *mut u8,
) -> isize {
    std::panic::catch_unwind(|| {
        let Some(file_str) = bounded_utf16_or_empty(resolved_file, MAX_PATH_UNITS) else {
            return -1;
        };
        let Some(args_str) = bounded_utf16_or_empty(arguments, MAX_ARGS_UNITS) else {
            return -1;
        };
        match harden_arguments(&file_str, &args_str) {
            None => {
                if !out_modified.is_null() {
                    *out_modified = 0;
                }
                0
            }
            Some(hardened) => {
                if !out_modified.is_null() {
                    *out_modified = 1;
                }
                write_utf8_buffer(&hardened, out_buf, out_cap)
            }
        }
    })
    .unwrap_or(-1)
}

/// Builds the hardened child `PATH` (`system32;windows;system32\Wbem;system32\WindowsPowerShell\v1.0`)
/// and sets `*out_is_powershell` (`1` if `file_name` is `powershell.exe`, else `0`).
///
/// # Safety
/// `windows`, `system32`, and `file_name` must be null or valid NUL-terminated UTF-16 strings.
/// `out_buf` must be null or valid for `out_cap` writable bytes.
/// `out_is_powershell` must be null or valid for writing a `u8`.
#[no_mangle]
pub unsafe extern "C" fn spanky_proc_build_hardened_path_utf8(
    windows: *const u16,
    system32: *const u16,
    file_name: *const u16,
    out_buf: *mut u8,
    out_cap: usize,
    out_is_powershell: *mut u8,
) -> isize {
    std::panic::catch_unwind(|| {
        let Some(win_str) = bounded_utf16_or_empty(windows, MAX_PATH_UNITS) else {
            return -1;
        };
        let Some(sys32_str) = bounded_utf16_or_empty(system32, MAX_PATH_UNITS) else {
            return -1;
        };
        let Some(file_str) = bounded_utf16_or_empty(file_name, MAX_PATH_UNITS) else {
            return -1;
        };
        let (path, is_ps) = build_hardened_path(&win_str, &sys32_str, &file_str);
        if !out_is_powershell.is_null() {
            *out_is_powershell = u8::from(is_ps);
        }
        write_utf8_buffer(&path, out_buf, out_cap)
    })
    .unwrap_or(-1)
}

/// Computes bounded output buffer append action (`0` = skip, `1` = AppendLine, `2` = truncated slice)
/// and writes slice length to `*out_copy_len`. Returns `-1` on invalid lengths.
///
/// # Safety
/// `out_copy_len` must be null or valid for writing an `i32`.
#[no_mangle]
pub unsafe extern "C" fn spanky_proc_bounded_append_plan(
    current_len: i32,
    line_len: i32,
    newline_len: i32,
    max_chars: i32,
    out_copy_len: *mut i32,
) -> i32 {
    std::panic::catch_unwind(|| {
        let Some((action, copy_len)) =
            bounded_append_plan(current_len, line_len, newline_len, max_chars)
        else {
            return -1;
        };
        if !out_copy_len.is_null() {
            *out_copy_len = copy_len;
        }
        action
    })
    .unwrap_or(-1)
}

/// Classifies a completed child process exit into `0` (Normal), `1` (Error), or `2` (Slow).
/// Returns `-1` on invalid flags or negative lengths/ticks.
///
/// # Safety
/// `out_detail_source` must be null or valid for writing a `u8`.
/// `out_detail_max_chars` must be null or valid for writing an `i32`.
#[no_mangle]
pub unsafe extern "C" fn spanky_proc_classify_exit(
    exit_code: i32,
    elapsed_ticks: i64,
    log_non_zero_as_error: u8,
    stderr_len: i32,
    stdout_len: i32,
    out_detail_source: *mut u8,
    out_detail_max_chars: *mut i32,
) -> i32 {
    std::panic::catch_unwind(|| {
        if log_non_zero_as_error > 1 {
            return -1;
        }
        let Some((class, source, max_chars)) = classify_exit(
            exit_code,
            elapsed_ticks,
            log_non_zero_as_error != 0,
            stderr_len,
            stdout_len,
        ) else {
            return -1;
        };
        if !out_detail_source.is_null() {
            *out_detail_source = source;
        }
        if !out_detail_max_chars.is_null() {
            *out_detail_max_chars = max_chars;
        }
        class
    })
    .unwrap_or(-1)
}

/// Classifies an `OperationCanceledException` into `1` (`TimeoutException`) or `0` (rethrow cancel).
/// Returns `-1` on invalid flag values (`> 1`).
#[no_mangle]
pub extern "C" fn spanky_proc_classify_cancellation(
    caller_canceled: u8,
    has_timeout: u8,
    linked_canceled: u8,
    is_queue_stage: u8,
) -> i32 {
    std::panic::catch_unwind(|| {
        if caller_canceled > 1 || has_timeout > 1 || linked_canceled > 1 || is_queue_stage > 1 {
            return -1;
        }
        i32::from(classify_cancellation(
            caller_canceled != 0,
            has_timeout != 0,
            linked_canceled != 0,
            is_queue_stage != 0,
        ))
    })
    .unwrap_or(-1)
}

/// Evaluates whether process telemetry logging is enabled based on sentinel freshness
/// (<= 15 minutes) or `SPANKY_PROCESS_TELEMETRY == "1"`.
/// Returns `1` (enabled), `0` (disabled), or `-1` on invalid input.
///
/// # Safety
/// `env_value` must be null or a valid NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_proc_is_telemetry_enabled(
    sentinel_exists: u8,
    sentinel_write_utc_ticks: i64,
    now_utc_ticks: i64,
    env_value: *const u16,
) -> i32 {
    std::panic::catch_unwind(|| {
        if sentinel_exists > 1 {
            return -1;
        }
        let Some(env_str) = bounded_utf16_or_empty(env_value, MAX_ENV_UNITS) else {
            return -1;
        };
        i32::from(is_telemetry_enabled(
            sentinel_exists != 0,
            sentinel_write_utc_ticks,
            now_utc_ticks,
            &env_str,
        ))
    })
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn to_wide(s: &str) -> Vec<u16> {
        s.encode_utf16().chain(std::iter::once(0)).collect()
    }

    #[test]
    fn concurrency_and_trusted_tools() {
        assert_eq!(spanky_proc_concurrency_limit(0), 4);
        assert_eq!(spanky_proc_concurrency_limit(4), 4);
        assert_eq!(spanky_proc_concurrency_limit(10), 5);
        assert_eq!(spanky_proc_concurrency_limit(16), 6);
        assert_eq!(spanky_proc_concurrency_limit(64), 6);

        assert!(is_trusted_windows_tool("cmd.exe", false));
        assert!(is_trusted_windows_tool("POWERSHELL.EXE", false));
        assert!(!is_trusted_windows_tool(
            r"C:\Windows\System32\cmd.exe",
            false
        ));
        assert!(is_trusted_windows_tool(
            r"C:\Windows\System32\cmd.exe",
            true
        ));
        assert!(!is_trusted_windows_tool("notepad.exe", true));
    }

    #[test]
    fn trusted_path_and_argument_hardening() {
        let sys32 = r"C:\Windows\System32";
        assert_eq!(
            resolve_trusted_path("cmd.exe", sys32).as_deref(),
            Some(r"C:\Windows\System32\cmd.exe")
        );
        assert_eq!(
            resolve_trusted_path("powershell.exe", sys32).as_deref(),
            Some(r"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe")
        );
        assert_eq!(resolve_trusted_path(r"C:\Custom\cmd.exe", sys32), None);
        assert_eq!(resolve_trusted_path("custom.exe", sys32), None);

        assert_eq!(
            harden_arguments(r"C:\Windows\System32\cmd.exe", "/C echo hi").as_deref(),
            Some("/D /C echo hi")
        );
        assert_eq!(
            harden_arguments(r"C:\Windows\System32\cmd.exe", "  /d /c echo hi"),
            None
        );
        assert_eq!(
            harden_arguments(r"C:\Windows\System32\powershell.exe", "-NoProfile"),
            None
        );

        let (path, is_ps) = build_hardened_path(
            r"C:\Windows",
            r"C:\Windows\System32",
            r"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe",
        );
        assert!(is_ps);
        assert_eq!(
            path,
            r"C:\Windows\System32;C:\Windows;C:\Windows\System32\Wbem;C:\Windows\System32\WindowsPowerShell\v1.0"
        );
    }

    #[test]
    fn bounded_append_exit_and_cancellation_classification() {
        assert_eq!(
            bounded_append_plan(0, 10, 2, 100),
            Some((APPEND_ACTION_LINE, 10))
        );
        assert_eq!(
            bounded_append_plan(95, 10, 2, 100),
            Some((APPEND_ACTION_TRUNCATED, 5))
        );
        assert_eq!(
            bounded_append_plan(100, 10, 2, 100),
            Some((APPEND_ACTION_SKIP, 0))
        );
        assert_eq!(bounded_append_plan(-1, 10, 2, 100), None);

        assert_eq!(
            classify_exit(1, 5_000_000, true, 25, 0),
            Some((EXIT_CLASS_ERROR, DETAIL_SOURCE_STDERR, 1200))
        );
        assert_eq!(
            classify_exit(1, 5_000_000, true, 0, 42),
            Some((EXIT_CLASS_ERROR, DETAIL_SOURCE_STDOUT, 1200))
        );
        assert_eq!(
            classify_exit(1, 25_000_000, false, 10, 10),
            Some((EXIT_CLASS_SLOW, DETAIL_SOURCE_NONE, 0))
        );
        assert_eq!(
            classify_exit(0, 20_000_000, true, 0, 10),
            Some((EXIT_CLASS_NORMAL, DETAIL_SOURCE_NONE, 0))
        );
        assert_eq!(
            classify_exit(0, 20_000_001, true, 0, 10),
            Some((EXIT_CLASS_SLOW, DETAIL_SOURCE_NONE, 0))
        );

        assert!(classify_cancellation(false, true, true, true));
        assert!(!classify_cancellation(false, true, false, true));
        assert!(!classify_cancellation(true, true, true, true));
        assert!(classify_cancellation(false, true, false, false));
        assert!(!classify_cancellation(false, false, true, false));
    }

    #[test]
    fn telemetry_and_ffi_roundtrips() {
        let now: i64 = 638_000_000_000_000_000;
        assert!(is_telemetry_enabled(true, now - 1000, now, ""));
        assert!(!is_telemetry_enabled(
            true,
            now - TELEMETRY_SENTINEL_MAX_AGE_TICKS - 1,
            now,
            ""
        ));
        assert!(is_telemetry_enabled(false, 0, now, "1"));
        assert!(!is_telemetry_enabled(false, 0, now, "0"));

        unsafe {
            let cmd = to_wide("cmd.exe");
            let sys32 = to_wide(r"C:\Windows\System32");
            let mut req = 99u8;
            let mut tiny = [0u8; 4];
            let need = spanky_proc_resolve_trusted_path_utf8(
                cmd.as_ptr(),
                sys32.as_ptr(),
                tiny.as_mut_ptr(),
                tiny.len(),
                &mut req,
            );
            assert!(need <= -2);
            assert_eq!(req, 1);

            let mut buf = vec![0u8; (-need) as usize];
            let written = spanky_proc_resolve_trusted_path_utf8(
                cmd.as_ptr(),
                sys32.as_ptr(),
                buf.as_mut_ptr(),
                buf.len(),
                &mut req,
            );
            assert_eq!(
                std::str::from_utf8(&buf[..written as usize]).ok(),
                Some(r"C:\Windows\System32\cmd.exe")
            );

            let args = to_wide("/C echo ok");
            let mut modified = 99u8;
            let mut arg_buf = vec![0u8; 64];
            let arg_len = spanky_proc_harden_arguments_utf8(
                cmd.as_ptr(),
                args.as_ptr(),
                arg_buf.as_mut_ptr(),
                arg_buf.len(),
                &mut modified,
            );
            assert_eq!(modified, 1);
            assert_eq!(
                std::str::from_utf8(&arg_buf[..arg_len as usize]).ok(),
                Some("/D /C echo ok")
            );

            let mut copy_len = -1i32;
            assert_eq!(
                spanky_proc_bounded_append_plan(10, 5, 2, 100, &mut copy_len),
                1
            );
            assert_eq!(copy_len, 5);

            let mut src = 99u8;
            let mut max_c = -1i32;
            assert_eq!(
                spanky_proc_classify_exit(5, 100, 1, 12, 0, &mut src, &mut max_c),
                1
            );
            assert_eq!(src, DETAIL_SOURCE_STDERR);
            assert_eq!(max_c, 1200);
            assert_eq!(
                spanky_proc_classify_exit(5, 100, 2, 12, 0, &mut src, &mut max_c),
                -1
            );

            assert_eq!(spanky_proc_classify_cancellation(0, 1, 1, 1), 1);
            assert_eq!(spanky_proc_classify_cancellation(2, 1, 1, 1), -1);

            let one = to_wide("1");
            assert_eq!(spanky_proc_is_telemetry_enabled(0, 0, now, one.as_ptr()), 1);
            assert_eq!(
                spanky_proc_is_telemetry_enabled(2, 0, now, one.as_ptr()),
                -1
            );
        }
    }
}
