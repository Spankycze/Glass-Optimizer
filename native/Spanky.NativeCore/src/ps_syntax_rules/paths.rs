//! Windows `PATH` candidate normalization, and its FFI entry point.

use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::{bounded_utf16_or_empty, SEPARATOR};

use super::buffer::write_utf8_buffer;
use super::trim_cs_whitespace;

const MAX_PATH_ENV_UNITS: usize = 65_536;
const MAX_FILENAME_UNITS: usize = 512;

fn has_invalid_windows_path_chars(segment: &str) -> bool {
    segment
        .chars()
        .any(|c| (c as u32) < 0x20 || matches!(c, '<' | '>' | '|' | '"'))
}

fn extract_path_candidates(path_env: &str, file_name: &str) -> String {
    if trim_cs_whitespace(path_env).is_empty() || trim_cs_whitespace(file_name).is_empty() {
        return String::new();
    }
    if has_invalid_windows_path_chars(file_name) {
        return String::new();
    }
    let mut output = String::new();
    for raw_dir in path_env.split(';') {
        if raw_dir.is_empty() {
            continue;
        }
        let trimmed = trim_cs_whitespace(raw_dir).trim_matches('"');
        if trimmed.is_empty() || has_invalid_windows_path_chars(trimmed) {
            continue;
        }
        if !output.is_empty() {
            output.push('\n');
        }
        output.push_str(trimmed);
        if !trimmed.ends_with(SEPARATOR) && !trimmed.ends_with('/') {
            output.push(SEPARATOR);
        }
        output.push_str(file_name);
    }
    output
}

/// Normalizes a Windows `PATH` environment string and emits `\n`-delimited candidate file paths.
///
/// Returns `>= 0` bytes written, `<= -2` for required buffer capacity, or `-1` on invalid input.
///
/// # Safety
/// `path_env` and `file_name` must each be null or a valid NUL-terminated UTF-16 string.
/// When `out_buf` is non-null, it must be writable for `out_cap` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_ps_extract_path_candidates_utf8(
    path_env: *const u16,
    file_name: *const u16,
    out_buf: *mut u8,
    out_cap: usize,
) -> isize {
    catch_unwind(AssertUnwindSafe(|| {
        let Some(path_str) = bounded_utf16_or_empty(path_env, MAX_PATH_ENV_UNITS) else {
            return -1;
        };
        let Some(file_str) = bounded_utf16_or_empty(file_name, MAX_FILENAME_UNITS) else {
            return -1;
        };
        let candidates = extract_path_candidates(&path_str, &file_str);
        write_utf8_buffer(&candidates, out_buf, out_cap)
    }))
    .unwrap_or(-1)
}
