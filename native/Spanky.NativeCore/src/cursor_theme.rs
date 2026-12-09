use std::ffi::c_void;

use windows::core::PCWSTR;
use windows::Win32::Foundation::{GetLastError, HANDLE};
use windows::Win32::UI::WindowsAndMessaging::{
    CopyImage, DestroyCursor, LoadCursorFromFileW, LoadImageW, SetSystemCursor,
    SystemParametersInfoW, HCURSOR, IMAGE_CURSOR, IMAGE_FLAGS, LR_LOADFROMFILE, SPIF_SENDCHANGE,
    SPIF_UPDATEINIFILE, SPI_SETCURSORS, SPI_SETDESKWALLPAPER, SYSTEM_CURSOR_ID,
    SYSTEM_PARAMETERS_INFO_UPDATE_FLAGS,
};

use crate::read_bounded_utf16_units;

const MAX_PATH_UNITS: usize = 32767;
const DEFAULT_DPI: u32 = 96;
const SHCNE_ASSOCCHANGED: u32 = 0x0800_0000;
const SHCNF_IDLIST: u32 = 0x0000;

#[link(name = "user32")]
extern "system" {
    fn GetDpiForSystem() -> u32;
}

#[link(name = "shell32")]
extern "system" {
    fn SHChangeNotify(event_id: u32, flags: u32, item1: *const c_void, item2: *const c_void);
}

struct CursorHandleGuard(HCURSOR);

impl CursorHandleGuard {
    fn new(handle: HCURSOR) -> Self {
        Self(handle)
    }

    fn raw(&self) -> HCURSOR {
        self.0
    }

    fn disarm(self) -> HCURSOR {
        let handle = self.0;
        std::mem::forget(self);
        handle
    }
}

impl Drop for CursorHandleGuard {
    fn drop(&mut self) {
        if !self.0.is_invalid() {
            // SAFETY: The guard exclusively owns this cursor handle and releases it once.
            let _ = unsafe { DestroyCursor(self.0) };
        }
    }
}

fn last_win32_error() -> i32 {
    // SAFETY: GetLastError has no pointer preconditions and reads thread-local error state.
    unsafe { GetLastError().0 as i32 }
}

unsafe fn write_out_error(out_error: *mut i32, code: i32) {
    if !out_error.is_null() {
        *out_error = code;
    }
}

fn validate_cursor_units(units: &[u16]) -> Result<(), i32> {
    let mut nul_terminated = Vec::with_capacity(units.len() + 1);
    nul_terminated.extend_from_slice(units);
    nul_terminated.push(0);
    // SAFETY: `nul_terminated` is a valid NUL-terminated UTF-16 path for the duration of the call.
    let loaded = unsafe {
        LoadImageW(
            None,
            PCWSTR(nul_terminated.as_ptr()),
            IMAGE_CURSOR,
            0,
            0,
            LR_LOADFROMFILE,
        )
    };
    match loaded {
        Ok(handle) if !handle.is_invalid() => {
            let _guard = CursorHandleGuard::new(HCURSOR(handle.0));
            Ok(())
        }
        Ok(_) => Err(last_win32_error()),
        Err(_) => Err(last_win32_error()),
    }
}

fn apply_cursor_units(units: &[u16], ocr: u32, size: i32, animated: bool) -> Result<(), i32> {
    let mut nul_terminated = Vec::with_capacity(units.len() + 1);
    nul_terminated.extend_from_slice(units);
    nul_terminated.push(0);

    // SAFETY: `nul_terminated` is NUL-terminated UTF-16 and lives across the Win32 call.
    let loaded_cursor = if animated {
        match unsafe { LoadCursorFromFileW(PCWSTR(nul_terminated.as_ptr())) } {
            Ok(cursor) if !cursor.is_invalid() => CursorHandleGuard::new(cursor),
            _ => return Err(last_win32_error()),
        }
    } else {
        match unsafe {
            LoadImageW(
                None,
                PCWSTR(nul_terminated.as_ptr()),
                IMAGE_CURSOR,
                size,
                size,
                LR_LOADFROMFILE,
            )
        } {
            Ok(handle) if !handle.is_invalid() => CursorHandleGuard::new(HCURSOR(handle.0)),
            _ => return Err(last_win32_error()),
        }
    };

    // SAFETY: `loaded_cursor` holds a valid cursor handle for the duration of CopyImage.
    let copied = match unsafe {
        CopyImage(
            HANDLE(loaded_cursor.raw().0),
            IMAGE_CURSOR,
            size,
            size,
            IMAGE_FLAGS(0),
        )
    } {
        Ok(handle) if !handle.is_invalid() => CursorHandleGuard::new(HCURSOR(handle.0)),
        _ => return Err(last_win32_error()),
    };

    // SAFETY: On success `SetSystemCursor` takes ownership of `copied` and destroys it;
    // on failure `copied` remains owned by the guard and is released on drop.
    let set_result = unsafe { SetSystemCursor(copied.raw(), SYSTEM_CURSOR_ID(ocr)) };
    match set_result {
        Ok(()) => {
            let _ = copied.disarm();
            Ok(())
        }
        Err(_) => Err(last_win32_error()),
    }
}

/// Returns the current system DPI, falling back to 96 if unavailable.
#[no_mangle]
pub extern "C" fn spanky_get_system_dpi() -> u32 {
    std::panic::catch_unwind(|| {
        // SAFETY: GetDpiForSystem takes no pointers and is available on Windows 10 1607+.
        let dpi = unsafe { GetDpiForSystem() };
        if dpi > 0 {
            dpi
        } else {
            DEFAULT_DPI
        }
    })
    .unwrap_or(DEFAULT_DPI)
}

/// Validates that a cursor file can be loaded by Win32 `LoadImageW`.
/// Returns `1` on valid file, `0` on Win32 load error (writes `*out_error`), `-1` on invalid arguments.
///
/// # Safety
/// `path` must be a valid NUL-terminated UTF-16 string and `out_error` null or writable.
#[no_mangle]
pub unsafe extern "C" fn spanky_validate_cursor_file(path: *const u16, out_error: *mut i32) -> i32 {
    std::panic::catch_unwind(|| {
        write_out_error(out_error, 0);
        let Some(units) = read_bounded_utf16_units(path, MAX_PATH_UNITS) else {
            return -1;
        };
        if units.is_empty() {
            return -1;
        }
        match validate_cursor_units(&units) {
            Ok(()) => 1,
            Err(code) => {
                write_out_error(out_error, code);
                0
            }
        }
    })
    .unwrap_or(-1)
}

/// Loads, copies and applies a single system cursor role via `SetSystemCursor`.
/// Returns `1` on success, `0` on Win32 failure (writes `*out_error`), `-1` on invalid arguments.
///
/// # Safety
/// `path` must be a valid NUL-terminated UTF-16 string and `out_error` null or writable.
#[no_mangle]
pub unsafe extern "C" fn spanky_apply_system_cursor(
    path: *const u16,
    ocr: u32,
    size: i32,
    animated: u8,
    out_error: *mut i32,
) -> i32 {
    std::panic::catch_unwind(|| {
        write_out_error(out_error, 0);
        if ocr == 0 || size <= 0 || animated > 1 {
            return -1;
        }
        let Some(units) = read_bounded_utf16_units(path, MAX_PATH_UNITS) else {
            return -1;
        };
        if units.is_empty() {
            return -1;
        }
        match apply_cursor_units(&units, ocr, size, animated != 0) {
            Ok(()) => 1,
            Err(code) => {
                write_out_error(out_error, code);
                0
            }
        }
    })
    .unwrap_or(-1)
}

/// Reloads system cursors from the active Windows cursor scheme using default INI + broadcast flags.
/// Returns `1` on success, `0` on Win32 failure.
#[no_mangle]
pub extern "C" fn spanky_reload_system_cursors() -> i32 {
    std::panic::catch_unwind(|| {
        // SAFETY: SPI_SETCURSORS expects a null pvParam pointer with INI update + broadcast flags.
        let ok = unsafe {
            SystemParametersInfoW(
                SPI_SETCURSORS,
                0,
                None,
                SPIF_UPDATEINIFILE | SPIF_SENDCHANGE,
            )
            .is_ok()
        };
        i32::from(ok)
    })
    .unwrap_or(0)
}

/// Reloads system cursors with explicit `SPIF_*` flags (`0..=3`, e.g. `0` for elevated WinUI).
/// Returns `1` on success, `0` on Win32 failure (writes `*out_error`), `-1` on invalid flags.
///
/// # Safety
/// `out_error` must be null or a valid writable pointer.
#[no_mangle]
pub unsafe extern "C" fn spanky_reload_system_cursors_flags(
    flags: u32,
    out_error: *mut i32,
) -> i32 {
    std::panic::catch_unwind(|| {
        write_out_error(out_error, 0);
        if flags > (SPIF_UPDATEINIFILE.0 | SPIF_SENDCHANGE.0) {
            return -1;
        }
        // SAFETY: SPI_SETCURSORS takes a null pvParam pointer and validated SPIF flags.
        match unsafe {
            SystemParametersInfoW(
                SPI_SETCURSORS,
                0,
                None,
                SYSTEM_PARAMETERS_INFO_UPDATE_FLAGS(flags),
            )
        } {
            Ok(()) => 1,
            Err(_) => {
                write_out_error(out_error, last_win32_error());
                0
            }
        }
    })
    .unwrap_or(-1)
}

/// Sets the desktop wallpaper via `SystemParametersInfoW(SPI_SETDESKWALLPAPER)`.
/// Empty string `""` is accepted (clears wallpaper on rollback).
/// Returns `1` on success, `0` on Win32 error (writes `*out_error`), `-1` on invalid arguments.
///
/// # Safety
/// `path` must be a valid NUL-terminated UTF-16 string and `out_error` null or writable.
#[no_mangle]
pub unsafe extern "C" fn spanky_set_desktop_wallpaper(
    path: *const u16,
    out_error: *mut i32,
) -> i32 {
    std::panic::catch_unwind(|| {
        write_out_error(out_error, 0);
        let Some(units) = read_bounded_utf16_units(path, MAX_PATH_UNITS) else {
            return -1;
        };
        let mut wide = Vec::with_capacity(units.len() + 1);
        wide.extend_from_slice(&units);
        wide.push(0);
        // SAFETY: `wide` is NUL-terminated UTF-16 and lives across the Win32 call.
        match unsafe {
            SystemParametersInfoW(
                SPI_SETDESKWALLPAPER,
                0,
                Some(wide.as_mut_ptr() as *mut c_void),
                SPIF_UPDATEINIFILE | SPIF_SENDCHANGE,
            )
        } {
            Ok(()) => 1,
            Err(_) => {
                write_out_error(out_error, last_win32_error());
                0
            }
        }
    })
    .unwrap_or(-1)
}

/// Broadcasts `SHChangeNotify(SHCNE_ASSOCCHANGED)` to refresh Explorer icon overlays/cache.
/// Returns `1` on completion.
#[no_mangle]
pub extern "C" fn spanky_notify_shell_assoc_changed() -> i32 {
    std::panic::catch_unwind(|| {
        // SAFETY: SHCNE_ASSOCCHANGED with SHCNF_IDLIST takes null item pointers.
        unsafe {
            SHChangeNotify(
                SHCNE_ASSOCCHANGED,
                SHCNF_IDLIST,
                std::ptr::null(),
                std::ptr::null(),
            );
        }
        1
    })
    .unwrap_or(0)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn wide_nul(text: &str) -> Vec<u16> {
        text.encode_utf16().chain(std::iter::once(0)).collect()
    }

    #[test]
    fn system_dpi_is_positive() {
        let dpi = spanky_get_system_dpi();
        assert!(dpi >= 72, "unexpected system DPI: {dpi}");
    }

    #[test]
    fn validate_cursor_rejects_null_empty_and_missing_file() {
        let mut err = -1;
        assert_eq!(
            unsafe { spanky_validate_cursor_file(std::ptr::null(), &mut err) },
            -1
        );
        let empty = [0u16];
        assert_eq!(
            unsafe { spanky_validate_cursor_file(empty.as_ptr(), &mut err) },
            -1
        );

        let missing = wide_nul(r"C:\__spanky_nonexistent_cursor_42__.cur");
        let rc = unsafe { spanky_validate_cursor_file(missing.as_ptr(), &mut err) };
        assert_eq!(rc, 0);
        assert_ne!(err, 0);
    }

    #[test]
    fn apply_cursor_rejects_invalid_arguments_without_mutating_system() {
        let mut err = 99;
        let path = wide_nul(r"C:\__spanky_nonexistent_cursor_42__.cur");
        assert_eq!(
            unsafe { spanky_apply_system_cursor(std::ptr::null(), 32512, 32, 0, &mut err) },
            -1
        );
        assert_eq!(
            unsafe { spanky_apply_system_cursor(path.as_ptr(), 0, 32, 0, &mut err) },
            -1
        );
        assert_eq!(
            unsafe { spanky_apply_system_cursor(path.as_ptr(), 32512, 0, 0, &mut err) },
            -1
        );
        assert_eq!(
            unsafe { spanky_apply_system_cursor(path.as_ptr(), 32512, 32, 2, &mut err) },
            -1
        );
        assert_eq!(err, 0);
    }

    #[test]
    fn wallpaper_and_cursor_flags_reject_invalid_arguments() {
        let mut err = 77;
        assert_eq!(
            unsafe { spanky_set_desktop_wallpaper(std::ptr::null(), &mut err) },
            -1
        );
        assert_eq!(err, 0);
        assert_eq!(
            unsafe { spanky_reload_system_cursors_flags(0x10, &mut err) },
            -1
        );
        assert_eq!(err, 0);
    }
}
