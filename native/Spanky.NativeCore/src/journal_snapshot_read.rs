//! Strict Unicode decoding and bounded snapshot reads for `AiJournalSnapshotReadPolicy`.
//!
//! Never substitutes malformed bytes or lone surrogates with U+FFFD:
//! damaged ownership records must fail closed rather than silently mutating
//! a Windows service, task, or driver identity.

use std::fs::OpenOptions;
use std::io::Read;
use std::os::windows::fs::OpenOptionsExt;
use std::panic::catch_unwind;

use crate::read_bounded_utf16;

const MAX_PATH_UNITS: usize = 32_767;
const FILE_SHARE_READ_WRITE_DELETE: u32 = 0x0000_0007;
const FILE_FLAG_SEQUENTIAL_SCAN: u32 = 0x0800_0000;

pub const RC_OK: i32 = 0;
pub const RC_INVALID_ARG: i32 = -1;
pub const RC_BUFFER_TOO_SMALL: i32 = -2;
pub const RC_MALFORMED_UNICODE: i32 = -3;
pub const RC_OUT_OF_BOUNDS: i32 = -4;
pub const RC_IO_ERROR: i32 = -5;

/// Decodes raw journal bytes with strict BOM detection (UTF-32 LE/BE,
/// UTF-16 LE/BE, UTF-8 BOM, or raw UTF-8) into a validated UTF-8 `String`.
/// Any truncated code unit, orphan surrogate, out-of-range scalar, or invalid
/// UTF-8 sequence returns `None`.
pub(crate) fn decode_journal_bytes_strict(bytes: &[u8]) -> Option<String> {
    if bytes.len() >= 4 && bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == 0x00 && bytes[3] == 0x00 {
        return decode_utf32_strict(&bytes[4..], true);
    }
    if bytes.len() >= 4 && bytes[0] == 0x00 && bytes[1] == 0x00 && bytes[2] == 0xFE && bytes[3] == 0xFF {
        return decode_utf32_strict(&bytes[4..], false);
    }
    if bytes.len() >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE {
        return decode_utf16_strict(&bytes[2..], true);
    }
    if bytes.len() >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF {
        return decode_utf16_strict(&bytes[2..], false);
    }
    let slice = if bytes.len() >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF {
        &bytes[3..]
    } else {
        bytes
    };
    std::str::from_utf8(slice).ok().map(str::to_owned)
}

fn decode_utf16_strict(bytes: &[u8], little_endian: bool) -> Option<String> {
    if bytes.len() % 2 != 0 {
        return None;
    }
    let mut units = Vec::with_capacity(bytes.len() / 2);
    for chunk in bytes.chunks_exact(2) {
        let pair = [chunk[0], chunk[1]];
        let unit = if little_endian {
            u16::from_le_bytes(pair)
        } else {
            u16::from_be_bytes(pair)
        };
        units.push(unit);
    }
    String::from_utf16(&units).ok()
}

fn decode_utf32_strict(bytes: &[u8], little_endian: bool) -> Option<String> {
    if bytes.len() % 4 != 0 {
        return None;
    }
    let mut out = String::with_capacity(bytes.len() / 4);
    for chunk in bytes.chunks_exact(4) {
        let quad = [chunk[0], chunk[1], chunk[2], chunk[3]];
        let scalar = if little_endian {
            u32::from_le_bytes(quad)
        } else {
            u32::from_be_bytes(quad)
        };
        let ch = char::from_u32(scalar)?;
        out.push(ch);
    }
    Some(out)
}

unsafe fn write_utf8_result(
    text: &str,
    out_buf: *mut u8,
    out_cap: usize,
    out_len: *mut usize,
) -> i32 {
    let bytes = text.as_bytes();
    *out_len = bytes.len();
    if bytes.is_empty() {
        return RC_OK;
    }
    if out_buf.is_null() || out_cap < bytes.len() {
        return RC_BUFFER_TOO_SMALL;
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), out_buf, bytes.len());
    RC_OK
}

#[no_mangle]
pub unsafe extern "C" fn spanky_journal_decode_strict_utf8(
    input: *const u8,
    input_len: usize,
    out_buf: *mut u8,
    out_cap: usize,
    out_len: *mut usize,
) -> i32 {
    catch_unwind(|| {
        if out_len.is_null() || (input_len > 0 && input.is_null()) {
            return RC_INVALID_ARG;
        }
        let slice = if input_len == 0 {
            &[]
        } else {
            std::slice::from_raw_parts(input, input_len)
        };
        let Some(decoded) = decode_journal_bytes_strict(slice) else {
            *out_len = 0;
            return RC_MALFORMED_UNICODE;
        };
        write_utf8_result(&decoded, out_buf, out_cap, out_len)
    })
    .unwrap_or(RC_INVALID_ARG)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_journal_read_bounded_utf8(
    path: *const u16,
    max_bytes: i64,
    out_buf: *mut u8,
    out_cap: usize,
    out_len: *mut usize,
) -> i32 {
    catch_unwind(|| {
        if out_len.is_null() || max_bytes < 0 {
            return RC_INVALID_ARG;
        }
        let Some(path_str) = read_bounded_utf16(path, MAX_PATH_UNITS) else {
            return RC_INVALID_ARG;
        };
        let mut file = match OpenOptions::new()
            .read(true)
            .share_mode(FILE_SHARE_READ_WRITE_DELETE)
            .custom_flags(FILE_FLAG_SEQUENTIAL_SCAN)
            .open(&path_str)
        {
            Ok(f) => f,
            Err(_) => {
                *out_len = 0;
                return RC_IO_ERROR;
            }
        };
        let Ok(meta) = file.metadata() else {
            *out_len = 0;
            return RC_IO_ERROR;
        };
        let size = meta.len();
        if size > max_bytes as u64 || size > usize::MAX as u64 {
            *out_len = 0;
            return RC_OUT_OF_BOUNDS;
        }
        let mut raw = vec![0u8; size as usize];
        if file.read_exact(&mut raw).is_err() {
            *out_len = 0;
            return RC_IO_ERROR;
        }
        let Some(decoded) = decode_journal_bytes_strict(&raw) else {
            *out_len = 0;
            return RC_MALFORMED_UNICODE;
        };
        write_utf8_result(&decoded, out_buf, out_cap, out_len)
    })
    .unwrap_or(RC_INVALID_ARG)
}

#[no_mangle]
pub extern "C" fn spanky_journal_can_reuse_rejected(
    rejected_exists: u8,
    rejected_length: i64,
    rejected_ticks: i64,
    current_exists: u8,
    current_length: i64,
    current_ticks: i64,
    last_attempt_ticks: i64,
    now_ticks: i64,
    ttl_ticks: i64,
) -> i32 {
    let same_stamp = (rejected_exists != 0) == (current_exists != 0)
        && rejected_length == current_length
        && rejected_ticks == current_ticks;
    if !same_stamp || now_ticks < last_attempt_ticks || ttl_ticks <= 0 {
        return 0;
    }
    match now_ticks.checked_sub(last_attempt_ticks) {
        Some(elapsed) if elapsed < ttl_ticks => 1,
        _ => 0,
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn decodes_all_valid_utf_encodings_strictly() {
        let fixture = "[\"služba\"]";
        let utf8 = fixture.as_bytes().to_vec();
        let mut utf8_bom = vec![0xEF, 0xBB, 0xBF];
        utf8_bom.extend_from_slice(&utf8);

        let mut utf16_le = vec![0xFF, 0xFE];
        for u in fixture.encode_utf16() {
            utf16_le.extend_from_slice(&u.to_le_bytes());
        }
        let mut utf16_be = vec![0xFE, 0xFF];
        for u in fixture.encode_utf16() {
            utf16_be.extend_from_slice(&u.to_be_bytes());
        }
        let mut utf32_le = vec![0xFF, 0xFE, 0x00, 0x00];
        for ch in fixture.chars() {
            utf32_le.extend_from_slice(&(ch as u32).to_le_bytes());
        }
        let mut utf32_be = vec![0x00, 0x00, 0xFE, 0xFF];
        for ch in fixture.chars() {
            utf32_be.extend_from_slice(&(ch as u32).to_be_bytes());
        }

        for case in [utf8, utf8_bom, utf16_le, utf16_be, utf32_le, utf32_be] {
            assert_eq!(decode_journal_bytes_strict(&case).as_deref(), Some(fixture));
        }
    }

    #[test]
    fn rejects_malformed_sequences_and_orphan_surrogates() {
        let malformed: &[&[u8]] = &[
            &[0x5B, 0x22, 0xC3, 0x28, 0x22, 0x5D],       // invalid utf8 continuation
            &[0x5B, 0xE2, 0x82],                         // truncated utf8
            &[0xFF, 0xFE, 0x00, 0xD8],                   // utf16-le orphan surrogate
            &[0xFE, 0xFF, 0xD8, 0x00],                   // utf16-be orphan surrogate
            &[0xFF, 0xFE, 0x41],                         // utf16-le odd length
            &[0xFF, 0xFE, 0, 0, 0, 0, 0x11, 0],          // utf32-le > U+10FFFF
            &[0, 0, 0xFE, 0xFF, 0, 0x11, 0, 0],          // utf32-be > U+10FFFF
            &[0xFF, 0xFE, 0, 0, 0x5B],                   // utf32 truncated
        ];
        for case in malformed {
            assert!(decode_journal_bytes_strict(case).is_none());
        }
    }

    #[test]
    fn ffi_bounded_read_enforces_limit_and_strict_decoding() {
        let temp = std::env::temp_dir().join(format!(
            "spanky-journal-test-{}.json",
            std::process::id()
        ));
        let path_w: Vec<u16> = temp
            .to_string_lossy()
            .encode_utf16()
            .chain(std::iter::once(0))
            .collect();

        std::fs::write(&temp, "[\"služba\"]").unwrap();
        let mut needed = 0usize;
        let rc = unsafe {
            spanky_journal_read_bounded_utf8(path_w.as_ptr(), 1024, std::ptr::null_mut(), 0, &mut needed)
        };
        assert_eq!(rc, RC_BUFFER_TOO_SMALL);
        assert_eq!(needed, "[\"služba\"]".len());

        let mut buf = vec![0u8; needed];
        let mut written = 0usize;
        let rc = unsafe {
            spanky_journal_read_bounded_utf8(path_w.as_ptr(), 1024, buf.as_mut_ptr(), buf.len(), &mut written)
        };
        assert_eq!(rc, RC_OK);
        assert_eq!(std::str::from_utf8(&buf[..written]).unwrap(), "[\"služba\"]");

        // Enforce out-of-bounds limit.
        let rc_oob = unsafe {
            spanky_journal_read_bounded_utf8(path_w.as_ptr(), 4, buf.as_mut_ptr(), buf.len(), &mut written)
        };
        assert_eq!(rc_oob, RC_OUT_OF_BOUNDS);

        // Enforce strict unicode rejection.
        std::fs::write(&temp, [0x5B, 0xE2, 0x82]).unwrap();
        let rc_bad = unsafe {
            spanky_journal_read_bounded_utf8(path_w.as_ptr(), 1024, buf.as_mut_ptr(), buf.len(), &mut written)
        };
        assert_eq!(rc_bad, RC_MALFORMED_UNICODE);

        let _ = std::fs::remove_file(&temp);
    }

    #[test]
    fn reuse_rejected_respects_stamp_and_ttl() {
        let ttl = 150_000_000i64; // 15s in 100ns ticks
        assert_eq!(spanky_journal_can_reuse_rejected(1, 100, 500, 1, 100, 500, 1000, 1000 + ttl - 1, ttl), 1);
        assert_eq!(spanky_journal_can_reuse_rejected(1, 100, 500, 1, 100, 500, 1000, 1000 + ttl, ttl), 0);
        assert_eq!(spanky_journal_can_reuse_rejected(1, 100, 500, 1, 101, 500, 1000, 1001, ttl), 0);
        assert_eq!(spanky_journal_can_reuse_rejected(1, 100, 500, 1, 100, 500, 1000, 999, ttl), 0);
    }
}
