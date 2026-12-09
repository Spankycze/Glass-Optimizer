//! Classification of `pwsh.exe` parser process output, and its FFI entry point.

use std::panic::{catch_unwind, AssertUnwindSafe};

use super::buffer::write_utf8_buffer;
use super::trim_cs_whitespace;
use super::{PS_PWSH_PARSE_OK, PS_PWSH_PARSE_PROCESS_FAILED, PS_PWSH_PARSE_SYNTAX_INVALID};

const MAX_OUTPUT_BYTES: usize = 2 * 1024 * 1024;

const PWSH_PARSE_OK_MARKER: &str = "SPANKY_PARSE_OK";

fn parse_flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

fn classify_pwsh_parse_output(success: bool, stdout: &str, stderr: &str) -> (i32, String) {
    if !success {
        return (
            PS_PWSH_PARSE_PROCESS_FAILED,
            format!("PowerShell 7 parser failed: {}", trim_cs_whitespace(stderr)),
        );
    }
    let trimmed = trim_cs_whitespace(stdout);
    if trimmed == PWSH_PARSE_OK_MARKER {
        (PS_PWSH_PARSE_OK, String::new())
    } else {
        (
            PS_PWSH_PARSE_SYNTAX_INVALID,
            format!("PowerShell script syntax invalid: {trimmed}"),
        )
    }
}

/// Classifies `pwsh.exe` parse process output into OK / process-failed / syntax-invalid.
///
/// Writes `out_status` (`0` = OK, `1` = process failed, `2` = syntax invalid) and any error
/// message into `out_msg_buf`. Returns `>= 0` bytes written, `<= -2` for required capacity,
/// or `-1` on invalid FFI arguments or panic.
///
/// # Safety
/// `out_status` must be non-null and aligned. Input slices must be valid for their lengths
/// when non-zero; `out_msg_buf` must be writable for `out_msg_cap` bytes when non-null.
#[no_mangle]
pub unsafe extern "C" fn spanky_ps_classify_pwsh_parse_output_utf8(
    success: u8,
    stdout_utf8: *const u8,
    stdout_len: usize,
    stderr_utf8: *const u8,
    stderr_len: usize,
    out_msg_buf: *mut u8,
    out_msg_cap: usize,
    out_status: *mut i32,
) -> isize {
    catch_unwind(AssertUnwindSafe(|| {
        if out_status.is_null() || !out_status.is_aligned() {
            return -1;
        }
        let Some(success) = parse_flag(success) else {
            return -1;
        };
        if stdout_len > MAX_OUTPUT_BYTES || stderr_len > MAX_OUTPUT_BYTES {
            return -1;
        }
        let stdout_slice = if stdout_len == 0 {
            &[]
        } else if stdout_utf8.is_null() {
            return -1;
        } else {
            std::slice::from_raw_parts(stdout_utf8, stdout_len)
        };
        let stderr_slice = if stderr_len == 0 {
            &[]
        } else if stderr_utf8.is_null() {
            return -1;
        } else {
            std::slice::from_raw_parts(stderr_utf8, stderr_len)
        };
        let Ok(stdout) = std::str::from_utf8(stdout_slice) else {
            return -1;
        };
        let Ok(stderr) = std::str::from_utf8(stderr_slice) else {
            return -1;
        };

        let (status, message) = classify_pwsh_parse_output(success, stdout, stderr);
        *out_status = status;
        if status == PS_PWSH_PARSE_OK {
            if !out_msg_buf.is_null() && out_msg_cap > 0 {
                *out_msg_buf = 0;
            }
            0
        } else {
            write_utf8_buffer(&message, out_msg_buf, out_msg_cap)
        }
    }))
    .unwrap_or(-1)
}
