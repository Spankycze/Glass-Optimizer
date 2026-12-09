use super::buffer::write_utf8_buffer;
use super::*;
use crate::bounded_utf16_or_empty;

pub(super) fn regex_whitespace(ch: char) -> bool {
    matches!(
        ch,
        '\t'..='\r'
            | ' '
            | '\u{0085}'
            | '\u{00a0}'
            | '\u{1680}'
            | '\u{2000}'..='\u{200a}'
            | '\u{2028}'
            | '\u{2029}'
            | '\u{202f}'
            | '\u{205f}'
            | '\u{3000}'
    )
}

pub(super) fn sanitize_module_name(raw: &str) -> (String, bool) {
    let safe = raw.replace('\'', "''").trim().to_string();
    let is_winget_client = safe.eq_ignore_ascii_case("Microsoft.WinGet.Client");
    (safe, is_winget_client)
}

/// Parses `name|version` lines from pwsh managed-module inventory into `name\tversion\t1|0\n`.
/// Returns `None` if any parsed field contains a tab character (caller falls back to C#).
pub(super) fn parse_module_inventory(raw: &str) -> Option<String> {
    let cleaned = raw.replace('\r', "");
    let mut out = String::new();
    for line in cleaned.split('\n') {
        if line.is_empty() {
            continue;
        }
        let (name_raw, ver_raw) = match line.split_once('|') {
            Some((n, v)) => (n, v),
            None => (line, ""),
        };
        let name = name_raw.trim();
        let ver = ver_raw.trim();
        if name.contains('\t') || ver.contains('\t') {
            return None;
        }
        let installed = u8::from(!ver.is_empty());
        out.push_str(name);
        out.push('\t');
        out.push_str(ver);
        out.push('\t');
        out.push(if installed == 1 { '1' } else { '0' });
        out.push('\n');
    }
    Some(out)
}

/// Sanitizes a PowerShell module resource name (escapes `'` -> `''`, trims whitespace)
/// and classifies whether it is `Microsoft.WinGet.Client`.
/// Returns UTF-8 byte length `>= 0` (0 means empty/invalid name), `<= -2` for required buffer size,
/// or `-1` on invalid input/error.
///
/// # Safety
/// `name` must be null or a valid NUL-terminated UTF-16 string.
/// `out_buf` must be null or valid for `out_cap` writable bytes.
/// `out_is_winget_client` must be null or valid for writing a `u8`.
#[no_mangle]
pub unsafe extern "C" fn spanky_ps_sanitize_module_name_utf8(
    name: *const u16,
    out_buf: *mut u8,
    out_cap: usize,
    out_is_winget_client: *mut u8,
) -> isize {
    std::panic::catch_unwind(|| {
        let Some(raw) = bounded_utf16_or_empty(name, MAX_NAME_UNITS) else {
            return -1;
        };
        let (safe, is_winget) = sanitize_module_name(&raw);
        if !out_is_winget_client.is_null() {
            *out_is_winget_client = u8::from(is_winget);
        }
        write_utf8_buffer(&safe, out_buf, out_cap)
    })
    .unwrap_or(-1)
}

/// Parses `name|version` lines from pwsh managed module inventory into `name\tversion\t1|0\n`.
/// Returns byte length `>= 0` on success, `<= -2` for required buffer size, or `-1` on error.
///
/// # Safety
/// When `raw_len > 0`, `raw_utf8` must be valid for reads of `raw_len` bytes.
/// `out_buf` must be null or valid for `out_cap` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_ps_parse_module_inventory_utf8(
    raw_utf8: *const u8,
    raw_len: usize,
    out_buf: *mut u8,
    out_cap: usize,
) -> isize {
    std::panic::catch_unwind(|| {
        if raw_len > MAX_INVENTORY_BYTES {
            return -1;
        }
        let raw = if raw_len == 0 {
            ""
        } else {
            if raw_utf8.is_null() {
                return -1;
            }
            let slice = std::slice::from_raw_parts(raw_utf8, raw_len);
            match std::str::from_utf8(slice) {
                Ok(s) => s,
                Err(_) => return -1,
            }
        };
        let Some(formatted) = parse_module_inventory(raw) else {
            return -1;
        };
        write_utf8_buffer(&formatted, out_buf, out_cap)
    })
    .unwrap_or(-1)
}
