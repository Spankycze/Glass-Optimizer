use super::*;
use super::part1::*;

pub(super) fn replace_file_atomic_wide(wide_temp: &[u16], wide_dest: &[u16]) -> Result<(), WIN32_ERROR> {
    // Phase 1: bounded retries of atomic ReplaceFileW (when dest exists) or MoveFileExW (when absent).
    for attempt in 0..REPLACE_ATTEMPTS {
        let result = if path_exists_wide(wide_dest) {
            // SAFETY: Both paths are NUL-terminated UTF-16; backup is null (no `.bak` clobber).
            unsafe {
                ReplaceFileW(
                    PCWSTR(wide_dest.as_ptr()),
                    PCWSTR(wide_temp.as_ptr()),
                    PCWSTR::null(),
                    REPLACEFILE_IGNORE_MERGE_ERRORS,
                    None,
                    None,
                )
            }
        } else {
            // SAFETY: Both paths are NUL-terminated UTF-16.
            unsafe {
                MoveFileExW(
                    PCWSTR(wide_temp.as_ptr()),
                    PCWSTR(wide_dest.as_ptr()),
                    MOVE_FILE_FLAGS(0),
                )
            }
        };

        if result.is_ok() {
            return Ok(());
        }

        let err = unsafe { GetLastError() };
        if is_replace_unsupported_error(err) {
            break;
        }
        if attempt + 1 < REPLACE_ATTEMPTS && is_retryable_replace_error(err) {
            thread::sleep(Duration::from_millis(retry_delay_ms(attempt)));
            continue;
        }
        break;
    }

    // Phase 2: bounded overwrite-rename compatibility fallback (`MoveFileExW` with `MOVEFILE_REPLACE_EXISTING`).
    let mut last_err = ERROR_ACCESS_DENIED;
    for attempt in 0..REPLACE_ATTEMPTS {
        // SAFETY: Both paths are NUL-terminated UTF-16.
        if unsafe {
            MoveFileExW(
                PCWSTR(wide_temp.as_ptr()),
                PCWSTR(wide_dest.as_ptr()),
                MOVEFILE_REPLACE_EXISTING,
            )
        }
        .is_ok()
        {
            return Ok(());
        }
        last_err = unsafe { GetLastError() };
        if attempt + 1 < REPLACE_ATTEMPTS && is_retryable_replace_error(last_err) {
            thread::sleep(Duration::from_millis(retry_delay_ms(attempt)));
            continue;
        }
        return Err(last_err);
    }

    Err(last_err)
}

pub(crate) fn write_bytes_atomic(dest_path: &str, bytes: &[u8]) -> Result<(), WIN32_ERROR> {
    let path = Path::new(dest_path);
    if let Some(parent) = path.parent() {
        if !parent.as_os_str().is_empty() && std::fs::create_dir_all(parent).is_err() {
            return Err(ERROR_PATH_NOT_FOUND);
        }
    }

    if let Some(now) = now_unix_secs() {
        remove_stale_temps(path, now, STALE_TEMP_AGE_SECS);
    }

    let wide_dest = to_wide_nul(dest_path);
    let mut last_err = ERROR_FILE_EXISTS;

    for _ in 0..MAX_UNIQUE_ATTEMPTS {
        let temp_path = format!("{dest_path}.tmp.{}", unique_temp_suffix());
        let wide_temp = to_wide_nul(&temp_path);

        match create_new_and_flush(&wide_temp, bytes) {
            Ok(()) => {
                let mut guard = TempFileGuard::new(wide_temp);
                replace_file_atomic_wide(&guard.wide_path, &wide_dest)?;
                guard.disarm();
                return Ok(());
            }
            Err(err) if is_already_exists_error(err) => {
                last_err = err;
                continue;
            }
            Err(err) => {
                // Best-effort remove partial sidecar if `CreateFileW` succeeded before write/flush failed.
                let _ = unsafe { DeleteFileW(PCWSTR(wide_temp.as_ptr())) };
                return Err(err);
            }
        }
    }

    Err(last_err)
}

pub(crate) fn write_durable_temp(temp_path: &str, bytes: &[u8]) -> Result<(), WIN32_ERROR> {
    let wide_temp = to_wide_nul(temp_path);
    create_new_and_flush(&wide_temp, bytes)
}

/// Atomically writes `bytes` to `path` via durable unique temp file + `FlushFileBuffers`
/// + `ReplaceFileW`/`MoveFileExW` with bounded retries.
///
/// Return codes:
/// - `0`: success
/// - `-1`: invalid arguments or internal error
/// - `> 0`: Win32 error code
#[no_mangle]
pub extern "C" fn spanky_atomic_write_bytes(path: *const u16, bytes: *const u8, len: usize) -> i32 {
    catch_unwind(|| {
        let Some(dest_path) = (unsafe { crate::read_bounded_utf16(path, MAX_PATH_UNITS) }) else {
            return RC_INVALID_OR_INTERNAL;
        };
        if dest_path.trim().is_empty() {
            return RC_INVALID_OR_INTERNAL;
        }
        let slice: &[u8] = if len == 0 {
            &[]
        } else if bytes.is_null() {
            return RC_INVALID_OR_INTERNAL;
        } else {
            // SAFETY: Caller passed a valid non-null buffer of `len` bytes.
            unsafe { std::slice::from_raw_parts(bytes, len) }
        };

        match write_bytes_atomic(&dest_path, slice) {
            Ok(()) => RC_OK,
            Err(err) => win32_error_to_rc(err),
        }
    })
    .unwrap_or(RC_INVALID_OR_INTERNAL)
}

/// Writes `bytes` to a new file at `path` using `CREATE_NEW` and commits with `FlushFileBuffers`.
///
/// Return codes:
/// - `0`: success
/// - `-2`: destination already exists (`ERROR_FILE_EXISTS` / `ERROR_ALREADY_EXISTS`)
/// - `-1`: invalid arguments or internal error
/// - `> 0`: Win32 error code
#[no_mangle]
pub extern "C" fn spanky_atomic_write_durable_temp(
    path: *const u16,
    bytes: *const u8,
    len: usize,
) -> i32 {
    catch_unwind(|| {
        let Some(temp_path) = (unsafe { crate::read_bounded_utf16(path, MAX_PATH_UNITS) }) else {
            return RC_INVALID_OR_INTERNAL;
        };
        if temp_path.trim().is_empty() {
            return RC_INVALID_OR_INTERNAL;
        }
        let slice: &[u8] = if len == 0 {
            &[]
        } else if bytes.is_null() {
            return RC_INVALID_OR_INTERNAL;
        } else {
            // SAFETY: Caller passed a valid non-null buffer of `len` bytes.
            unsafe { std::slice::from_raw_parts(bytes, len) }
        };

        match write_durable_temp(&temp_path, slice) {
            Ok(()) => RC_OK,
            Err(err) if is_already_exists_error(err) => RC_ALREADY_EXISTS,
            Err(err) => win32_error_to_rc(err),
        }
    })
    .unwrap_or(RC_INVALID_OR_INTERNAL)
}

/// Atomically replaces `dest_path` with `temp_path` using the bounded retry policy.
///
/// Return codes:
/// - `0`: success
/// - `-1`: invalid arguments or internal error
/// - `> 0`: Win32 error code
#[no_mangle]
pub extern "C" fn spanky_atomic_replace_file(temp_path: *const u16, dest_path: *const u16) -> i32 {
    catch_unwind(|| {
        let Some(temp) = (unsafe { crate::read_bounded_utf16(temp_path, MAX_PATH_UNITS) }) else {
            return RC_INVALID_OR_INTERNAL;
        };
        let Some(dest) = (unsafe { crate::read_bounded_utf16(dest_path, MAX_PATH_UNITS) }) else {
            return RC_INVALID_OR_INTERNAL;
        };
        if temp.trim().is_empty() || dest.trim().is_empty() {
            return RC_INVALID_OR_INTERNAL;
        }

        match replace_file_atomic(&temp, &dest) {
            Ok(()) => RC_OK,
            Err(err) => win32_error_to_rc(err),
        }
    })
    .unwrap_or(RC_INVALID_OR_INTERNAL)
}
