//! Oh My Posh init command, deferred `PowerShell.OnIdle` lines, tagged profile
//! upserts and fast-startup block stripping for PowerShell profiles.

use std::panic::catch_unwind;

use crate::{bounded_utf16_or_empty, read_bounded_utf16};

use super::buffer::write_utf8_buffer;

const MAX_PATH_UNITS: usize = 4096;
const MAX_COMMAND_UNITS: usize = 16_384;
const MAX_TAG_UNITS: usize = 256;
const MAX_PROFILE_BYTES: usize = 4 * 1024 * 1024;

const FAST_STARTUP_TAGS: &[&str] = &["OhMyPosh", "Terminal-Icons", "PSFzf", "posh-git", "zoxide"];

pub(super) fn build_oh_my_posh_command(theme_path: &str) -> String {
    if theme_path.trim().is_empty() {
        "oh-my-posh init pwsh | Invoke-Expression".to_string()
    } else {
        let escaped = theme_path.replace('\'', "''");
        format!("oh-my-posh init pwsh --config '{escaped}' | Invoke-Expression")
    }
}

pub(super) fn build_deferred_profile_line(command: &str) -> String {
    let escaped = command.replace('\'', "''");
    format!(
        "Register-EngineEvent -SourceIdentifier PowerShell.OnIdle -MaxTriggerCount 1 -Action {{ Invoke-Expression '{escaped}' }} | Out-Null"
    )
}

/// Upserts a `# Spankyho:<tag>` block in a PowerShell profile.
/// Returns `None` when the profile already has the exact line (idempotent no-op),
/// or `Some(updated_content)` when the file should be written.
pub(super) fn upsert_profile_line(existing: &str, tag: &str, line: &str) -> Option<String> {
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
pub(super) fn strip_fast_startup_profile(profile: &str) -> (i32, Option<String>) {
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
    catch_unwind(|| {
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
    catch_unwind(|| {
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
    catch_unwind(|| {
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
    catch_unwind(|| {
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
