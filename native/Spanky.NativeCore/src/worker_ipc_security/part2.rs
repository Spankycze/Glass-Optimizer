use super::*;
use super::part1::*;

pub(super) fn check_path_exists_units(full_units: &[u16]) -> Option<bool> {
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

pub(super) fn validate_output_path_impl(root_input: &[u16], path_input: &[u16]) -> (i32, Option<Vec<u16>>) {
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
