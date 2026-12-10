use super::*;
use super::part2::*;

impl Drop for OwnedHandle {
    fn drop(&mut self) {
        if !self.0.is_invalid() && !self.0 .0.is_null() {
            // SAFETY: Handle was returned by `CreateFileW` and is owned exclusively here.
            let _ = unsafe { CloseHandle(self.0) };
        }
    }
}

impl Drop for OwnedFindHandle {
    fn drop(&mut self) {
        if !self.0.is_invalid() && !self.0 .0.is_null() {
            // SAFETY: Handle was returned by `FindFirstFileW` and is owned exclusively here.
            let _ = unsafe { FindClose(self.0) };
        }
    }
}

impl TempFileGuard {
    pub(super) fn new(wide_path: Vec<u16>) -> Self {
        Self {
            wide_path,
            armed: true,
        }
    }

    pub(super) fn disarm(&mut self) {
        self.armed = false;
    }
}

impl Drop for TempFileGuard {
    fn drop(&mut self) {
        if self.armed && !self.wide_path.is_empty() {
            // SAFETY: `wide_path` is NUL-terminated UTF-16. Best-effort cleanup of our own temp file.
            let _ = unsafe { DeleteFileW(PCWSTR(self.wide_path.as_ptr())) };
        }
    }
}

pub(super) fn to_wide_nul(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(std::iter::once(0)).collect()
}

pub(super) fn win32_error_to_rc(err: WIN32_ERROR) -> i32 {
    if err.0 == 0 {
        RC_INVALID_OR_INTERNAL
    } else if err.0 > i32::MAX as u32 {
        i32::MAX
    } else {
        err.0 as i32
    }
}

pub(super) fn is_already_exists_error(err: WIN32_ERROR) -> bool {
    err == ERROR_FILE_EXISTS || err == ERROR_ALREADY_EXISTS
}

pub(super) fn is_retryable_replace_error(err: WIN32_ERROR) -> bool {
    err == ERROR_ACCESS_DENIED
        || err == ERROR_SHARING_VIOLATION
        || err == ERROR_LOCK_VIOLATION
        || err == ERROR_FILE_EXISTS
        || err == ERROR_ALREADY_EXISTS
        || err == ERROR_FILE_NOT_FOUND
}

pub(super) fn is_replace_unsupported_error(err: WIN32_ERROR) -> bool {
    err == ERROR_NOT_SUPPORTED
        || err == ERROR_INVALID_FUNCTION
        || err == ERROR_UNABLE_TO_MOVE_REPLACEMENT
        || err == ERROR_UNABLE_TO_MOVE_REPLACEMENT_2
}

pub(super) fn retry_delay_ms(attempt: u32) -> u64 {
    20 + u64::from(attempt) * 30
}

pub(super) fn filetime_to_unix_secs(ft: FILETIME) -> Option<u64> {
    let ticks = (u64::from(ft.dwHighDateTime) << 32) | u64::from(ft.dwLowDateTime);
    let secs_since_1601 = ticks / 10_000_000;
    secs_since_1601.checked_sub(WINDOWS_TO_UNIX_EPOCH_SECS)
}

pub(super) fn now_unix_secs() -> Option<u64> {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .ok()
        .map(|d| d.as_secs())
}

pub(super) fn unique_temp_suffix() -> String {
    let pid = u64::from(std::process::id());
    let seq = TEMP_COUNTER.fetch_add(1, Ordering::Relaxed);
    let nanos = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_nanos() as u64)
        .unwrap_or(0);
    let hi = (pid << 32) ^ nanos.rotate_left(17);
    let lo = seq.wrapping_mul(0x9E37_79B9_7F4A_7C15) ^ nanos;
    format!("{hi:016x}{lo:016x}")
}

pub(super) fn find_data_name(find: &WIN32_FIND_DATAW) -> String {
    let end = find
        .cFileName
        .iter()
        .position(|&unit| unit == 0)
        .unwrap_or(find.cFileName.len());
    String::from_utf16_lossy(&find.cFileName[..end])
}

/// Removes clearly stale `<filename>.tmp.*` sidecars older than 10 minutes.
/// Never harms a live writer's fresh sidecar in another process.
pub(super) fn remove_stale_temps(path: &Path, now_secs: u64, stale_age_secs: u64) {
    let Some(parent) = path.parent() else {
        return;
    };
    if parent.as_os_str().is_empty() || !parent.is_dir() {
        return;
    }
    let Some(file_name) = path.file_name().and_then(|n| n.to_str()) else {
        return;
    };
    let Some(parent_str) = parent.to_str() else {
        return;
    };

    let pattern = if parent_str.ends_with('\\') || parent_str.ends_with('/') {
        format!("{parent_str}{file_name}.tmp.*")
    } else {
        format!("{parent_str}\\{file_name}.tmp.*")
    };
    let wide_pattern = to_wide_nul(&pattern);

    let mut find = WIN32_FIND_DATAW::default();
    // SAFETY: `wide_pattern` is NUL-terminated UTF-16 and `find` is a valid output buffer.
    let Ok(handle) = (unsafe { FindFirstFileW(PCWSTR(wide_pattern.as_ptr()), &mut find) }) else {
        return;
    };
    if handle == INVALID_HANDLE_VALUE || handle.0.is_null() {
        return;
    }
    let handle = OwnedFindHandle(handle);

    // Process the first entry returned by `FindFirstFileW` before calling `FindNextFileW`.
    loop {
        let is_dir = (find.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY.0) != 0;
        if !is_dir {
            if let Some(write_secs) = filetime_to_unix_secs(find.ftLastWriteTime) {
                if now_secs.saturating_sub(write_secs) > stale_age_secs {
                    let entry_name = find_data_name(&find);
                    if !entry_name.is_empty() && entry_name != "." && entry_name != ".." {
                        let full = parent.join(entry_name);
                        if let Some(full_str) = full.to_str() {
                            let wide_full = to_wide_nul(full_str);
                            // SAFETY: `wide_full` is NUL-terminated UTF-16; best-effort stale delete.
                            let _ = unsafe { DeleteFileW(PCWSTR(wide_full.as_ptr())) };
                        }
                    }
                }
            }
        }

        // SAFETY: `handle.0` is an active find handle and `find` is a valid output buffer.
        if unsafe { FindNextFileW(handle.0, &mut find) }.is_err() {
            break;
        }
    }
}

pub(super) fn create_new_and_flush(wide_path: &[u16], bytes: &[u8]) -> Result<(), WIN32_ERROR> {
    // SAFETY: `wide_path` is NUL-terminated UTF-16. `CREATE_NEW` refuses pre-existing files.
    let handle = match unsafe {
        CreateFileW(
            PCWSTR(wide_path.as_ptr()),
            GENERIC_WRITE.0,
            FILE_SHARE_NONE,
            None,
            CREATE_NEW,
            FILE_ATTRIBUTE_NORMAL,
            None,
        )
    } {
        Ok(h) if !h.is_invalid() && !h.0.is_null() => OwnedHandle(h),
        Ok(_) => return Err(unsafe { GetLastError() }),
        Err(_) => return Err(unsafe { GetLastError() }),
    };

    let mut offset = 0usize;
    while offset < bytes.len() {
        let end = (offset + WRITE_CHUNK_BYTES).min(bytes.len());
        let chunk = &bytes[offset..end];
        let mut written: u32 = 0;
        // SAFETY: `handle.0` is a valid writable file handle and `chunk` is a valid byte slice.
        if unsafe { WriteFile(handle.0, Some(chunk), Some(&mut written), None) }.is_err() {
            return Err(unsafe { GetLastError() });
        }
        if written == 0 {
            return Err(ERROR_ACCESS_DENIED);
        }
        offset += written as usize;
    }

    // Durability barrier: commit file bytes and metadata to stable storage before rename.
    // SAFETY: `handle.0` is a valid open file handle.
    if unsafe { FlushFileBuffers(handle.0) }.is_err() {
        return Err(unsafe { GetLastError() });
    }

    // `handle` drops here and closes before `ReplaceFileW` / `MoveFileExW`.
    Ok(())
}

pub(super) fn path_exists_wide(wide_path: &[u16]) -> bool {
    // SAFETY: `wide_path` is NUL-terminated UTF-16.
    let attrs = unsafe { GetFileAttributesW(PCWSTR(wide_path.as_ptr())) };
    attrs != INVALID_FILE_ATTRIBUTES
}

pub(crate) fn replace_file_atomic(temp_path: &str, dest_path: &str) -> Result<(), WIN32_ERROR> {
    let wide_temp = to_wide_nul(temp_path);
    let wide_dest = to_wide_nul(dest_path);
    replace_file_atomic_wide(&wide_temp, &wide_dest)
}
