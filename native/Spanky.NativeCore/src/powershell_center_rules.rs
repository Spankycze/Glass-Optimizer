use crate::{bounded_utf16_or_empty, read_bounded_utf16, read_bounded_utf16_units};

const MAX_NAME_UNITS: usize = 1024;
const MAX_PATH_UNITS: usize = 4096;
const MAX_COMMAND_UNITS: usize = 16_384;
const MAX_TAG_UNITS: usize = 256;
const MAX_MANIFEST_BYTES: usize = 4 * 1024 * 1024;
const MAX_INVENTORY_BYTES: usize = 2 * 1024 * 1024;
const MAX_PROFILE_BYTES: usize = 4 * 1024 * 1024;

/// WinGet `APPINSTALLER_CLI_ERROR_UPDATE_NOT_APPLICABLE` / already installed (`0x8A15002B`).
const WINGET_ALREADY_INSTALLED: i32 = 0x8A15_002Bu32 as i32;

const FAST_STARTUP_TAGS: &[&str] = &["OhMyPosh", "Terminal-Icons", "PSFzf", "posh-git", "zoxide"];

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

fn sanitize_module_name(raw: &str) -> (String, bool) {
    let safe = raw.replace('\'', "''").trim().to_string();
    let is_winget_client = safe.eq_ignore_ascii_case("Microsoft.WinGet.Client");
    (safe, is_winget_client)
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
fn parse_declared_module_version(text: &str) -> Option<&str> {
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

/// Parses `name|version` lines from pwsh managed-module inventory into `name\tversion\t1|0\n`.
/// Returns `None` if any parsed field contains a tab character (caller falls back to C#).
fn parse_module_inventory(raw: &str) -> Option<String> {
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

fn build_oh_my_posh_command(theme_path: &str) -> String {
    if theme_path.trim().is_empty() {
        "oh-my-posh init pwsh | Invoke-Expression".to_string()
    } else {
        let escaped = theme_path.replace('\'', "''");
        format!("oh-my-posh init pwsh --config '{escaped}' | Invoke-Expression")
    }
}

fn build_deferred_profile_line(command: &str) -> String {
    let escaped = command.replace('\'', "''");
    format!(
        "Register-EngineEvent -SourceIdentifier PowerShell.OnIdle -MaxTriggerCount 1 -Action {{ Invoke-Expression '{escaped}' }} | Out-Null"
    )
}

/// Upserts a `# Spankyho:<tag>` block in a PowerShell profile.
/// Returns `None` when the profile already has the exact line (idempotent no-op),
/// or `Some(updated_content)` when the file should be written.
fn upsert_profile_line(existing: &str, tag: &str, line: &str) -> Option<String> {
    let marker = format!("# Spankyho:{tag}");
    if let Some(marker_index) = existing.find(&marker) {
        let Some(rel_nl) = existing[marker_index..].find('\n') else {
            let trimmed = existing.trim_end();
            return Some(format!("{trimmed}\r\n{line}\r\n"));
        };
        let line_start = marker_index + rel_nl + 1;
        let line_end = existing[line_start..]
            .find('\n')
            .map_or(existing.len(), |rel| line_start + rel);
        let current = existing[line_start..line_end].trim_end_matches('\r');
        if current == line {
            return None;
        }
        let mut updated = String::with_capacity(existing.len() + line.len() + 2);
        updated.push_str(&existing[..line_start]);
        updated.push_str(line);
        if line_end < existing.len() {
            updated.push_str(&existing[line_end..]);
        } else {
            updated.push_str("\r\n");
        }
        return Some(updated);
    }

    Some(format!("{existing}\r\n{marker}\r\n{line}\r\n"))
}

/// Strips fast-startup deferred profile blocks for the 5 managed tags.
/// Returns `(removed_count, Some(updated_text))` when `removed_count > 0`,
/// or `(0, None)` when nothing was removed.
fn strip_fast_startup_profile(profile: &str) -> (i32, Option<String>) {
    let mut text = profile.to_string();
    let mut removed = 0i32;

    for tag in FAST_STARTUP_TAGS {
        let marker = format!("# Spankyho:{tag}");
        let Some(start) = text.find(&marker) else {
            continue;
        };
        let end = match text[start..].find('\n') {
            None => text.len(),
            Some(rel_first) => {
                let first = start + rel_first;
                match text[first + 1..].find('\n') {
                    None => text.len(),
                    Some(rel_second) => first + 1 + rel_second + 1,
                }
            }
        };
        text.replace_range(start..end, "");
        removed += 1;
    }

    if removed > 0 {
        let trimmed = text.trim_end();
        (removed, Some(format!("{trimmed}\r\n")))
    } else {
        (0, None)
    }
}

fn classify_winget_exit(success: bool, exit_code: i32, is_install: bool) -> bool {
    success || (is_install && exit_code == WINGET_ALREADY_INSTALLED)
}

fn classify_winget_availability(text: Option<&str>, is_native_version: bool) -> bool {
    if is_native_version {
        text.unwrap_or("") != "Missing"
    } else {
        text.is_some_and(|t| t.trim() == "1")
    }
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
    std::panic::catch_unwind(|| {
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

/// Builds the Oh My Posh pwsh init command for an optional `theme_path`.
/// Returns byte length `>= 0` on success, `<= -2` for required buffer size, or `-1` on error.
///
/// # Safety
/// `theme_path` must be null or a valid NUL-terminated UTF-16 string.
/// `out_buf` must be null or valid for `out_cap` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_ps_build_oh_my_posh_command_utf8(
    theme_path: *const u16,
    out_buf: *mut u8,
    out_cap: usize,
) -> isize {
    std::panic::catch_unwind(|| {
        let Some(path) = bounded_utf16_or_empty(theme_path, MAX_PATH_UNITS) else {
            return -1;
        };
        let command = build_oh_my_posh_command(&path);
        write_utf8_buffer(&command, out_buf, out_cap)
    })
    .unwrap_or(-1)
}

/// Wraps a PowerShell command in a `PowerShell.OnIdle` deferred engine event line.
/// Returns byte length `>= 0` on success, `<= -2` for required buffer size, or `-1` on error.
///
/// # Safety
/// `command` must be null or a valid NUL-terminated UTF-16 string.
/// `out_buf` must be null or valid for `out_cap` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_ps_build_deferred_profile_line_utf8(
    command: *const u16,
    out_buf: *mut u8,
    out_cap: usize,
) -> isize {
    std::panic::catch_unwind(|| {
        let Some(cmd) = bounded_utf16_or_empty(command, MAX_COMMAND_UNITS) else {
            return -1;
        };
        let deferred = build_deferred_profile_line(&cmd);
        write_utf8_buffer(&deferred, out_buf, out_cap)
    })
    .unwrap_or(-1)
}

/// Upserts a `# Spankyho:<tag>` managed line in PowerShell profile text.
/// Sets `*out_changed` to `0` if unchanged (returns `0`) or `1` if updated (writes updated UTF-8).
/// Returns byte length `>= 0` on success, `<= -2` for required buffer size, or `-1` on error.
///
/// # Safety
/// When `existing_len > 0`, `existing_utf8` must be valid for reads of `existing_len` bytes.
/// `tag` and `line` must be valid NUL-terminated UTF-16 strings (`line` may be null/empty).
/// `out_buf` must be null or valid for `out_cap` writable bytes.
/// `out_changed` must be null or valid for writing a `u8`.
#[no_mangle]
pub unsafe extern "C" fn spanky_ps_upsert_profile_line_utf8(
    existing_utf8: *const u8,
    existing_len: usize,
    tag: *const u16,
    line: *const u16,
    out_buf: *mut u8,
    out_cap: usize,
    out_changed: *mut u8,
) -> isize {
    std::panic::catch_unwind(|| {
        if existing_len > MAX_PROFILE_BYTES {
            return -1;
        }
        let existing = if existing_len == 0 {
            ""
        } else {
            if existing_utf8.is_null() {
                return -1;
            }
            let slice = std::slice::from_raw_parts(existing_utf8, existing_len);
            match std::str::from_utf8(slice) {
                Ok(s) => s,
                Err(_) => return -1,
            }
        };
        let Some(tag_str) = read_bounded_utf16(tag, MAX_TAG_UNITS) else {
            return -1;
        };
        let Some(line_str) = bounded_utf16_or_empty(line, MAX_COMMAND_UNITS) else {
            return -1;
        };
        match upsert_profile_line(existing, &tag_str, &line_str) {
            None => {
                if !out_changed.is_null() {
                    *out_changed = 0;
                }
                0
            }
            Some(updated) => {
                if !out_changed.is_null() {
                    *out_changed = 1;
                }
                write_utf8_buffer(&updated, out_buf, out_cap)
            }
        }
    })
    .unwrap_or(-1)
}

/// Removes fast-startup deferred profile blocks (`OhMyPosh`, `Terminal-Icons`, `PSFzf`,
/// `posh-git`, `zoxide`) from PowerShell profile text.
/// Writes removed block count to `*out_removed_count`. When `removed == 0`, returns `0`.
/// When `removed > 0`, writes updated UTF-8 to `out_buf` and returns byte length `>= 0`
/// (or `<= -2` for required buffer size). Returns `-1` on error.
///
/// # Safety
/// When `profile_len > 0`, `profile_utf8` must be valid for reads of `profile_len` bytes.
/// `out_buf` must be null or valid for `out_cap` writable bytes.
/// `out_removed_count` must be null or valid for writing an `i32`.
#[no_mangle]
pub unsafe extern "C" fn spanky_ps_strip_fast_startup_profile_utf8(
    profile_utf8: *const u8,
    profile_len: usize,
    out_buf: *mut u8,
    out_cap: usize,
    out_removed_count: *mut i32,
) -> isize {
    std::panic::catch_unwind(|| {
        if profile_len > MAX_PROFILE_BYTES {
            return -1;
        }
        let profile = if profile_len == 0 {
            ""
        } else {
            if profile_utf8.is_null() {
                return -1;
            }
            let slice = std::slice::from_raw_parts(profile_utf8, profile_len);
            match std::str::from_utf8(slice) {
                Ok(s) => s,
                Err(_) => return -1,
            }
        };
        let (removed, updated) = strip_fast_startup_profile(profile);
        if !out_removed_count.is_null() {
            *out_removed_count = removed;
        }
        match updated {
            None => 0,
            Some(text) => write_utf8_buffer(&text, out_buf, out_cap),
        }
    })
    .unwrap_or(-1)
}

/// Classifies a WinGet install/update process result.
/// Returns `1` if acceptable (success, or install with `0x8A15002B`), `0` if failed,
/// or `-1` on invalid boolean flag values.
#[no_mangle]
pub extern "C" fn spanky_ps_classify_winget_exit(
    success: u8,
    exit_code: i32,
    is_install: u8,
) -> i32 {
    std::panic::catch_unwind(|| {
        if success > 1 || is_install > 1 {
            return -1;
        }
        i32::from(classify_winget_exit(
            success != 0,
            exit_code,
            is_install != 0,
        ))
    })
    .unwrap_or(-1)
}

/// Classifies whether `Microsoft.WinGet.Client` is available from either a native version string
/// (`is_native_version == 1`, available when `!= "Missing"`) or a pwsh probe text
/// (`is_native_version == 0`, available when `text.trim() == "1"`).
/// Returns `1` if available, `0` if not, or `-1` on invalid arguments.
///
/// # Safety
/// `text` must be null or a valid NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_ps_classify_winget_availability(
    text: *const u16,
    is_native_version: u8,
) -> i32 {
    std::panic::catch_unwind(|| {
        if is_native_version > 1 {
            return -1;
        }
        let parsed = if text.is_null() {
            None
        } else {
            let Some(units) = read_bounded_utf16_units(text, 256) else {
                return -1;
            };
            Some(String::from_utf16_lossy(&units))
        };
        i32::from(classify_winget_availability(
            parsed.as_deref(),
            is_native_version != 0,
        ))
    })
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn to_wide(s: &str) -> Vec<u16> {
        s.encode_utf16().chain(std::iter::once(0)).collect()
    }

    #[test]
    fn sanitize_module_name_trims_escapes_and_detects_winget() {
        let (safe, winget) = sanitize_module_name("  PSReadLine  ");
        assert_eq!(safe, "PSReadLine");
        assert!(!winget);

        let (safe, winget) = sanitize_module_name("O'Reilly");
        assert_eq!(safe, "O''Reilly");
        assert!(!winget);

        let (safe, winget) = sanitize_module_name("  microsoft.winget.client ");
        assert_eq!(safe, "microsoft.winget.client");
        assert!(winget);

        let (safe, winget) = sanitize_module_name("   \t\r\n  ");
        assert_eq!(safe, "");
        assert!(!winget);
    }

    #[test]
    fn parse_declared_module_version_supports_single_and_double_quotes() {
        let psd1_single = "@{\r\n    RootModule = 'Foo.psm1'\r\n    ModuleVersion = '2.3.4'\r\n}";
        assert_eq!(parse_declared_module_version(psd1_single), Some("2.3.4"));

        let psd1_double = "\u{feff}@{\n  moduleversion = \"1.0.2.9\"\n}";
        assert_eq!(parse_declared_module_version(psd1_double), Some("1.0.2.9"));

        let psd1_two_part = "ModuleVersion='7.4'";
        assert_eq!(parse_declared_module_version(psd1_two_part), Some("7.4"));

        let psd1_commented = "# ModuleVersion = '9.9.9'\n  ModuleVersion = '1.2.3'";
        assert_eq!(parse_declared_module_version(psd1_commented), Some("1.2.3"));

        let psd1_invalid =
            "ModuleVersion = '1'\nModuleVersion = '1.2.3.4.5'\nModuleVersion = 'abc'";
        assert_eq!(parse_declared_module_version(psd1_invalid), None);
    }

    #[test]
    fn parse_module_inventory_handles_crlf_empty_and_missing_versions() {
        let raw = "PSReadLine|2.3.6\r\n\r\nPSFzf|\r\nposh-git | 1.1.0 \nNoPipe\n";
        let parsed = parse_module_inventory(raw);
        assert_eq!(
            parsed.as_deref(),
            Some("PSReadLine\t2.3.6\t1\nPSFzf\t\t0\nposh-git\t1.1.0\t1\nNoPipe\t\t0\n")
        );
        assert_eq!(parse_module_inventory("Bad\tName|1.0"), None);
    }

    #[test]
    fn build_oh_my_posh_and_deferred_profile_lines_escape_quotes() {
        assert_eq!(
            build_oh_my_posh_command(""),
            "oh-my-posh init pwsh | Invoke-Expression"
        );
        assert_eq!(
            build_oh_my_posh_command("   "),
            "oh-my-posh init pwsh | Invoke-Expression"
        );
        assert_eq!(
            build_oh_my_posh_command("C:\\Users\\O'Neil\\theme.omp.json"),
            "oh-my-posh init pwsh --config 'C:\\Users\\O''Neil\\theme.omp.json' | Invoke-Expression"
        );

        let deferred = build_deferred_profile_line("Import-Module 'PSFzf'");
        assert_eq!(
            deferred,
            "Register-EngineEvent -SourceIdentifier PowerShell.OnIdle -MaxTriggerCount 1 -Action { Invoke-Expression 'Import-Module ''PSFzf''' } | Out-Null"
        );
    }

    #[test]
    fn upsert_profile_line_appends_updates_and_is_idempotent() {
        // Append when marker absent
        let first = upsert_profile_line("# User profile", "PSFzf", "Import-Module PSFzf");
        assert_eq!(
            first.as_deref(),
            Some("# User profile\r\n# Spankyho:PSFzf\r\nImport-Module PSFzf\r\n")
        );

        // Idempotent when already matching
        let existing = first.as_deref().unwrap_or("");
        assert_eq!(
            upsert_profile_line(existing, "PSFzf", "Import-Module PSFzf"),
            None
        );

        // Updates existing line in-place while preserving following lines
        let with_tail = "# Header\r\n# Spankyho:PSFzf\r\nOld-Command\r\n# Footer\r\n";
        let updated = upsert_profile_line(with_tail, "PSFzf", "New-Command");
        assert_eq!(
            updated.as_deref(),
            Some("# Header\r\n# Spankyho:PSFzf\r\nNew-Command\n# Footer\r\n")
        );

        // Marker at EOF with no trailing newline
        let marker_only = "# Header\r\n# Spankyho:PSFzf";
        let appended = upsert_profile_line(marker_only, "PSFzf", "New-Command");
        assert_eq!(
            appended.as_deref(),
            Some("# Header\r\n# Spankyho:PSFzf\r\nNew-Command\r\n")
        );
    }

    #[test]
    fn strip_fast_startup_profile_removes_only_managed_blocks() {
        let profile = concat!(
            "# Custom\r\n",
            "# Spankyho:OhMyPosh\r\n",
            "Register-EngineEvent OhMyPosh\r\n",
            "# Keep me\r\n",
            "# Spankyho:PSFzf\r\n",
            "Register-EngineEvent PSFzf\r\n",
            "# Spankyho:OtherTag\r\n",
            "Keep-Other\r\n"
        );
        let (removed, updated) = strip_fast_startup_profile(profile);
        assert_eq!(removed, 2);
        assert_eq!(
            updated.as_deref(),
            Some("# Custom\r\n# Keep me\r\n# Spankyho:OtherTag\r\nKeep-Other\r\n")
        );

        let (removed_none, updated_none) = strip_fast_startup_profile("# Nothing managed\r\n");
        assert_eq!(removed_none, 0);
        assert_eq!(updated_none, None);
    }

    #[test]
    fn classify_winget_exit_and_availability_rules() {
        assert!(classify_winget_exit(true, 0, true));
        assert!(classify_winget_exit(false, WINGET_ALREADY_INSTALLED, true));
        assert!(!classify_winget_exit(
            false,
            WINGET_ALREADY_INSTALLED,
            false
        ));
        assert!(!classify_winget_exit(false, 1, true));

        assert!(classify_winget_availability(Some("1.9.25200"), true));
        assert!(!classify_winget_availability(Some("Missing"), true));
        assert!(classify_winget_availability(Some(" 1 \r\n"), false));
        assert!(!classify_winget_availability(Some("0"), false));
        assert!(!classify_winget_availability(None, false));
    }

    #[test]
    fn ffi_entry_points_handle_nulls_resizing_and_roundtrips() {
        unsafe {
            let mut is_winget = 0u8;
            let wide = to_wide(" Microsoft.WinGet.Client ");
            let mut small = [0u8; 4];
            let need = spanky_ps_sanitize_module_name_utf8(
                wide.as_ptr(),
                small.as_mut_ptr(),
                small.len(),
                &mut is_winget,
            );
            assert!(need <= -2);
            assert_eq!(is_winget, 1);

            let mut buf = vec![0u8; (-need) as usize];
            let written = spanky_ps_sanitize_module_name_utf8(
                wide.as_ptr(),
                buf.as_mut_ptr(),
                buf.len(),
                &mut is_winget,
            );
            assert_eq!(written, "Microsoft.WinGet.Client".len() as isize);
            assert_eq!(
                std::str::from_utf8(&buf[..written as usize]).ok(),
                Some("Microsoft.WinGet.Client")
            );

            // Empty / null module name returns 0 cleanly
            let empty_written = spanky_ps_sanitize_module_name_utf8(
                std::ptr::null(),
                buf.as_mut_ptr(),
                buf.len(),
                &mut is_winget,
            );
            assert_eq!(empty_written, 0);
            assert_eq!(is_winget, 0);

            // Winget exit invalid flags return -1
            assert_eq!(spanky_ps_classify_winget_exit(2, 0, 1), -1);
            assert_eq!(
                spanky_ps_classify_winget_exit(0, WINGET_ALREADY_INSTALLED, 1),
                1
            );
            assert_eq!(
                spanky_ps_classify_winget_exit(0, WINGET_ALREADY_INSTALLED, 0),
                0
            );

            // Availability FFI
            let one = to_wide("1\n");
            let missing = to_wide("Missing");
            assert_eq!(spanky_ps_classify_winget_availability(one.as_ptr(), 0), 1);
            assert_eq!(
                spanky_ps_classify_winget_availability(missing.as_ptr(), 1),
                0
            );
            assert_eq!(
                spanky_ps_classify_winget_availability(std::ptr::null(), 0),
                0
            );
            assert_eq!(spanky_ps_classify_winget_availability(one.as_ptr(), 2), -1);

            // Declared version FFI
            let manifest = b"@{\n  ModuleVersion = \"3.1.4\"\n}";
            let vlen = spanky_ps_parse_declared_module_version_utf8(
                manifest.as_ptr(),
                manifest.len(),
                buf.as_mut_ptr(),
                buf.len(),
            );
            assert_eq!(vlen, 5);
            assert_eq!(std::str::from_utf8(&buf[..5]).ok(), Some("3.1.4"));

            // Upsert profile FFI
            let mut changed = 99u8;
            let tag = to_wide("zoxide");
            let line = to_wide("Invoke-Zoxide");
            let existing = b"# Spankyho:zoxide\r\nInvoke-Zoxide\r\n";
            let unchanged = spanky_ps_upsert_profile_line_utf8(
                existing.as_ptr(),
                existing.len(),
                tag.as_ptr(),
                line.as_ptr(),
                buf.as_mut_ptr(),
                buf.len(),
                &mut changed,
            );
            assert_eq!(unchanged, 0);
            assert_eq!(changed, 0);

            // Strip fast startup FFI
            let mut removed = -1i32;
            let profile = b"# Spankyho:zoxide\r\nInvoke-Zoxide\r\n# Keep\r\n";
            let mut big = vec![0u8; 256];
            let slen = spanky_ps_strip_fast_startup_profile_utf8(
                profile.as_ptr(),
                profile.len(),
                big.as_mut_ptr(),
                big.len(),
                &mut removed,
            );
            assert_eq!(removed, 1);
            assert_eq!(
                std::str::from_utf8(&big[..slen as usize]).ok(),
                Some("# Keep\r\n")
            );
        }
    }
}
