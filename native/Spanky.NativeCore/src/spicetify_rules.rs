//! Pure parsing, status classification, config/theme validation and CLI/wrapper
//! formatting rules for SpicetifyService.

use std::collections::HashSet;
use std::panic::catch_unwind;

use crate::{bounded_utf16_or_empty, read_bounded_utf16_units};

const MAX_SHA_UNITS: usize = 256;
const MAX_CONFIG_VALUE_UNITS: usize = 16_384;
const MAX_ARG_UNITS: usize = 4_096;
const MAX_PATH_UNITS: usize = 4_096;
const MIN_INSTALLER_BYTES: usize = 64;
const MAX_INSTALLER_BYTES: usize = 524_288;
const MAX_COLOR_INI_BYTES: usize = 4 * 1024 * 1024;

pub(crate) const MARKETPLACE_READY: i32 = 0;
pub(crate) const MARKETPLACE_ERR_CLI_MISSING: i32 = 1;
pub(crate) const MARKETPLACE_ERR_DIR_MISSING: i32 = 2;
pub(crate) const MARKETPLACE_ERR_MANIFEST_MISSING: i32 = 3;
pub(crate) const MARKETPLACE_ERR_INDEX_MISSING: i32 = 4;
pub(crate) const MARKETPLACE_ERR_CUSTOM_APPS_MISSING: i32 = 5;
pub(crate) const MARKETPLACE_ERR_CUSTOM_APPS_NO_MARKETPLACE: i32 = 6;

/// Writes a NUL-terminated UTF-8 string into `out_buf`.
/// Returns byte count `>= 0` on success, or `<= -2` indicating the required buffer capacity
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

fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

fn is_ascii_hex_unit(unit: u16) -> bool {
    matches!(unit, 0x30..=0x39 | 0x41..=0x46 | 0x61..=0x66)
}

fn is_valid_github_commit_units(units: &[u16]) -> bool {
    units.len() == 40 && units.iter().all(|&u| is_ascii_hex_unit(u))
}

fn is_valid_marketplace_installer_bytes(script: &[u8]) -> bool {
    (MIN_INSTALLER_BYTES..=MAX_INSTALLER_BYTES).contains(&script.len()) && !script.contains(&0)
}

fn has_pipe_token(raw: &str, expected: &str) -> bool {
    raw.split('|')
        .map(str::trim)
        .filter(|part| !part.is_empty())
        .any(|part| part.eq_ignore_ascii_case(expected))
}

fn classify_marketplace(
    spicetify_installed: bool,
    dir_exists: bool,
    manifest_exists: bool,
    index_exists: bool,
    custom_apps_raw: &str,
) -> i32 {
    if !spicetify_installed {
        return MARKETPLACE_ERR_CLI_MISSING;
    }
    if !dir_exists {
        return MARKETPLACE_ERR_DIR_MISSING;
    }
    if !manifest_exists {
        return MARKETPLACE_ERR_MANIFEST_MISSING;
    }
    if !index_exists {
        return MARKETPLACE_ERR_INDEX_MISSING;
    }
    if custom_apps_raw.trim().is_empty() {
        return MARKETPLACE_ERR_CUSTOM_APPS_MISSING;
    }
    if !has_pipe_token(custom_apps_raw, "marketplace") {
        return MARKETPLACE_ERR_CUSTOM_APPS_NO_MARKETPLACE;
    }
    MARKETPLACE_READY
}

/// Splits text on `\r\n`, `\n`, or `\r` to match .NET `File.ReadLines` / `StreamReader.ReadLine`.
fn split_dotnet_lines(text: &str) -> Vec<&str> {
    let mut lines = Vec::new();
    let bytes = text.as_bytes();
    let mut start = 0usize;
    let mut i = 0usize;
    while i < bytes.len() {
        match bytes[i] {
            b'\r' => {
                lines.push(&text[start..i]);
                if i + 1 < bytes.len() && bytes[i + 1] == b'\n' {
                    i += 2;
                } else {
                    i += 1;
                }
                start = i;
            }
            b'\n' => {
                lines.push(&text[start..i]);
                i += 1;
                start = i;
            }
            _ => i += 1,
        }
    }
    if start < text.len() {
        lines.push(&text[start..]);
    }
    lines
}

fn parse_color_schemes(ini_bytes: &[u8]) -> Option<String> {
    if ini_bytes.len() > MAX_COLOR_INI_BYTES {
        return None;
    }
    let text = std::str::from_utf8(ini_bytes).ok()?;
    let text = text.strip_prefix('\u{feff}').unwrap_or(text);
    let mut seen: HashSet<String> = HashSet::new();
    let mut out = String::new();

    for line in split_dotnet_lines(text) {
        let trimmed = line.trim();
        if trimmed.len() > 2 && trimmed.starts_with('[') && trimmed.ends_with(']') {
            let inner = trimmed[1..trimmed.len() - 1].trim();
            if inner.is_empty() {
                continue;
            }
            let key = inner.to_uppercase();
            if seen.insert(key) {
                if !out.is_empty() {
                    out.push('\n');
                }
                out.push_str(inner);
            }
        }
    }

    Some(out)
}

fn quote_cli_arg(value: &str) -> String {
    let mut out = String::with_capacity(value.len() + 2);
    out.push('"');
    for ch in value.chars() {
        if ch == '"' {
            out.push_str("\\\"");
        } else {
            out.push(ch);
        }
    }
    out.push('"');
    out
}

fn build_theme_config_args(theme: &str, scheme: &str) -> String {
    let mut args = String::with_capacity(32 + theme.len() + scheme.len());
    args.push_str("config current_theme ");
    args.push_str(&quote_cli_arg(theme));
    if !scheme.trim().is_empty() {
        args.push_str(" color_scheme ");
        args.push_str(&quote_cli_arg(scheme));
    }
    args
}

fn escape_ps_single_quoted(value: &str) -> String {
    value.replace('\'', "''")
}

fn build_marketplace_wrapper(exe_dir: &str, source_path: &str) -> String {
    let escaped_dir = escape_ps_single_quoted(exe_dir);
    let escaped_source = escape_ps_single_quoted(source_path);
    format!(
        "$ErrorActionPreference='Stop'; $env:Path='{escaped_dir};'+$env:Path; & '{escaped_source}'"
    )
}

#[no_mangle]
pub extern "C" fn spanky_spicetify_is_valid_github_commit(sha: *const u16) -> i32 {
    catch_unwind(|| {
        if sha.is_null() {
            return 0;
        }
        // SAFETY: caller provides a NUL-terminated UTF-16 string or null.
        match unsafe { read_bounded_utf16_units(sha, MAX_SHA_UNITS) } {
            Some(units) => i32::from(is_valid_github_commit_units(&units)),
            None => -1,
        }
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_spicetify_is_valid_marketplace_installer(
    script: *const u8,
    script_len: usize,
) -> i32 {
    catch_unwind(|| {
        if script_len == 0 {
            return 0;
        }
        if script.is_null() {
            return -1;
        }
        if !(MIN_INSTALLER_BYTES..=MAX_INSTALLER_BYTES).contains(&script_len) {
            return 0;
        }
        // SAFETY: `script` is non-null and caller guarantees `script_len` readable bytes.
        let bytes = unsafe { std::slice::from_raw_parts(script, script_len) };
        i32::from(is_valid_marketplace_installer_bytes(bytes))
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_spicetify_classify_marketplace(
    spicetify_installed: u8,
    dir_exists: u8,
    manifest_exists: u8,
    index_exists: u8,
    custom_apps_raw: *const u16,
) -> i32 {
    catch_unwind(|| {
        let Some(installed) = flag(spicetify_installed) else {
            return -1;
        };
        let Some(dir) = flag(dir_exists) else {
            return -1;
        };
        let Some(manifest) = flag(manifest_exists) else {
            return -1;
        };
        let Some(index) = flag(index_exists) else {
            return -1;
        };
        // SAFETY: caller provides null or a NUL-terminated UTF-16 string.
        let Some(custom_apps) =
            (unsafe { bounded_utf16_or_empty(custom_apps_raw, MAX_CONFIG_VALUE_UNITS) })
        else {
            return -1;
        };
        classify_marketplace(installed, dir, manifest, index, &custom_apps)
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_spicetify_parse_color_schemes_utf8(
    ini_utf8: *const u8,
    ini_len: usize,
    out_buf: *mut u8,
    out_cap: usize,
) -> isize {
    catch_unwind(|| {
        if ini_len > MAX_COLOR_INI_BYTES {
            return -1;
        }
        let bytes = if ini_len == 0 {
            &[]
        } else {
            if ini_utf8.is_null() {
                return -1;
            }
            // SAFETY: `ini_utf8` is non-null and valid for `ini_len` readable bytes.
            unsafe { std::slice::from_raw_parts(ini_utf8, ini_len) }
        };
        let Some(parsed) = parse_color_schemes(bytes) else {
            return -1;
        };
        // SAFETY: `write_utf8_buffer` validates `out_buf` and `out_cap` before writing.
        unsafe { write_utf8_buffer(&parsed, out_buf, out_cap) }
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_spicetify_build_theme_config_args_utf8(
    theme: *const u16,
    scheme: *const u16,
    out_buf: *mut u8,
    out_cap: usize,
) -> isize {
    catch_unwind(|| {
        if theme.is_null() {
            return -1;
        }
        // SAFETY: caller provides valid NUL-terminated UTF-16 strings (or null for `scheme`).
        let Some(theme_units) = (unsafe { read_bounded_utf16_units(theme, MAX_ARG_UNITS) }) else {
            return -1;
        };
        let Some(scheme_str) = (unsafe { bounded_utf16_or_empty(scheme, MAX_ARG_UNITS) }) else {
            return -1;
        };
        let theme_str = String::from_utf16_lossy(&theme_units);
        let args = build_theme_config_args(&theme_str, &scheme_str);
        // SAFETY: `write_utf8_buffer` validates `out_buf` and `out_cap` before writing.
        unsafe { write_utf8_buffer(&args, out_buf, out_cap) }
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_spicetify_build_marketplace_wrapper_utf8(
    exe_dir: *const u16,
    source_path: *const u16,
    out_buf: *mut u8,
    out_cap: usize,
) -> isize {
    catch_unwind(|| {
        if source_path.is_null() {
            return -1;
        }
        // SAFETY: caller provides valid NUL-terminated UTF-16 strings (or null for `exe_dir`).
        let Some(dir_str) = (unsafe { bounded_utf16_or_empty(exe_dir, MAX_PATH_UNITS) }) else {
            return -1;
        };
        let Some(source_units) = (unsafe { read_bounded_utf16_units(source_path, MAX_PATH_UNITS) })
        else {
            return -1;
        };
        let source_str = String::from_utf16_lossy(&source_units);
        let wrapper = build_marketplace_wrapper(&dir_str, &source_str);
        // SAFETY: `write_utf8_buffer` validates `out_buf` and `out_cap` before writing.
        unsafe { write_utf8_buffer(&wrapper, out_buf, out_cap) }
    })
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn to_utf16z(s: &str) -> Vec<u16> {
        s.encode_utf16().chain(std::iter::once(0)).collect()
    }

    #[test]
    fn github_commit_validation_matches_strict_40_hex() {
        let valid_lower = to_utf16z("0123456789abcdef0123456789abcdef01234567");
        let valid_upper = to_utf16z("0123456789ABCDEF0123456789ABCDEF01234567");
        let short = to_utf16z("0123456789abcdef");
        let long = to_utf16z("0123456789abcdef0123456789abcdef012345678");
        let non_hex = to_utf16z("0123456789abcdef0123456789abcdef0123456g");
        let empty = to_utf16z("");

        assert_eq!(
            spanky_spicetify_is_valid_github_commit(valid_lower.as_ptr()),
            1
        );
        assert_eq!(
            spanky_spicetify_is_valid_github_commit(valid_upper.as_ptr()),
            1
        );
        assert_eq!(spanky_spicetify_is_valid_github_commit(short.as_ptr()), 0);
        assert_eq!(spanky_spicetify_is_valid_github_commit(long.as_ptr()), 0);
        assert_eq!(spanky_spicetify_is_valid_github_commit(non_hex.as_ptr()), 0);
        assert_eq!(spanky_spicetify_is_valid_github_commit(empty.as_ptr()), 0);
        assert_eq!(spanky_spicetify_is_valid_github_commit(std::ptr::null()), 0);
    }

    #[test]
    fn marketplace_installer_validation_enforces_bounds_and_no_nul() {
        let too_small = [b'a'; 63];
        let exact_min = [b'a'; 64];
        let exact_max = vec![b'a'; 524_288];
        let too_large = vec![b'a'; 524_289];
        let mut with_nul = [b'a'; 128];
        with_nul[64] = 0;

        assert_eq!(
            spanky_spicetify_is_valid_marketplace_installer(too_small.as_ptr(), too_small.len()),
            0
        );
        assert_eq!(
            spanky_spicetify_is_valid_marketplace_installer(exact_min.as_ptr(), exact_min.len()),
            1
        );
        assert_eq!(
            spanky_spicetify_is_valid_marketplace_installer(exact_max.as_ptr(), exact_max.len()),
            1
        );
        assert_eq!(
            spanky_spicetify_is_valid_marketplace_installer(too_large.as_ptr(), too_large.len()),
            0
        );
        assert_eq!(
            spanky_spicetify_is_valid_marketplace_installer(with_nul.as_ptr(), with_nul.len()),
            0
        );
        assert_eq!(
            spanky_spicetify_is_valid_marketplace_installer(std::ptr::null(), 0),
            0
        );
        assert_eq!(
            spanky_spicetify_is_valid_marketplace_installer(std::ptr::null(), 100),
            -1
        );
    }

    #[test]
    fn marketplace_classification_covers_all_statuses_and_pipe_tokens() {
        let ok_apps = to_utf16z("lyrics-plus | Marketplace | stats");
        let other_apps = to_utf16z("lyrics-plus|stats");
        let blank_apps = to_utf16z("   ");

        assert_eq!(
            spanky_spicetify_classify_marketplace(0, 1, 1, 1, ok_apps.as_ptr()),
            MARKETPLACE_ERR_CLI_MISSING
        );
        assert_eq!(
            spanky_spicetify_classify_marketplace(1, 0, 1, 1, ok_apps.as_ptr()),
            MARKETPLACE_ERR_DIR_MISSING
        );
        assert_eq!(
            spanky_spicetify_classify_marketplace(1, 1, 0, 1, ok_apps.as_ptr()),
            MARKETPLACE_ERR_MANIFEST_MISSING
        );
        assert_eq!(
            spanky_spicetify_classify_marketplace(1, 1, 1, 0, ok_apps.as_ptr()),
            MARKETPLACE_ERR_INDEX_MISSING
        );
        assert_eq!(
            spanky_spicetify_classify_marketplace(1, 1, 1, 1, std::ptr::null()),
            MARKETPLACE_ERR_CUSTOM_APPS_MISSING
        );
        assert_eq!(
            spanky_spicetify_classify_marketplace(1, 1, 1, 1, blank_apps.as_ptr()),
            MARKETPLACE_ERR_CUSTOM_APPS_MISSING
        );
        assert_eq!(
            spanky_spicetify_classify_marketplace(1, 1, 1, 1, other_apps.as_ptr()),
            MARKETPLACE_ERR_CUSTOM_APPS_NO_MARKETPLACE
        );
        assert_eq!(
            spanky_spicetify_classify_marketplace(1, 1, 1, 1, ok_apps.as_ptr()),
            MARKETPLACE_READY
        );
        assert_eq!(
            spanky_spicetify_classify_marketplace(2, 1, 1, 1, ok_apps.as_ptr()),
            -1
        );
    }

    #[test]
    fn color_schemes_parser_deduplicates_case_insensitively_and_strips_bom() {
        let ini = "\u{feff}; comment\r\n[  Dark  ]\r\ntext = FFFFFF\r\n[dark]\n[Light]\r[]\n[   ]\n[Ocean Blue]\n[not-closed\n";
        let parsed = parse_color_schemes(ini.as_bytes()).expect("valid utf8");
        assert_eq!(parsed, "Dark\nLight\nOcean Blue");

        let mut buf = vec![0u8; 4];
        let need = spanky_spicetify_parse_color_schemes_utf8(
            ini.as_bytes().as_ptr(),
            ini.len(),
            buf.as_mut_ptr(),
            buf.len(),
        );
        assert!(need < -1);
        let mut exact = vec![0u8; (-need) as usize];
        let written = spanky_spicetify_parse_color_schemes_utf8(
            ini.as_bytes().as_ptr(),
            ini.len(),
            exact.as_mut_ptr(),
            exact.len(),
        );
        assert_eq!(written as usize, parsed.len());
        assert_eq!(&exact[..written as usize], parsed.as_bytes());
        assert_eq!(exact[written as usize], 0);
    }

    #[test]
    fn color_schemes_parser_rejects_invalid_utf8_and_handles_empty() {
        let invalid = [b'[', 0xFF, b']'];
        assert_eq!(
            spanky_spicetify_parse_color_schemes_utf8(
                invalid.as_ptr(),
                invalid.len(),
                std::ptr::null_mut(),
                0
            ),
            -1
        );

        let mut buf = vec![0u8; 16];
        let written = spanky_spicetify_parse_color_schemes_utf8(
            std::ptr::null(),
            0,
            buf.as_mut_ptr(),
            buf.len(),
        );
        assert_eq!(written, 0);
        assert_eq!(buf[0], 0);
    }

    #[test]
    fn theme_args_and_wrapper_escape_quotes_properly() {
        let theme = to_utf16z("Sleek \"Pro\"");
        let scheme = to_utf16z("Nord");
        let blank = to_utf16z("   ");

        let mut buf = vec![0u8; 256];
        let n1 = spanky_spicetify_build_theme_config_args_utf8(
            theme.as_ptr(),
            scheme.as_ptr(),
            buf.as_mut_ptr(),
            buf.len(),
        );
        assert!(n1 > 0);
        assert_eq!(
            std::str::from_utf8(&buf[..n1 as usize]).ok(),
            Some("config current_theme \"Sleek \\\"Pro\\\"\" color_scheme \"Nord\"")
        );

        let n2 = spanky_spicetify_build_theme_config_args_utf8(
            theme.as_ptr(),
            blank.as_ptr(),
            buf.as_mut_ptr(),
            buf.len(),
        );
        assert!(n2 > 0);
        assert_eq!(
            std::str::from_utf8(&buf[..n2 as usize]).ok(),
            Some("config current_theme \"Sleek \\\"Pro\\\"\"")
        );

        let dir = to_utf16z(r"C:\Users\O'Connor\spicetify");
        let src = to_utf16z(r"C:\Temp\O'Connor\marketplace-install.ps1");
        let n3 = spanky_spicetify_build_marketplace_wrapper_utf8(
            dir.as_ptr(),
            src.as_ptr(),
            buf.as_mut_ptr(),
            buf.len(),
        );
        assert!(n3 > 0);
        assert_eq!(
            std::str::from_utf8(&buf[..n3 as usize]).ok(),
            Some("$ErrorActionPreference='Stop'; $env:Path='C:\\Users\\O''Connor\\spicetify;'+$env:Path; & 'C:\\Temp\\O''Connor\\marketplace-install.ps1'")
        );
    }
}
