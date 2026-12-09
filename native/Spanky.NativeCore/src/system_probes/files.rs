//! Log and journal tails, file metadata, NTFS trim and last-access reads.

use crate::file_meta;
use crate::log_tail;
use crate::read_bounded_utf16;
use windows::Win32::Foundation::ERROR_SUCCESS;
use windows::Win32::System::Registry::HKEY;
use windows::Win32::System::Registry::KEY_READ;
use windows::Win32::System::Registry::REG_DWORD;
use windows::Win32::System::Registry::REG_VALUE_TYPE;
use windows::Win32::System::Registry::RegCloseKey;
use windows::Win32::System::Registry::RegQueryValueExW;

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

/// Reads NTFS DeleteNotify state without changing the registry.
///
/// The value is an override, not the setting itself: Microsoft documents the
/// NTFS default as delete notifications enabled, and `fsutil behavior query
/// DisableDeleteNotify` reports `0` on a machine where the value does not exist.
/// Answering "no verdict" for an absent value therefore made a healthy default
/// machine look unmeasurable once its 24-hour cache expired. Only a key that
/// cannot be opened, a wrong value type or an out-of-range number stays
/// unanswered; a present value always wins over the default.
///
/// # Safety
/// `enabled` must point to writable storage for one `i32`.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_read_ntfs_trim_state(enabled: *mut i32) -> i32 {
    use windows::Win32::System::Registry::{HKEY_LOCAL_MACHINE, RegOpenKeyExW};
    if enabled.is_null() {
        return 0;
    }
    let path = windows::core::w!("SYSTEM\\CurrentControlSet\\Control\\FileSystem");
    let name = windows::core::w!("NtfsDisableDeleteNotify");
    let mut key = HKEY::default();
    if RegOpenKeyExW(HKEY_LOCAL_MACHINE, path, Some(0), KEY_READ, &mut key).is_err() {
        return 0;
    }
    let mut kind = REG_VALUE_TYPE::default();
    let mut value = 0i32;
    let mut size = std::mem::size_of::<i32>() as u32;
    let result = RegQueryValueExW(
        key,
        name,
        None,
        Some(&mut kind),
        Some((&mut value as *mut i32).cast()),
        Some(&mut size),
    );
    let _ = RegCloseKey(key);
    if result == windows::Win32::Foundation::ERROR_FILE_NOT_FOUND {
        *enabled = 1;
        return 1;
    }
    if result != ERROR_SUCCESS
        || kind != REG_DWORD
        || size != std::mem::size_of::<i32>() as u32
        || !(0..=1).contains(&value)
    {
        return 0;
    }
    *enabled = i32::from(value == 0);
    1
}

/// Reads the last-access update mode the way `fsutil behavior query
/// disablelastaccess` reports it. Bit 31 of the stored DWORD is the
/// user-managed marker and the tool prints only the low 31 bits, so the
/// marker is masked here instead of arriving as 2147483649. An absent value
/// yields no verdict: the fallback default cannot be observed on this
/// machine, and guessing it would report a policy Windows never stored.
///
/// # Safety
/// `mode` must be valid and writable for one `i32`.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_read_last_access_mode(mode: *mut i32) -> i32 {
    use windows::Win32::System::Registry::{HKEY_LOCAL_MACHINE, RegOpenKeyExW};
    if mode.is_null() {
        return 0;
    }
    let path = windows::core::w!("SYSTEM\\CurrentControlSet\\Control\\FileSystem");
    let name = windows::core::w!("NtfsDisableLastAccessUpdate");
    let mut key = HKEY::default();
    if RegOpenKeyExW(HKEY_LOCAL_MACHINE, path, Some(0), KEY_READ, &mut key).is_err() {
        return 0;
    }
    let mut kind = REG_VALUE_TYPE::default();
    let mut stored = 0u32;
    let mut size = std::mem::size_of::<u32>() as u32;
    let result = RegQueryValueExW(
        key,
        name,
        None,
        Some(&mut kind),
        Some((&mut stored as *mut u32).cast()),
        Some(&mut size),
    );
    let _ = RegCloseKey(key);
    if result != ERROR_SUCCESS || kind != REG_DWORD || size != std::mem::size_of::<u32>() as u32 {
        return 0;
    }
    let masked = (stored & 0x7fff_ffff) as i32;
    if !(0..=3).contains(&masked) {
        return 0;
    }
    *mode = masked;
    1
}
