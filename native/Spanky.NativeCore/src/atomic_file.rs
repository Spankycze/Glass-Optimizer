//! Durable atomic file writes and replacements for `AtomicFileService`.
//!
//! Creates a unique sidecar in the destination directory with `CREATE_NEW`,
//! writes all bytes, commits them to stable storage with `FlushFileBuffers`,
//! closes the handle, and atomically swaps via `ReplaceFileW` / `MoveFileExW`
//! with bounded retries for transient sharing locks.

use std::panic::catch_unwind;
use std::path::Path;
use std::sync::atomic::{AtomicU64, Ordering};
use std::thread;
use std::time::{Duration, SystemTime, UNIX_EPOCH};

use windows::core::PCWSTR;
use windows::Win32::Foundation::{
    CloseHandle, GetLastError, ERROR_ACCESS_DENIED, ERROR_ALREADY_EXISTS, ERROR_FILE_EXISTS,
    ERROR_FILE_NOT_FOUND, ERROR_INVALID_FUNCTION, ERROR_LOCK_VIOLATION, ERROR_NOT_SUPPORTED,
    ERROR_PATH_NOT_FOUND, ERROR_SHARING_VIOLATION, ERROR_UNABLE_TO_MOVE_REPLACEMENT,
    ERROR_UNABLE_TO_MOVE_REPLACEMENT_2, FILETIME, GENERIC_WRITE, HANDLE, INVALID_HANDLE_VALUE,
    WIN32_ERROR,
};
use windows::Win32::Storage::FileSystem::{
    CreateFileW, DeleteFileW, FindClose, FindFirstFileW, FindNextFileW, FlushFileBuffers,
    GetFileAttributesW, MoveFileExW, ReplaceFileW, WriteFile, CREATE_NEW, FILE_ATTRIBUTE_DIRECTORY,
    FILE_ATTRIBUTE_NORMAL, FILE_SHARE_NONE, INVALID_FILE_ATTRIBUTES, MOVEFILE_REPLACE_EXISTING,
    MOVE_FILE_FLAGS, REPLACEFILE_IGNORE_MERGE_ERRORS, WIN32_FIND_DATAW,
};

const MAX_PATH_UNITS: usize = 32_767;
const STALE_TEMP_AGE_SECS: u64 = 10 * 60;
const WINDOWS_TO_UNIX_EPOCH_SECS: u64 = 11_644_473_600;
const WRITE_CHUNK_BYTES: usize = 1024 * 1024;
const MAX_UNIQUE_ATTEMPTS: usize = 8;
const REPLACE_ATTEMPTS: u32 = 4;

pub const RC_OK: i32 = 0;
pub const RC_INVALID_OR_INTERNAL: i32 = -1;
pub const RC_ALREADY_EXISTS: i32 = -2;

static TEMP_COUNTER: AtomicU64 = AtomicU64::new(1);

struct OwnedHandle(HANDLE);

impl Drop for OwnedHandle {
    fn drop(&mut self) {
        if !self.0.is_invalid() && !self.0 .0.is_null() {
            // SAFETY: Handle was returned by `CreateFileW` and is owned exclusively here.
            let _ = unsafe { CloseHandle(self.0) };
        }
    }
}

struct OwnedFindHandle(HANDLE);

impl Drop for OwnedFindHandle {
    fn drop(&mut self) {
        if !self.0.is_invalid() && !self.0 .0.is_null() {
            // SAFETY: Handle was returned by `FindFirstFileW` and is owned exclusively here.
            let _ = unsafe { FindClose(self.0) };
        }
    }
}

struct TempFileGuard {
    wide_path: Vec<u16>,
    armed: bool,
}

impl TempFileGuard {
    fn new(wide_path: Vec<u16>) -> Self {
        Self {
            wide_path,
            armed: true,
        }
    }

    fn disarm(&mut self) {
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

fn to_wide_nul(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(std::iter::once(0)).collect()
}

fn win32_error_to_rc(err: WIN32_ERROR) -> i32 {
    if err.0 == 0 {
        RC_INVALID_OR_INTERNAL
    } else if err.0 > i32::MAX as u32 {
        i32::MAX
    } else {
        err.0 as i32
    }
}

fn is_already_exists_error(err: WIN32_ERROR) -> bool {
    err == ERROR_FILE_EXISTS || err == ERROR_ALREADY_EXISTS
}

fn is_retryable_replace_error(err: WIN32_ERROR) -> bool {
    err == ERROR_ACCESS_DENIED
        || err == ERROR_SHARING_VIOLATION
        || err == ERROR_LOCK_VIOLATION
        || err == ERROR_FILE_EXISTS
        || err == ERROR_ALREADY_EXISTS
        || err == ERROR_FILE_NOT_FOUND
}

fn is_replace_unsupported_error(err: WIN32_ERROR) -> bool {
    err == ERROR_NOT_SUPPORTED
        || err == ERROR_INVALID_FUNCTION
        || err == ERROR_UNABLE_TO_MOVE_REPLACEMENT
        || err == ERROR_UNABLE_TO_MOVE_REPLACEMENT_2
}

fn retry_delay_ms(attempt: u32) -> u64 {
    20 + u64::from(attempt) * 30
}

fn filetime_to_unix_secs(ft: FILETIME) -> Option<u64> {
    let ticks = (u64::from(ft.dwHighDateTime) << 32) | u64::from(ft.dwLowDateTime);
    let secs_since_1601 = ticks / 10_000_000;
    secs_since_1601.checked_sub(WINDOWS_TO_UNIX_EPOCH_SECS)
}

fn now_unix_secs() -> Option<u64> {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .ok()
        .map(|d| d.as_secs())
}

fn unique_temp_suffix() -> String {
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

fn find_data_name(find: &WIN32_FIND_DATAW) -> String {
    let end = find
        .cFileName
        .iter()
        .position(|&unit| unit == 0)
        .unwrap_or(find.cFileName.len());
    String::from_utf16_lossy(&find.cFileName[..end])
}

/// Removes clearly stale `<filename>.tmp.*` sidecars older than 10 minutes.
/// Never harms a live writer's fresh sidecar in another process.
fn remove_stale_temps(path: &Path, now_secs: u64, stale_age_secs: u64) {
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

fn create_new_and_flush(wide_path: &[u16], bytes: &[u8]) -> Result<(), WIN32_ERROR> {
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

fn path_exists_wide(wide_path: &[u16]) -> bool {
    // SAFETY: `wide_path` is NUL-terminated UTF-16.
    let attrs = unsafe { GetFileAttributesW(PCWSTR(wide_path.as_ptr())) };
    attrs != INVALID_FILE_ATTRIBUTES
}

pub(crate) fn replace_file_atomic(temp_path: &str, dest_path: &str) -> Result<(), WIN32_ERROR> {
    let wide_temp = to_wide_nul(temp_path);
    let wide_dest = to_wide_nul(dest_path);
    replace_file_atomic_wide(&wide_temp, &wide_dest)
}

fn replace_file_atomic_wide(wide_temp: &[u16], wide_dest: &[u16]) -> Result<(), WIN32_ERROR> {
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

#[cfg(test)]
mod tests {
    use super::*;
    use std::fs;
    use std::path::PathBuf;
    use std::sync::Arc;

    struct TestDir(PathBuf);

    impl TestDir {
        fn new(label: &str) -> Self {
            let dir = std::env::temp_dir().join(format!(
                "spanky-atomic-test-{label}-{}",
                unique_temp_suffix()
            ));
            fs::create_dir_all(&dir).expect("create test temp dir");
            Self(dir)
        }
    }

    impl Drop for TestDir {
        fn drop(&mut self) {
            let _ = fs::remove_dir_all(&self.0);
        }
    }

    #[test]
    fn atomic_write_creates_replaces_and_preserves_legacy_backup() {
        let dir = TestDir::new("basic");
        let target = dir.0.join("state.json");
        let backup = dir.0.join("state.json.bak");
        fs::write(&backup, b"KEEP-BACKUP").expect("write legacy backup");

        let target_str = target.to_str().expect("utf8 path");
        assert!(write_bytes_atomic(target_str, b"FIRST").is_ok());
        assert_eq!(fs::read(&target).expect("read first"), b"FIRST");

        assert!(write_bytes_atomic(target_str, b"SECOND-PAYLOAD").is_ok());
        assert_eq!(fs::read(&target).expect("read second"), b"SECOND-PAYLOAD");
        assert_eq!(fs::read(&backup).expect("read backup"), b"KEEP-BACKUP");

        // Empty payload must also succeed via FFI even with a null pointer.
        let wide = to_wide_nul(target_str);
        assert_eq!(
            spanky_atomic_write_bytes(wide.as_ptr(), std::ptr::null(), 0),
            RC_OK
        );
        assert!(fs::read(&target).expect("read empty").is_empty());
    }

    #[test]
    fn durable_temp_refuses_existing_file_and_commits_bytes() {
        let dir = TestDir::new("durable-temp");
        let staged = dir.0.join("staged.tmp");
        let wide = to_wide_nul(staged.to_str().expect("utf8 path"));

        let payload = b"{\"staged\":true}";
        assert_eq!(
            spanky_atomic_write_durable_temp(wide.as_ptr(), payload.as_ptr(), payload.len()),
            RC_OK
        );
        assert_eq!(fs::read(&staged).expect("read staged"), payload);

        let second = b"OVERWRITE";
        assert_eq!(
            spanky_atomic_write_durable_temp(wide.as_ptr(), second.as_ptr(), second.len()),
            RC_ALREADY_EXISTS
        );
        assert_eq!(fs::read(&staged).expect("original preserved"), payload);
    }

    #[test]
    fn stale_temp_cleanup_reclaims_old_sidecar_and_keeps_live_sidecar() {
        let dir = TestDir::new("stale-cleanup");
        let target = dir.0.join("health.json");
        let stale = dir
            .0
            .join("health.json.tmp.aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
        let live = dir
            .0
            .join("health.json.tmp.bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb");
        fs::write(&stale, b"stale").expect("write stale");
        fs::write(&live, b"live").expect("write live");

        // Simulate "now" being 30 minutes in the future when checking stale age only for `stale`
        // by backdating `stale`'s last write time through Win32 `SetFileTime`? Simpler and
        // completely deterministic: test `remove_stale_temps` with a controlled `now_secs`:
        // first with `stale_age_secs = 600` at current time -> neither fresh file is removed.
        let now = now_unix_secs().expect("now");
        remove_stale_temps(&target, now, STALE_TEMP_AGE_SECS);
        assert!(stale.exists());
        assert!(live.exists());

        // Advancing `now` by 11 minutes makes both older than 10 minutes and reclaims them.
        remove_stale_temps(&target, now + STALE_TEMP_AGE_SECS + 60, STALE_TEMP_AGE_SECS);
        assert!(!stale.exists());
        assert!(!live.exists());
    }

    #[test]
    fn concurrent_atomic_writers_leave_complete_result_and_no_sidecars() {
        let dir = TestDir::new("concurrent");
        let target = Arc::new(dir.0.join("concurrent.json").to_string_lossy().into_owned());
        let mut handles = Vec::new();
        for idx in 0..8 {
            let path = Arc::clone(&target);
            handles.push(thread::spawn(move || {
                let payload = format!("WRITER-{idx}");
                write_bytes_atomic(&path, payload.as_bytes()).expect("concurrent write");
            }));
        }
        for handle in handles {
            handle.join().expect("join writer");
        }

        let content = fs::read_to_string(target.as_str()).expect("read final");
        assert!(content.starts_with("WRITER-"));
        let leftovers: Vec<_> = fs::read_dir(&dir.0)
            .expect("read dir")
            .filter_map(Result::ok)
            .filter(|e| e.file_name().to_string_lossy().contains(".tmp."))
            .collect();
        assert!(leftovers.is_empty(), "leftover sidecars: {leftovers:?}");
    }

    #[test]
    fn ffi_rejects_null_and_empty_arguments() {
        assert_eq!(
            spanky_atomic_write_bytes(std::ptr::null(), b"x".as_ptr(), 1),
            RC_INVALID_OR_INTERNAL
        );
        let valid_path = to_wide_nul("C:\\nonexistent\\file.tmp");
        assert_eq!(
            spanky_atomic_write_bytes(valid_path.as_ptr(), std::ptr::null(), 5),
            RC_INVALID_OR_INTERNAL
        );
        assert_eq!(
            spanky_atomic_write_durable_temp(std::ptr::null(), std::ptr::null(), 0),
            RC_INVALID_OR_INTERNAL
        );
        assert_eq!(
            spanky_atomic_replace_file(std::ptr::null(), valid_path.as_ptr()),
            RC_INVALID_OR_INTERNAL
        );
        assert_eq!(
            spanky_atomic_replace_file(valid_path.as_ptr(), std::ptr::null()),
            RC_INVALID_OR_INTERNAL
        );
    }
}
