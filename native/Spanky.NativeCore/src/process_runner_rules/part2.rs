use super::*;
use super::part1::*;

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
