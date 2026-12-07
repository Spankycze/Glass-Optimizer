//! Native validation for Worker IPC output paths and root directory safety.
//!
//! Enforces the same security invariants as `WorkerIpcSecurity.cs`:
//! - Output path must resolve to a direct child of the IPC root directory.
//! - Filename must be a 32-hex-digit GUID ("N" format) followed by `.json` (case-insensitive).
//! - IPC root directory must not be a reparse point (junction or symlink).
//! - Output path must not already exist as a file or directory (no-clobber guard).

use std::panic::{catch_unwind, AssertUnwindSafe};

use windows::core::PCWSTR;
use windows::Win32::Foundation::{GetLastError, ERROR_FILE_NOT_FOUND, ERROR_PATH_NOT_FOUND};
use windows::Win32::Storage::FileSystem::{
    GetFileAttributesW, GetFullPathNameW, FILE_ATTRIBUTE_DIRECTORY, FILE_ATTRIBUTE_REPARSE_POINT,
    INVALID_FILE_ATTRIBUTES,
};

use crate::read_bounded_utf16_units;

const MAX_PATH_UNITS: usize = 32_767;
const BACKSLASH: u16 = b'\\' as u16;
const COLON: u16 = b':' as u16;

/// Validation status returned by [`spanky_worker_ipc_validate_output_path`].
pub const IPC_PATH_VALID: i32 = 0;
pub const IPC_PATH_INVALID_SHAPE: i32 = 1;
pub const IPC_PATH_ROOT_REPARSE_POINT: i32 = 2;
pub const IPC_PATH_ALREADY_EXISTS: i32 = 3;
pub const IPC_PATH_NO_VERDICT: i32 = -1;

/// Root safety status returned by [`spanky_worker_ipc_check_safe_root`].
pub const IPC_ROOT_SAFE: i32 = 0;
pub const IPC_ROOT_REPARSE_POINT: i32 = 1;

fn is_ascii_whitespace_unit(unit: u16) -> bool {
    matches!(unit, 0x0009..=0x000D | 0x0020)
}

fn is_blank(units: &[u16]) -> bool {
    units.is_empty() || units.iter().all(|&u| is_ascii_whitespace_unit(u))
}

fn to_ascii_lower(unit: u16) -> u16 {
    if (b'A' as u16..=b'Z' as u16).contains(&unit) {
        unit + 32
    } else {
        unit
    }
}

fn is_ascii_hex_digit(unit: u16) -> bool {
    (b'0' as u16..=b'9' as u16).contains(&unit)
        || (b'a' as u16..=b'f' as u16).contains(&unit)
        || (b'A' as u16..=b'F' as u16).contains(&unit)
}

/// Checks whether `file_name` is strictly 32 ASCII hex digits followed by `.json`
/// (ASCII case-insensitive), matching `fileName.Length == 37 &&
/// fileName.EndsWith(".json", OrdinalIgnoreCase) && Guid.TryParseExact(fileName[..32], "N", out _)`.
pub(crate) fn is_generated_guid_json_name(file_name: &[u16]) -> bool {
    const JSON_EXT: [u16; 5] = [
        b'.' as u16,
        b'j' as u16,
        b's' as u16,
        b'o' as u16,
        b'n' as u16,
    ];
    if file_name.len() != 37 {
        return false;
    }
    if !file_name[..32].iter().all(|&u| is_ascii_hex_digit(u)) {
        return false;
    }
    file_name[32..]
        .iter()
        .zip(JSON_EXT.iter())
        .all(|(&actual, &expected)| to_ascii_lower(actual) == expected)
}

/// Compares two UTF-16 path slices using ASCII ordinal case-folding.
///
/// Returns `Some(true)` on exact/ASCII-case-insensitive match, `Some(false)` when
/// lengths differ or any ASCII unit differs, and `None` only when two differing
/// non-ASCII code units are encountered (so the managed `OrdinalIgnoreCase` fallback
/// can decide without diverging on Unicode casing tables).
pub(crate) fn equal_path_ordinal_ignore_case(left: &[u16], right: &[u16]) -> Option<bool> {
    if left.len() != right.len() {
        return Some(false);
    }
    for (&a, &b) in left.iter().zip(right.iter()) {
        if a == b {
            continue;
        }
        if a < 0x0080 && b < 0x0080 {
            if to_ascii_lower(a) != to_ascii_lower(b) {
                return Some(false);
            }
        } else {
            return None;
        }
    }
    Some(true)
}

/// Trims a single trailing `\` from a normalized Windows full path unless it is a
/// drive root (`X:\`).
pub(crate) fn trim_ending_directory_separator(units: &[u16]) -> &[u16] {
    if units.len() == 3 && units[1] == COLON && units[2] == BACKSLASH {
        return units;
    }
    if units.last() == Some(&BACKSLASH) && units.len() > 1 {
        &units[..units.len() - 1]
    } else {
        units
    }
}

/// Splits a normalized Windows full path into `(parent, file_name)` matching
/// `Path.GetDirectoryName` and `Path.GetFileName`.
pub(crate) fn split_parent_and_file_name(full: &[u16]) -> Option<(&[u16], &[u16])> {
    let sep_pos = full.iter().rposition(|&u| u == BACKSLASH)?;
    let file_name = &full[sep_pos + 1..];
    let parent = if sep_pos == 2 && full.get(1) == Some(&COLON) {
        &full[..=sep_pos]
    } else {
        &full[..sep_pos]
    };
    Some((parent, file_name))
}

fn get_full_path_name(input: &[u16]) -> Option<Vec<u16>> {
    if is_blank(input) || input.len() >= MAX_PATH_UNITS {
        return None;
    }
    let mut nul_input = Vec::with_capacity(input.len() + 1);
    nul_input.extend_from_slice(input);
    nul_input.push(0);

    let mut buffer = vec![0u16; 512];
    let needed = unsafe { GetFullPathNameW(PCWSTR(nul_input.as_ptr()), Some(&mut buffer), None) };
    if needed == 0 {
        return None;
    }
    let needed_usize = needed as usize;
    if needed_usize > MAX_PATH_UNITS {
        return None;
    }
    if needed_usize < buffer.len() {
        buffer.truncate(needed_usize);
        return Some(buffer);
    }

    // Buffer was too small: `needed` includes the terminating NUL.
    buffer.resize(needed_usize, 0);
    let written = unsafe { GetFullPathNameW(PCWSTR(nul_input.as_ptr()), Some(&mut buffer), None) };
    if written == 0 || (written as usize) >= buffer.len() {
        return None;
    }
    buffer.truncate(written as usize);
    Some(buffer)
}

fn check_safe_root_units(root_units: &[u16]) -> i32 {
    if is_blank(root_units) || root_units.len() >= MAX_PATH_UNITS {
        return IPC_PATH_NO_VERDICT;
    }
    let mut nul_root = Vec::with_capacity(root_units.len() + 1);
    nul_root.extend_from_slice(root_units);
    nul_root.push(0);

    let attrs = unsafe { GetFileAttributesW(PCWSTR(nul_root.as_ptr())) };
    if attrs == INVALID_FILE_ATTRIBUTES {
        return IPC_ROOT_SAFE;
    }
    let is_dir = (attrs & FILE_ATTRIBUTE_DIRECTORY.0) != 0;
    let is_reparse = (attrs & FILE_ATTRIBUTE_REPARSE_POINT.0) != 0;
    if is_dir && is_reparse {
        IPC_ROOT_REPARSE_POINT
    } else {
        IPC_ROOT_SAFE
    }
}

fn check_path_exists_units(full_units: &[u16]) -> Option<bool> {
    if full_units.is_empty() || full_units.len() >= MAX_PATH_UNITS {
        return None;
    }
    let mut nul_path = Vec::with_capacity(full_units.len() + 1);
    nul_path.extend_from_slice(full_units);
    nul_path.push(0);

    let attrs = unsafe { GetFileAttributesW(PCWSTR(nul_path.as_ptr())) };
    if attrs != INVALID_FILE_ATTRIBUTES {
        return Some(true);
    }
    let err = unsafe { GetLastError() };
    if err == ERROR_FILE_NOT_FOUND || err == ERROR_PATH_NOT_FOUND {
        Some(false)
    } else {
        None
    }
}

fn validate_output_path_impl(root_input: &[u16], path_input: &[u16]) -> (i32, Option<Vec<u16>>) {
    let Some(root_full) = get_full_path_name(root_input) else {
        return (IPC_PATH_NO_VERDICT, None);
    };
    let Some(path_full) = get_full_path_name(path_input) else {
        return (IPC_PATH_NO_VERDICT, None);
    };

    let root_trimmed = trim_ending_directory_separator(&root_full);
    let Some((parent, file_name)) = split_parent_and_file_name(&path_full) else {
        return (IPC_PATH_INVALID_SHAPE, None);
    };

    if !is_generated_guid_json_name(file_name) {
        return (IPC_PATH_INVALID_SHAPE, None);
    }

    match equal_path_ordinal_ignore_case(parent, root_trimmed) {
        Some(true) => {}
        Some(false) => return (IPC_PATH_INVALID_SHAPE, None),
        None => return (IPC_PATH_NO_VERDICT, None),
    }

    match check_safe_root_units(root_trimmed) {
        IPC_ROOT_SAFE => {}
        IPC_ROOT_REPARSE_POINT => return (IPC_PATH_ROOT_REPARSE_POINT, None),
        _ => return (IPC_PATH_NO_VERDICT, None),
    }

    match check_path_exists_units(&path_full) {
        Some(false) => (IPC_PATH_VALID, Some(path_full)),
        Some(true) => (IPC_PATH_ALREADY_EXISTS, None),
        None => (IPC_PATH_NO_VERDICT, None),
    }
}

/// Checks whether `root_path` is a safe (non-reparse-point) Worker IPC root directory.
///
/// Returns:
/// - `0`: safe (does not exist, or exists as an ordinary non-reparse-point directory)
/// - `1`: unsafe (existing directory with `FILE_ATTRIBUTE_REPARSE_POINT`)
/// - `-1`: invalid input or unexpected error (caller falls back to managed check)
///
/// # Safety
/// `root_path`, when non-null, must point to a NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_worker_ipc_check_safe_root(root_path: *const u16) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let Some(units) = read_bounded_utf16_units(root_path, MAX_PATH_UNITS) else {
            return IPC_PATH_NO_VERDICT;
        };
        check_safe_root_units(&units)
    }))
    .unwrap_or(IPC_PATH_NO_VERDICT)
}

/// Validates that `candidate_path` is a direct-child `<32-hex-guid>.json` file under
/// `root_path`, that `root_path` is not a reparse point, and that `candidate_path`
/// does not already exist.
///
/// Returns:
/// - `0`: valid; if `out_full` is non-null, writes NUL-terminated normalized UTF-16 path
/// - `1`: invalid path shape (not direct child or not 32-hex GUID `.json`)
/// - `2`: IPC root is a reparse point (junction/symlink)
/// - `3`: output file or directory already exists (no-clobber violation)
/// - `-1`: invalid input, buffer too small, non-ASCII case mismatch, or internal error
///
/// # Safety
/// `root_path` and `candidate_path` must point to NUL-terminated UTF-16 strings.
/// `out_full`, when non-null, must be writable for `out_capacity` `u16` units.
/// `out_len`, when non-null, must be a valid writable pointer.
#[no_mangle]
pub unsafe extern "C" fn spanky_worker_ipc_validate_output_path(
    root_path: *const u16,
    candidate_path: *const u16,
    out_full: *mut u16,
    out_capacity: u32,
    out_len: *mut u32,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if !out_len.is_null() {
            *out_len = 0;
        }
        let Some(root_units) = read_bounded_utf16_units(root_path, MAX_PATH_UNITS) else {
            return IPC_PATH_NO_VERDICT;
        };
        let Some(path_units) = read_bounded_utf16_units(candidate_path, MAX_PATH_UNITS) else {
            return IPC_PATH_NO_VERDICT;
        };

        let (status, full_opt) = validate_output_path_impl(&root_units, &path_units);
        if status != IPC_PATH_VALID {
            return status;
        }
        let Some(full) = full_opt else {
            return IPC_PATH_NO_VERDICT;
        };
        let Ok(len_u32) = u32::try_from(full.len()) else {
            return IPC_PATH_NO_VERDICT;
        };
        if !out_len.is_null() {
            *out_len = len_u32;
        }
        if !out_full.is_null() {
            let required = full.len().saturating_add(1);
            if (out_capacity as usize) < required {
                return IPC_PATH_NO_VERDICT;
            }
            std::ptr::copy_nonoverlapping(full.as_ptr(), out_full, full.len());
            *out_full.add(full.len()) = 0;
        }
        IPC_PATH_VALID
    }))
    .unwrap_or(IPC_PATH_NO_VERDICT)
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::fs;
    use std::path::PathBuf;
    use std::time::{SystemTime, UNIX_EPOCH};

    fn to_wide(s: &str) -> Vec<u16> {
        s.encode_utf16().collect()
    }

    fn to_wide_nul(s: &str) -> Vec<u16> {
        s.encode_utf16().chain(std::iter::once(0)).collect()
    }

    fn unique_temp_dir(tag: &str) -> PathBuf {
        let nanos = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .map(|d| d.as_nanos())
            .unwrap_or(0);
        let dir = std::env::temp_dir().join(format!(
            "spanky-ipc-sec-test-{tag}-{}-{nanos}",
            std::process::id()
        ));
        let _ = fs::create_dir_all(&dir);
        dir
    }

    #[test]
    fn guid_json_name_accepts_valid_and_rejects_malformed() {
        assert!(is_generated_guid_json_name(&to_wide(
            "0123456789abcdefABCDEF0123456789.json"
        )));
        assert!(is_generated_guid_json_name(&to_wide(
            "ffffffffffffffffffffffffffffffff.JSON"
        )));

        for bad in [
            "overwrite-target.json",
            "0123456789abcdef0123456789abcdef.txt",
            "0123456789abcdef0123456789abcde.json", // 31 hex chars
            "0123456789abcdef0123456789abcdef0.json", // 33 hex chars
            "not-a-guid-valueaaaaaaaaaaaaaaaa.json", // non-hex
            "01234567-89ab-cdef-0123-456789abcdef.json",
            ".json",
            "",
        ] {
            assert!(
                !is_generated_guid_json_name(&to_wide(bad)),
                "unexpectedly accepted {bad:?}"
            );
        }
    }

    #[test]
    fn path_comparison_and_splitting_handle_case_and_drive_roots() {
        assert_eq!(
            equal_path_ordinal_ignore_case(
                &to_wide(r"C:\Temp\Worker-IPC"),
                &to_wide(r"c:\temp\worker-ipc")
            ),
            Some(true)
        );
        assert_eq!(
            equal_path_ordinal_ignore_case(
                &to_wide(r"C:\Temp\Worker-IPC-Prefix"),
                &to_wide(r"C:\Temp\Worker-IPC")
            ),
            Some(false)
        );
        // Identical non-ASCII code units succeed without fallback.
        assert_eq!(
            equal_path_ordinal_ignore_case(
                &to_wide(r"C:\Users\Špánka\ipc"),
                &to_wide(r"c:\users\Špánka\IPC")
            ),
            Some(true)
        );
        // Differing non-ASCII code units defer to managed OrdinalIgnoreCase.
        assert_eq!(
            equal_path_ordinal_ignore_case(
                &to_wide(r"C:\Users\Špánka"),
                &to_wide(r"C:\Users\špánka")
            ),
            None
        );

        let drive_root = to_wide(r"C:\");
        assert_eq!(
            trim_ending_directory_separator(&drive_root),
            &drive_root[..]
        );

        let normal = to_wide(r"C:\Temp\worker-ipc\");
        assert_eq!(
            trim_ending_directory_separator(&normal),
            &to_wide(r"C:\Temp\worker-ipc")[..]
        );

        let root_child = to_wide(r"C:\0123456789abcdef0123456789abcdef.json");
        let (parent, name) = split_parent_and_file_name(&root_child).expect("split drive child");
        assert_eq!(parent, &to_wide(r"C:\")[..]);
        assert_eq!(name, &to_wide("0123456789abcdef0123456789abcdef.json")[..]);
    }

    #[test]
    fn ffi_validates_good_path_and_rejects_unsafe_and_existing_paths() {
        let base = unique_temp_dir("validate");
        let root = base.join("worker-ipc");
        fs::create_dir_all(&root).expect("create root");

        let guid = "0123456789abcdef0123456789abcdef";
        let good = root.join(format!("{guid}.json"));
        let root_w = to_wide_nul(&root.to_string_lossy());
        let good_w = to_wide_nul(&good.to_string_lossy());

        let mut out_buf = vec![0u16; 4096];
        let mut out_len = 0u32;
        let rc = unsafe {
            spanky_worker_ipc_validate_output_path(
                root_w.as_ptr(),
                good_w.as_ptr(),
                out_buf.as_mut_ptr(),
                out_buf.len() as u32,
                &mut out_len,
            )
        };
        assert_eq!(rc, IPC_PATH_VALID);
        let returned = String::from_utf16_lossy(&out_buf[..out_len as usize]);
        assert!(returned.eq_ignore_ascii_case(&good.to_string_lossy()));

        // Nested path rejected.
        let nested = root.join("nested").join(format!("{guid}.json"));
        let nested_w = to_wide_nul(&nested.to_string_lossy());
        let rc_nested = unsafe {
            spanky_worker_ipc_validate_output_path(
                root_w.as_ptr(),
                nested_w.as_ptr(),
                std::ptr::null_mut(),
                0,
                std::ptr::null_mut(),
            )
        };
        assert_eq!(rc_nested, IPC_PATH_INVALID_SHAPE);

        // Sibling prefix path rejected.
        let prefix = base.join("worker-ipc-prefix").join(format!("{guid}.json"));
        let prefix_w = to_wide_nul(&prefix.to_string_lossy());
        let rc_prefix = unsafe {
            spanky_worker_ipc_validate_output_path(
                root_w.as_ptr(),
                prefix_w.as_ptr(),
                std::ptr::null_mut(),
                0,
                std::ptr::null_mut(),
            )
        };
        assert_eq!(rc_prefix, IPC_PATH_INVALID_SHAPE);

        // Non-GUID filename rejected.
        let arbitrary = root.join("overwrite-target.json");
        let arbitrary_w = to_wide_nul(&arbitrary.to_string_lossy());
        let rc_arb = unsafe {
            spanky_worker_ipc_validate_output_path(
                root_w.as_ptr(),
                arbitrary_w.as_ptr(),
                std::ptr::null_mut(),
                0,
                std::ptr::null_mut(),
            )
        };
        assert_eq!(rc_arb, IPC_PATH_INVALID_SHAPE);

        // Existing file rejected (no-clobber).
        fs::write(&good, b"{\"keep\":true}").expect("write existing file");
        let rc_exists = unsafe {
            spanky_worker_ipc_validate_output_path(
                root_w.as_ptr(),
                good_w.as_ptr(),
                std::ptr::null_mut(),
                0,
                std::ptr::null_mut(),
            )
        };
        assert_eq!(rc_exists, IPC_PATH_ALREADY_EXISTS);

        // Existing directory with GUID.json name also rejected.
        let dir_clash = root.join("fedcba9876543210fedcba9876543210.json");
        fs::create_dir_all(&dir_clash).expect("create dir clash");
        let dir_clash_w = to_wide_nul(&dir_clash.to_string_lossy());
        let rc_dir = unsafe {
            spanky_worker_ipc_validate_output_path(
                root_w.as_ptr(),
                dir_clash_w.as_ptr(),
                std::ptr::null_mut(),
                0,
                std::ptr::null_mut(),
            )
        };
        assert_eq!(rc_dir, IPC_PATH_ALREADY_EXISTS);

        // Root itself is safe (ordinary directory).
        assert_eq!(
            unsafe { spanky_worker_ipc_check_safe_root(root_w.as_ptr()) },
            IPC_ROOT_SAFE
        );

        // Non-existent root is safe.
        let missing_w = to_wide_nul(&base.join("does-not-exist").to_string_lossy());
        assert_eq!(
            unsafe { spanky_worker_ipc_check_safe_root(missing_w.as_ptr()) },
            IPC_ROOT_SAFE
        );

        // Null pointers return no verdict safely.
        assert_eq!(
            unsafe { spanky_worker_ipc_check_safe_root(std::ptr::null()) },
            IPC_PATH_NO_VERDICT
        );
        assert_eq!(
            unsafe {
                spanky_worker_ipc_validate_output_path(
                    std::ptr::null(),
                    good_w.as_ptr(),
                    std::ptr::null_mut(),
                    0,
                    std::ptr::null_mut(),
                )
            },
            IPC_PATH_NO_VERDICT
        );

        let _ = fs::remove_dir_all(&base);
    }
}
