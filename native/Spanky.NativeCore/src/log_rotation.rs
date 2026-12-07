//! Log file rotation and module routing helpers for `LogService`.
//!
//! Performs size-gated archive rotation (`stem.1.ext` .. `stem.N.ext`),
//! hot diagnostic module classification, and Windows filename sanitization.

use std::panic::catch_unwind;
use std::path::Path;

use crate::read_bounded_utf16;

const MAX_PATH_UNITS: usize = 32_767;
const MAX_MODULE_UNITS: usize = 512;

pub const RC_NO_ROTATION: i32 = 0;
pub const RC_ROTATED: i32 = 1;
pub const RC_INVALID_ARG: i32 = -1;
pub const RC_IO_ERROR: i32 = -2;
pub const RC_BUFFER_TOO_SMALL: i32 = -2;

const HOT_DIAGNOSTIC_MODULES: &[&str] = &[
    "performance",
    "perf",
    "navigation",
    "visual-qa",
    "power",
    "hardware",
    "lianli",
    "ai-system",
];

fn is_invalid_windows_filename_char(ch: char) -> bool {
    matches!(
        ch,
        '\x00'..='\x1F' | '<' | '>' | ':' | '"' | '/' | '\\' | '|' | '?' | '*'
    )
}

pub(crate) fn sanitize_module_name(module: &str) -> String {
    let mut out = String::with_capacity(module.len());
    for ch in module.chars() {
        if is_invalid_windows_filename_char(ch) {
            out.push('_');
        } else {
            for lower in ch.to_lowercase() {
                out.push(lower);
            }
        }
    }
    out
}

pub(crate) fn is_hot_diagnostic_module(module: &str) -> bool {
    HOT_DIAGNOSTIC_MODULES
        .iter()
        .any(|candidate| module.eq_ignore_ascii_case(candidate))
}

fn rotate_if_needed_impl(path_str: &str, max_bytes: u64, archive_count: u32) -> i32 {
    let path = Path::new(path_str);
    let Ok(meta) = std::fs::metadata(path) else {
        return RC_NO_ROTATION;
    };
    if !meta.is_file() || meta.len() < max_bytes {
        return RC_NO_ROTATION;
    }
    let Some(dir) = path.parent() else {
        return RC_INVALID_ARG;
    };
    let Some(stem) = path.file_stem().and_then(|s| s.to_str()) else {
        return RC_INVALID_ARG;
    };
    let ext = match path.extension().and_then(|e| e.to_str()) {
        Some(e) if !e.is_empty() => format!(".{e}"),
        _ => String::new(),
    };

    if archive_count > 1 {
        for i in (1..archive_count).rev() {
            let src = dir.join(format!("{stem}.{i}{ext}"));
            let dst = dir.join(format!("{stem}.{}{ext}", i + 1));
            if dst.exists() && std::fs::remove_file(&dst).is_err() {
                return RC_IO_ERROR;
            }
            if src.exists() && std::fs::rename(&src, &dst).is_err() {
                return RC_IO_ERROR;
            }
        }
    }

    let first = dir.join(format!("{stem}.1{ext}"));
    if first.exists() && std::fs::remove_file(&first).is_err() {
        return RC_IO_ERROR;
    }
    if std::fs::rename(path, &first).is_err() {
        return RC_IO_ERROR;
    }
    RC_ROTATED
}

#[no_mangle]
pub unsafe extern "C" fn spanky_log_rotate_if_needed(
    path: *const u16,
    max_bytes: u64,
    archive_count: u32,
) -> i32 {
    catch_unwind(|| {
        if max_bytes == 0 || archive_count == 0 {
            return RC_INVALID_ARG;
        }
        let Some(path_str) = read_bounded_utf16(path, MAX_PATH_UNITS) else {
            return RC_INVALID_ARG;
        };
        rotate_if_needed_impl(&path_str, max_bytes, archive_count)
    })
    .unwrap_or(RC_INVALID_ARG)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_log_is_hot_diagnostic_module(module: *const u16) -> i32 {
    catch_unwind(|| {
        let Some(module_str) = read_bounded_utf16(module, MAX_MODULE_UNITS) else {
            return RC_INVALID_ARG;
        };
        if is_hot_diagnostic_module(&module_str) {
            1
        } else {
            0
        }
    })
    .unwrap_or(RC_INVALID_ARG)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_log_sanitize_module_name(
    module: *const u16,
    out_buf: *mut u8,
    out_cap: usize,
    out_len: *mut usize,
) -> i32 {
    catch_unwind(|| {
        if out_len.is_null() {
            return RC_INVALID_ARG;
        }
        let Some(module_str) = read_bounded_utf16(module, MAX_MODULE_UNITS) else {
            *out_len = 0;
            return RC_INVALID_ARG;
        };
        let sanitized = sanitize_module_name(&module_str);
        let bytes = sanitized.as_bytes();
        *out_len = bytes.len();
        if out_buf.is_null() || out_cap < bytes.len() {
            return RC_BUFFER_TOO_SMALL;
        }
        std::ptr::copy_nonoverlapping(bytes.as_ptr(), out_buf, bytes.len());
        0
    })
    .unwrap_or(RC_INVALID_ARG)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn to_wide_nul(s: &str) -> Vec<u16> {
        s.encode_utf16().chain(std::iter::once(0)).collect()
    }

    #[test]
    fn hot_diagnostic_module_classification_matches_csharp_list() {
        for hot in [
            "performance",
            "PERF",
            "Navigation",
            "visual-qa",
            "power",
            "Hardware",
            "lianli",
            "AI-SYSTEM",
        ] {
            assert!(is_hot_diagnostic_module(hot));
        }
        for cold in ["state", "safe-preset", "updater", "debloat", ""] {
            assert!(!is_hot_diagnostic_module(cold));
        }
    }

    #[test]
    fn module_name_sanitization_replaces_invalid_chars_and_lowercases() {
        assert_eq!(sanitize_module_name("AI:System/Log?1"), "ai_system_log_1");
        assert_eq!(sanitize_module_name("Safe-Preset"), "safe-preset");
    }

    #[test]
    fn log_rotation_shifts_archives_and_drops_overflow() {
        let dir = std::env::temp_dir().join(format!(
            "spanky-log-rot-test-{}",
            std::process::id()
        ));
        let _ = std::fs::remove_dir_all(&dir);
        std::fs::create_dir_all(&dir).unwrap();

        let log = dir.join("optimizer.log");
        let log_w = to_wide_nul(&log.to_string_lossy());

        // Below threshold -> no rotation.
        std::fs::write(&log, "small").unwrap();
        assert_eq!(unsafe { spanky_log_rotate_if_needed(log_w.as_ptr(), 16, 3) }, RC_NO_ROTATION);
        assert!(log.exists());

        // Rotate 4 times with archive_count = 3.
        for gen in 1..=4 {
            std::fs::write(&log, format!("generation-{gen}-payload-exceeding-limit")).unwrap();
            assert_eq!(unsafe { spanky_log_rotate_if_needed(log_w.as_ptr(), 16, 3) }, RC_ROTATED);
            assert!(!log.exists());
        }

        assert!(std::fs::read_to_string(dir.join("optimizer.1.log")).unwrap().contains("generation-4"));
        assert!(std::fs::read_to_string(dir.join("optimizer.2.log")).unwrap().contains("generation-3"));
        assert!(std::fs::read_to_string(dir.join("optimizer.3.log")).unwrap().contains("generation-2"));
        assert!(!dir.join("optimizer.4.log").exists());

        let _ = std::fs::remove_dir_all(&dir);
    }
}
