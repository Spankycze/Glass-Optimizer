//! FFI exports: the trusted endpoint path check and the two-step UTF-8 journal parse.

use std::panic::catch_unwind;

use crate::read_bounded_utf16_units;

use super::buffer::write_utf8_buffer;
use super::codes::{JOURNAL_ERR_OVERSIZED, JOURNAL_OK};
use super::endpoint::is_trusted_endpoint_path;
use super::journal::{parse_journal_bytes, MAX_JOURNAL_BYTES};

const MAX_PATH_UNITS: usize = 1024;

#[no_mangle]
pub extern "C" fn spanky_audio_is_trusted_endpoint_path(path: *const u16) -> i32 {
    catch_unwind(|| {
        if path.is_null() {
            return 0;
        }
        // SAFETY: caller provides null or a NUL-terminated UTF-16 string.
        let Some(units) = (unsafe { read_bounded_utf16_units(path, MAX_PATH_UNITS) }) else {
            return -1;
        };
        let text = String::from_utf16_lossy(&units);
        i32::from(is_trusted_endpoint_path(&text))
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_audio_parse_journal_utf8(
    input: *const u8,
    input_len: usize,
    allow_utf8_bom: u8,
    out_buf: *mut u8,
    out_cap: usize,
    out_status: *mut i32,
) -> isize {
    catch_unwind(|| {
        if out_status.is_null() || allow_utf8_bom > 1 {
            return -1;
        }
        // SAFETY: `out_status` is verified non-null.
        unsafe {
            *out_status = -1;
        }
        if input_len > MAX_JOURNAL_BYTES {
            // SAFETY: `out_status` is verified non-null.
            unsafe {
                *out_status = JOURNAL_ERR_OVERSIZED;
            }
            return 0;
        }
        let bytes = if input_len == 0 {
            &[]
        } else {
            if input.is_null() {
                return -1;
            }
            // SAFETY: `input` is non-null and valid for `input_len` readable bytes.
            unsafe { std::slice::from_raw_parts(input, input_len) }
        };

        match parse_journal_bytes(bytes, allow_utf8_bom == 1) {
            Ok(tsv) => {
                // SAFETY: `out_status` is verified non-null.
                unsafe {
                    *out_status = JOURNAL_OK;
                }
                // SAFETY: `write_utf8_buffer` validates `out_buf` and `out_cap`.
                unsafe { write_utf8_buffer(&tsv, out_buf, out_cap) }
            }
            Err(status) => {
                // SAFETY: `out_status` is verified non-null.
                unsafe {
                    *out_status = status;
                }
                0
            }
        }
    })
    .unwrap_or(-1)
}
