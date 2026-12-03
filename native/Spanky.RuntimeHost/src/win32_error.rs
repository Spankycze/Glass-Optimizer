use std::io;

use windows::core::Error;

const FACILITY_WIN32: u32 = 0x8007_0000;

/// Unpacks a Win32 failure carried in the `HRESULT::from_win32` form back to the
/// bare error number, leaving genuine COM statuses untouched.
pub fn win32_code(code: i32) -> i32 {
    if (code as u32) & 0xFFFF_0000 == FACILITY_WIN32 {
        code & 0x0000_FFFF
    } else {
        code
    }
}

/// `windows` reports `ERROR_ACCESS_DENIED` as `0x80070005`, while
/// `io::Error::from_raw_os_error` expects the bare Win32 number. Handing it the
/// HRESULT makes `kind()` degrade to `Uncategorized`, so every tolerance and
/// retry branch on the error kind dies silently and the log prints a negative
/// number instead of the code that explains the failure.
pub fn io_error(error: Error) -> io::Error {
    io::Error::from_raw_os_error(win32_code(error.code().0))
}
