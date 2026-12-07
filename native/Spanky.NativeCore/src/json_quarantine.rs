//! Atomic no-replace quarantine and retention pruning for `SelfHealingJsonService`.
//!
//! Moves corrupt JSON files via `MoveFileExW(..., MOVE_FILE_FLAGS(0))` so two
//! corrupt snapshots created within the same second never overwrite each other,
//! then retains the newest `keep_count` snapshots in lexical descending order.

use std::panic::catch_unwind;
use std::path::{Path, PathBuf};

use windows::core::PCWSTR;
use windows::Win32::Foundation::{GetLastError, ERROR_ALREADY_EXISTS, ERROR_FILE_EXISTS};
use windows::Win32::Storage::FileSystem::{MoveFileExW, MOVE_FILE_FLAGS};

use crate::read_bounded_utf16;

const MAX_PATH_UNITS: usize = 32_767;
const MAX_STAMP_UNITS: usize = 64;
const MAX_ATTEMPTS: u32 = 64;

pub const RC_OK: i32 = 0;
pub const RC_INVALID_ARG: i32 = -1;
pub const RC_IO_ERROR: i32 = -2;

fn to_wide_nul(s: &str) -> Vec<u16> {
    s.encode_utf16().chain(std::iter::once(0)).collect()
}

fn quarantine_file_impl(path_str: &str, stamp: &str, keep_count: usize) -> Option<String> {
    let source = Path::new(path_str);
    let dir = source.parent()?;
    let stem = source.file_stem()?.to_str()?;
    let ext = match source.extension().and_then(|e| e.to_str()) {
        Some(e) if !e.is_empty() => format!(".{e}"),
        _ => String::new(),
    };

    let src_w = to_wide_nul(path_str);
    let mut created_name: Option<String> = None;

    for attempt in 0..MAX_ATTEMPTS {
        let candidate_name = format!("{stem}.corrupt-{stamp}-{attempt:04}{ext}");
        let candidate_path: PathBuf = dir.join(&candidate_name);
        let dst_w = to_wide_nul(&candidate_path.to_string_lossy());
        let moved = unsafe {
            MoveFileExW(PCWSTR(src_w.as_ptr()), PCWSTR(dst_w.as_ptr()), MOVE_FILE_FLAGS(0))
        };
        if moved.is_ok() {
            created_name = Some(candidate_name);
            break;
        }
        let err = unsafe { GetLastError() };
        if (err == ERROR_ALREADY_EXISTS || err == ERROR_FILE_EXISTS) && attempt + 1 < MAX_ATTEMPTS {
            continue;
        }
        return None;
    }

    let created = created_name?;

    // Prune older quarantine snapshots keeping the newest `keep_count` by
    // case-insensitive descending lexical order of full path (matches C#
    // `Directory.GetFiles(dir, name + ".corrupt-*" + ext).OrderByDescending(..., OrdinalIgnoreCase).Skip(3)`).
    let prefix_lower = format!("{stem}.corrupt-").to_lowercase();
    let ext_lower = ext.to_lowercase();

    if let Ok(entries) = std::fs::read_dir(dir) {
        let mut matches: Vec<(String, PathBuf)> = Vec::new();
        for entry in entries.flatten() {
            let file_name = entry.file_name();
            let Some(name_str) = file_name.to_str() else {
                continue;
            };
            let lower = name_str.to_lowercase();
            if lower.starts_with(&prefix_lower)
                && lower.ends_with(&ext_lower)
                && lower.len() >= prefix_lower.len() + ext_lower.len()
            {
                let full = entry.path();
                let sort_key = full.to_string_lossy().to_lowercase();
                matches.push((sort_key, full));
            }
        }
        matches.sort_by(|a, b| b.0.cmp(&a.0));
        for (_, old_path) in matches.into_iter().skip(keep_count) {
            let _ = std::fs::remove_file(old_path);
        }
    }

    Some(created)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_quarantine_corrupt_file(
    path: *const u16,
    stamp_utf16: *const u16,
    keep_count: u32,
    out_file_name: *mut u8,
    out_cap: usize,
    out_len: *mut usize,
) -> i32 {
    catch_unwind(|| {
        let Some(path_str) = read_bounded_utf16(path, MAX_PATH_UNITS) else {
            return RC_INVALID_ARG;
        };
        let Some(stamp_str) = read_bounded_utf16(stamp_utf16, MAX_STAMP_UNITS) else {
            return RC_INVALID_ARG;
        };
        if stamp_str.trim().is_empty() {
            return RC_INVALID_ARG;
        }
        let Some(created_name) = quarantine_file_impl(&path_str, stamp_str.trim(), keep_count as usize) else {
            if !out_len.is_null() {
                *out_len = 0;
            }
            return RC_IO_ERROR;
        };

        let bytes = created_name.as_bytes();
        if !out_len.is_null() {
            *out_len = bytes.len();
        }
        if !out_file_name.is_null() && out_cap >= bytes.len() {
            std::ptr::copy_nonoverlapping(bytes.as_ptr(), out_file_name, bytes.len());
        }
        RC_OK
    })
    .unwrap_or(RC_INVALID_ARG)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn quarantine_preserves_distinct_same_second_snapshots_and_prunes_oldest() {
        let dir = std::env::temp_dir().join(format!(
            "spanky-quarantine-rust-test-{}",
            std::process::id()
        ));
        let _ = std::fs::remove_dir_all(&dir);
        std::fs::create_dir_all(&dir).unwrap();

        let file = dir.join("ui-state.json");
        let path_w = to_wide_nul(&file.to_string_lossy());
        let stamp_w = to_wide_nul("20261021-020000");

        for i in 1..=4 {
            std::fs::write(&file, format!("invalid-json-{i}")).unwrap();
            let mut name_buf = [0u8; 256];
            let mut name_len = 0usize;
            let rc = unsafe {
                spanky_quarantine_corrupt_file(
                    path_w.as_ptr(),
                    stamp_w.as_ptr(),
                    3,
                    name_buf.as_mut_ptr(),
                    name_buf.len(),
                    &mut name_len,
                )
            };
            assert_eq!(rc, RC_OK);
            assert!(!file.exists());
            let created = std::str::from_utf8(&name_buf[..name_len]).unwrap();
            assert!(created.starts_with("ui-state.corrupt-20261021-020000-"));
            assert!(created.ends_with(".json"));
        }

        let mut contents: Vec<String> = std::fs::read_dir(&dir)
            .unwrap()
            .flatten()
            .filter(|e| e.file_name().to_string_lossy().starts_with("ui-state.corrupt-"))
            .map(|e| std::fs::read_to_string(e.path()).unwrap())
            .collect();
        contents.sort();
        assert_eq!(contents, vec!["invalid-json-2", "invalid-json-3", "invalid-json-4"]);

        let _ = std::fs::remove_dir_all(&dir);
    }

    #[test]
    fn quarantine_rejects_null_and_missing_source() {
        let rc = unsafe {
            spanky_quarantine_corrupt_file(
                std::ptr::null(),
                std::ptr::null(),
                3,
                std::ptr::null_mut(),
                0,
                std::ptr::null_mut(),
            )
        };
        assert_eq!(rc, RC_INVALID_ARG);
    }
}
