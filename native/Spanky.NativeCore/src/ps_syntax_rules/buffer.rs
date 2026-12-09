use crate::net_semantics::is_cs_whitespace;

/// Writes a NUL-terminated UTF-8 string into `out_buf`.
/// Returns byte count `>= 0` on success, or `<= -2` indicating the required buffer capacity
/// (keeping `-1` exclusively reserved for errors/fallbacks).
///
/// # Safety
/// When `out_buf` is non-null, it must be valid for writes of `out_cap` bytes.
pub(super) unsafe fn write_utf8_buffer(text: &str, out_buf: *mut u8, out_cap: usize) -> isize {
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

pub(super) fn parse_flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

pub(super) fn trim_cs_whitespace(text: &str) -> &str {
    text.trim_matches(is_cs_whitespace)
}
