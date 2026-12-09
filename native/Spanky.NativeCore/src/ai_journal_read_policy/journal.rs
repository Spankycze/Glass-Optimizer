use super::encoding::*;
use super::*;

pub(super) fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

pub(super) fn split_items<'a>(text: &'a str, item_count: usize) -> Option<Vec<&'a str>> {
    if item_count == 0 {
        return if text.is_empty() {
            Some(Vec::new())
        } else {
            None
        };
    }
    let items: Vec<&'a str> = text.split('\n').collect();
    if items.len() != item_count {
        return None;
    }
    Some(items)
}

#[no_mangle]
pub extern "C" fn spanky_ai_journal_can_reuse_rejected(
    stamps_equal: u8,
    last_attempt_ticks: i64,
    now_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        let Some(equal) = flag(stamps_equal) else {
            return -1;
        };
        if !(0..=MAX_DATE_TICKS).contains(&last_attempt_ticks)
            || !(0..=MAX_DATE_TICKS).contains(&now_ticks)
        {
            return -1;
        }
        i32::from(
            equal
                && now_ticks >= last_attempt_ticks
                && (now_ticks - last_attempt_ticks) < REJECTED_CACHE_TTL_TICKS,
        )
    })
    .unwrap_or(-1)
}

/// # Safety
/// `input` must be valid for `input_len` readable bytes when `input_len > 0`;
/// `out_utf8` must be valid for `out_cap` writable bytes when non-null;
/// `out_len` must be non-null and aligned for `usize`.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_journal_decode_strict_utf8(
    input: *const u8,
    input_len: usize,
    out_utf8: *mut u8,
    out_cap: usize,
    out_len: *mut usize,
) -> i32 {
    catch_unwind(|| {
        if out_len.is_null() || !out_len.is_aligned() || input_len > MAX_JOURNAL_FILE_BYTES {
            return -1;
        }
        if input_len > 0 && input.is_null() {
            return -1;
        }
        // SAFETY: `input` is non-null when `input_len > 0` and valid for `input_len` bytes.
        let bytes = if input_len == 0 {
            &[][..]
        } else {
            unsafe { std::slice::from_raw_parts(input, input_len) }
        };

        let Some(decoded) = decode_journal_bytes_strict(bytes) else {
            // SAFETY: `out_len` is verified non-null and aligned.
            unsafe {
                *out_len = 0;
            }
            return JOURNAL_DECODE_MALFORMED_UNICODE;
        };

        let required = decoded.len();
        // SAFETY: `out_len` is verified non-null and aligned.
        unsafe {
            *out_len = required;
        }
        if required == 0 {
            return JOURNAL_DECODE_OK;
        }
        if out_utf8.is_null() || out_cap < required {
            return JOURNAL_DECODE_BUFFER_TOO_SMALL;
        }
        // SAFETY: `out_utf8` is non-null and has at least `required` writable bytes.
        unsafe {
            std::ptr::copy_nonoverlapping(decoded.as_ptr(), out_utf8, required);
        }
        JOURNAL_DECODE_OK
    })
    .unwrap_or(-1)
}
