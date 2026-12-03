//! One-shot file metadata read through `kernel32`.
//!
//! The managed caller used to pay a `FileInfo` stat plus a separate handle open,
//! query and close for the same file. `GetFileInformationByHandle` already
//! carries size, both timestamps and the physical file identity, so one
//! `CreateFileW`/query/close sequence answers everything the caller compares.
//!
//! Only the answer that can be proven from the open itself is reported here.
//! Any other failure is `INDETERMINATE`, which keeps the caller's existing
//! stat-based decision for directories, locked files and access-denied parents
//! instead of inventing an existence verdict the old code never produced.

use windows::core::PCWSTR;
use windows::Win32::Foundation::{CloseHandle, GetLastError};
use windows::Win32::Storage::FileSystem::{
    CreateFileW, GetFileInformationByHandle, BY_HANDLE_FILE_INFORMATION, FILE_ATTRIBUTE_NORMAL,
    FILE_SHARE_DELETE, FILE_SHARE_READ, FILE_SHARE_WRITE, OPEN_EXISTING,
};

const GENERIC_READ: u32 = 0x8000_0000;

/// `MISSING` is the answer of the file system; `INDETERMINATE` deliberately
/// leaves the decision to the caller because a refused open says nothing about
/// whether the file exists.
pub const READ: i32 = 1;
pub const MISSING: i32 = 0;
pub const INDETERMINATE: i32 = -1;

const ERROR_FILE_NOT_FOUND: u32 = 2;
const ERROR_PATH_NOT_FOUND: u32 = 3;

/// Size, both timestamps the caller compares and the physical identity of the
/// file. Timestamps stay raw `FILETIME` ticks so the caller keeps using the
/// same conversion it already uses for `FileInfo`.
pub struct Metadata {
    pub length: i64,
    pub creation_100ns: u64,
    pub last_write_100ns: u64,
    pub identity: u64,
}

/// Reads `path` with the same share mode the managed `File.OpenHandle` call used
/// (`ReadWrite | Delete`) so an external atomic `File.Replace` is never blocked
/// by this probe.
pub fn read(path: &str) -> (i32, Option<Metadata>, u32) {
    let wide: Vec<u16> = path.encode_utf16().chain(std::iter::once(0)).collect();
    let Ok(handle) = (unsafe {
        CreateFileW(
            PCWSTR(wide.as_ptr()),
            GENERIC_READ,
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
            None,
            OPEN_EXISTING,
            FILE_ATTRIBUTE_NORMAL,
            None,
        )
    }) else {
        let code = unsafe { GetLastError() }.0;
        let answer = match code {
            ERROR_FILE_NOT_FOUND | ERROR_PATH_NOT_FOUND => MISSING,
            _ => INDETERMINATE,
        };
        return (answer, None, code);
    };

    let mut info = BY_HANDLE_FILE_INFORMATION::default();
    let queried = unsafe { GetFileInformationByHandle(handle, &mut info) };
    // The handle is released before the answer is examined, so no outcome can
    // leave it behind.
    let _ = unsafe { CloseHandle(handle) };
    let Err(error) = queried else {
        return (
            READ,
            Some(Metadata {
                length: ((u64::from(info.nFileSizeHigh) << 32) | u64::from(info.nFileSizeLow))
                    as i64,
                creation_100ns: filetime(&info.ftCreationTime),
                last_write_100ns: filetime(&info.ftLastWriteTime),
                identity: (u64::from(info.nFileIndexHigh) << 32) | u64::from(info.nFileIndexLow),
            }),
            0,
        );
    };
    // Same field, same shape: the failed open above writes the bare `GetLastError`
    // number and the documented contract of `spanky_get_file_metadata` promises a
    // raw Win32 code, but `windows` reports this failure as `HRESULT::from_win32`
    // (0x80070005). Left as `error.code()` the one column would mix both spellings.
    (
        INDETERMINATE,
        None,
        crate::event_log::win32_code(&error),
    )
}

fn filetime(value: &windows::Win32::Foundation::FILETIME) -> u64 {
    (u64::from(value.dwHighDateTime) << 32) | u64::from(value.dwLowDateTime)
}
