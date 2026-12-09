//! Log and file reads: bounded tails, recent journal lines and file identity.

use crate::{file_meta, log_tail, read_bounded_utf16};

/// Reads a bounded log tail as LTL1 count/length records; `-1` means no verdict.
///
/// # Safety
/// `path` and `cancel` must be valid pointers and `buffer` must match `capacity`.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_log_tail(
    path: *const u16,
    max_bytes: i32,
    max_lines: i32,
    cancel: *const i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(path) = read_bounded_utf16(path, 32767) else {
        return -1;
    };
    let Some(payload) = log_tail::read_tail(&path, max_bytes, max_lines, cancel) else {
        return -1;
    };
    if payload.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity < payload.len() {
        return -(payload.len() as isize);
    }
    std::ptr::copy_nonoverlapping(payload.as_ptr(), buffer, payload.len());
    payload.len() as isize
}

/// Reads reverse-tail non-empty lines as LTL1 records; `-1` means no verdict.
///
/// # Safety
/// `path` and `cancel` must be valid pointers and `buffer` must match `capacity`.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_journal_tail(
    path: *const u16,
    max_lines: i32,
    max_bytes: i32,
    cancel: *const i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(path) = read_bounded_utf16(path, 32767) else {
        return -1;
    };
    let Some(payload) = log_tail::read_recent_lines(&path, max_lines, max_bytes, cancel) else {
        return -1;
    };
    if payload.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity < payload.len() {
        return -(payload.len() as isize);
    }
    std::ptr::copy_nonoverlapping(payload.as_ptr(), buffer, payload.len());
    payload.len() as isize
}

/// Reads size, both timestamps and the physical file identity of `path` through
/// one `CreateFileW`/`GetFileInformationByHandle`/`CloseHandle` sequence.
/// Returns `1` when all four fields were written, `0` when the file system says
/// the file is absent, and `-1` when a refused open proves nothing (a locked or
/// access-denied file, a directory), so the caller keeps its own verdict.
/// `status` receives the raw Win32 code of a failed open or query.
///
/// # Safety
/// `path` must be a UTF-16 string of at most 32767 units and every out pointer,
/// when present, must be writable for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_file_metadata(
    path: *const u16,
    length: *mut i64,
    creation_100ns: *mut u64,
    last_write_100ns: *mut u64,
    identity: *mut u64,
    status: *mut u32,
) -> i32 {
    let Some(path) = read_bounded_utf16(path, 32767) else {
        return file_meta::INDETERMINATE;
    };
    let (answer, meta, code) = file_meta::read(&path);
    if !status.is_null() {
        std::ptr::write_unaligned(status, code);
    }
    let Some(meta) = meta else {
        return answer;
    };
    if length.is_null()
        || creation_100ns.is_null()
        || last_write_100ns.is_null()
        || identity.is_null()
    {
        return file_meta::INDETERMINATE;
    }
    std::ptr::write_unaligned(length, meta.length);
    std::ptr::write_unaligned(creation_100ns, meta.creation_100ns);
    std::ptr::write_unaligned(last_write_100ns, meta.last_write_100ns);
    std::ptr::write_unaligned(identity, meta.identity);
    answer
}
