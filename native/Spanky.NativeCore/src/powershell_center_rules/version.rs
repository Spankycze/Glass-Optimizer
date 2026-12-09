//! First declared `ModuleVersion` in UTF-8 `.psd1` manifest text.

use std::panic::catch_unwind;

use super::buffer::write_utf8_buffer;

const MAX_MANIFEST_BYTES: usize = 4 * 1024 * 1024;

fn regex_whitespace(ch: char) -> bool {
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

fn parse_version_token(input: &str) -> Option<&str> {
    let bytes = input.as_bytes();
    let mut i = 0usize;
    let mut parts = 0usize;

    loop {
        let part_start = i;
        while i < bytes.len() && bytes[i].is_ascii_digit() {
            i += 1;
        }
        if i == part_start {
            return None;
        }
        parts += 1;
        if parts > 4 {
            return None;
        }
        if i < bytes.len() && bytes[i] == b'.' {
            i += 1;
            continue;
        }
        break;
    }

    if (2..=4).contains(&parts) && i < bytes.len() && matches!(bytes[i], b'\'' | b'"') {
        Some(&input[..i])
    } else {
        None
    }
}

/// Parses `^\s*ModuleVersion\s*=\s*['"](?<version>\d+(?:\.\d+){1,3})['"]`
/// (case-insensitive, multiline, culture-invariant), returning the first match.
pub(super) fn parse_declared_module_version(text: &str) -> Option<&str> {
    const KEYWORD: &[u8] = b"ModuleVersion";
    let text = text.strip_prefix('\u{feff}').unwrap_or(text);
    let mut line_start = 0usize;

    while line_start <= text.len() {
        let rest = &text[line_start..];
        let trimmed = rest.trim_start_matches(regex_whitespace);

        if trimmed
            .as_bytes()
            .get(..KEYWORD.len())
            .is_some_and(|prefix| prefix.eq_ignore_ascii_case(KEYWORD))
        {
            let after_kw = trimmed[KEYWORD.len()..].trim_start_matches(regex_whitespace);
            if let Some(after_eq) = after_kw.strip_prefix('=') {
                let after_eq = after_eq.trim_start_matches(regex_whitespace);
                if let Some(after_quote) = after_eq
                    .strip_prefix('\'')
                    .or_else(|| after_eq.strip_prefix('"'))
                {
                    if let Some(version) = parse_version_token(after_quote) {
                        return Some(version);
                    }
                }
            }
        }

        let Some(nl) = rest.find('\n') else {
            break;
        };
        line_start += nl + 1;
    }

    None
}

/// Parses the first declared `ModuleVersion` (single- or double-quoted) from UTF-8 `.psd1` text.
/// Returns byte length `> 0` when found, `0` when not found, `<= -2` for required buffer size,
/// or `-1` on invalid input/error.
///
/// # Safety
/// When `manifest_len > 0`, `manifest_utf8` must be valid for reads of `manifest_len` bytes.
/// `out_buf` must be null or valid for `out_cap` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_ps_parse_declared_module_version_utf8(
    manifest_utf8: *const u8,
    manifest_len: usize,
    out_buf: *mut u8,
    out_cap: usize,
) -> isize {
    catch_unwind(|| {
        if manifest_len > MAX_MANIFEST_BYTES {
            return -1;
        }
        if manifest_len == 0 {
            return 0;
        }
        if manifest_utf8.is_null() {
            return -1;
        }
        let slice = std::slice::from_raw_parts(manifest_utf8, manifest_len);
        let text = String::from_utf8_lossy(slice);
        match parse_declared_module_version(&text) {
            Some(ver) => write_utf8_buffer(ver, out_buf, out_cap),
            None => 0,
        }
    })
    .unwrap_or(-1)
}
