use std::ffi::c_void;
use std::fs::OpenOptions;
use std::io::ErrorKind;
use std::path::PathBuf;
use std::thread;
use std::time::Duration;

use windows::Win32::Foundation::GetLastError;

use crate::{read_bounded_utf16, write_text};

const MAX_PATH_UNITS: usize = 32767;
const MAX_CLIPBOARD_UNITS: u32 = 4 * 1024 * 1024;
const GMEM_MOVEABLE: u32 = 0x0002;
const CF_UNICODETEXT: u32 = 13;
const HWND_MESSAGE: isize = -3;

#[link(name = "user32")]
extern "system" {
    fn CreateWindowExW(
        ex_style: u32,
        class_name: *const u16,
        window_name: *const u16,
        style: u32,
        x: i32,
        y: i32,
        width: i32,
        height: i32,
        parent: isize,
        menu: isize,
        instance: isize,
        param: *const c_void,
    ) -> isize;
    fn DestroyWindow(hwnd: isize) -> i32;
    fn OpenClipboard(hwnd: isize) -> i32;
    fn CloseClipboard() -> i32;
    fn EmptyClipboard() -> i32;
    fn SetClipboardData(format: u32, handle: isize) -> isize;
}

#[link(name = "kernel32")]
extern "system" {
    fn GlobalAlloc(flags: u32, bytes: usize) -> isize;
    fn GlobalLock(handle: isize) -> *mut c_void;
    fn GlobalUnlock(handle: isize) -> i32;
    fn GlobalFree(handle: isize) -> isize;
}

struct WindowGuard(isize);
impl Drop for WindowGuard {
    fn drop(&mut self) {
        if self.0 != 0 {
            // SAFETY: The guard exclusively owns this message-only window.
            let _ = unsafe { DestroyWindow(self.0) };
        }
    }
}

struct GlobalMemGuard(isize);
impl GlobalMemGuard {
    fn disarm(self) {
        std::mem::forget(self);
    }
}
impl Drop for GlobalMemGuard {
    fn drop(&mut self) {
        if self.0 != 0 {
            // SAFETY: The guard owns the global allocation until handed to SetClipboardData.
            let _ = unsafe { GlobalFree(self.0) };
        }
    }
}

struct ClipboardGuard(bool);
impl Drop for ClipboardGuard {
    fn drop(&mut self) {
        if self.0 {
            // SAFETY: OpenClipboard succeeded on this thread.
            let _ = unsafe { CloseClipboard() };
        }
    }
}

fn last_win32_error() -> i32 {
    // SAFETY: GetLastError has no pointer preconditions.
    unsafe { GetLastError().0 as i32 }
}

fn set_clipboard_unicode_units(units: &[u16]) -> Result<(), i32> {
    let byte_len = units
        .len()
        .checked_add(1)
        .and_then(|n| n.checked_mul(std::mem::size_of::<u16>()))
        .ok_or(87i32)?;

    // SAFETY: GlobalAlloc returns a movable memory handle or 0 on failure.
    let raw_mem = unsafe { GlobalAlloc(GMEM_MOVEABLE, byte_len) };
    if raw_mem == 0 {
        return Err(last_win32_error());
    }
    let mem = GlobalMemGuard(raw_mem);

    let class_name: Vec<u16> = "STATIC\0".encode_utf16().collect();
    let title: Vec<u16> = "SpankyClipboardOwner\0".encode_utf16().collect();
    // SAFETY: Message-only STATIC owner window requires no visible UI or message loop.
    let raw_hwnd = unsafe {
        CreateWindowExW(
            0,
            class_name.as_ptr(),
            title.as_ptr(),
            0,
            0,
            0,
            0,
            0,
            HWND_MESSAGE,
            0,
            0,
            std::ptr::null(),
        )
    };
    if raw_hwnd == 0 {
        return Err(last_win32_error());
    }
    let _owner = WindowGuard(raw_hwnd);

    // SAFETY: `mem.0` is a valid movable handle of size `byte_len`.
    let locked = unsafe { GlobalLock(mem.0) };
    if locked.is_null() {
        return Err(last_win32_error());
    }
    // SAFETY: `locked` is writable for `units.len() + 1` UTF-16 code units;
    // `copy_nonoverlapping` onto `u8` has no alignment requirement.
    unsafe {
        let dst = locked as *mut u8;
        let src = units.as_ptr() as *const u8;
        std::ptr::copy_nonoverlapping(src, dst, std::mem::size_of_val(units));
        *dst.add(units.len() * 2) = 0;
        *dst.add(units.len() * 2 + 1) = 0;
        let _ = GlobalUnlock(mem.0);
    }

    let mut opened = false;
    for _ in 0..5 {
        // SAFETY: `raw_hwnd` is a live message-only window owned by this thread.
        if unsafe { OpenClipboard(raw_hwnd) } != 0 {
            opened = true;
            break;
        }
        thread::sleep(Duration::from_millis(25));
    }
    if !opened {
        return Err(last_win32_error());
    }
    let _clip = ClipboardGuard(true);

    // SAFETY: Clipboard is open and owned by `raw_hwnd`.
    if unsafe { EmptyClipboard() } == 0 {
        return Err(last_win32_error());
    }
    // SAFETY: On success Windows takes ownership of `mem.0`.
    if unsafe { SetClipboardData(CF_UNICODETEXT, mem.0) } == 0 {
        return Err(last_win32_error());
    }
    mem.disarm();
    Ok(())
}

fn create_unique_empty_file(directory: &str) -> Result<String, i32> {
    let dir = PathBuf::from(directory);
    if !dir.is_dir() {
        return Err(3); // ERROR_PATH_NOT_FOUND
    }
    for suffix in 0..10_000u32 {
        let name = if suffix == 0 {
            String::from("New File.txt")
        } else {
            format!("New File ({suffix}).txt")
        };
        let path = dir.join(name);
        match OpenOptions::new().write(true).create_new(true).open(&path) {
            Ok(_) => return Ok(path.to_string_lossy().into_owned()),
            Err(err) if err.kind() == ErrorKind::AlreadyExists => continue,
            Err(err) => return Err(err.raw_os_error().unwrap_or(5)),
        }
    }
    Err(80) // ERROR_FILE_EXISTS
}

/// Copies a UTF-16 string (`units` code units, without NUL) to the Windows clipboard.
/// Returns `1` on success, `0` on Win32 error (writes `*out_error`), `-1` on invalid arguments.
///
/// # Safety
/// When `units > 0`, `text` must point to at least `units` readable `u16` values.
#[no_mangle]
pub unsafe extern "C" fn spanky_clipboard_set_unicode(
    text: *const u16,
    units: u32,
    out_error: *mut i32,
) -> i32 {
    std::panic::catch_unwind(|| {
        if !out_error.is_null() {
            *out_error = 0;
        }
        if units > MAX_CLIPBOARD_UNITS || (units > 0 && text.is_null()) {
            return -1;
        }
        let slice = if units == 0 {
            &[][..]
        } else {
            // SAFETY: Caller guarantees `text` is readable for `units` u16 values.
            std::slice::from_raw_parts(text, units as usize)
        };
        match set_clipboard_unicode_units(slice) {
            Ok(()) => 1,
            Err(code) => {
                if !out_error.is_null() {
                    *out_error = code;
                }
                0
            }
        }
    })
    .unwrap_or(-1)
}

/// Atomically creates a unique empty `New File[ (N)].txt` in `directory` and writes its UTF-8 path.
/// Returns bytes written (>= 0), negative required capacity if buffer is too small, or `-1` on error
/// (with `*out_error` populated when a filesystem error occurred).
///
/// # Safety
/// `directory` must be NUL-terminated UTF-16, `buffer` writable for `capacity` bytes (or null).
#[no_mangle]
pub unsafe extern "C" fn spanky_create_unique_empty_file_utf8(
    directory: *const u16,
    buffer: *mut u8,
    capacity: usize,
    out_error: *mut i32,
) -> isize {
    std::panic::catch_unwind(|| {
        if !out_error.is_null() {
            *out_error = 0;
        }
        let Some(dir) = read_bounded_utf16(directory, MAX_PATH_UNITS) else {
            return -1;
        };
        match create_unique_empty_file(&dir) {
            Ok(created) => write_text(&created, buffer, capacity),
            Err(code) => {
                if !out_error.is_null() {
                    *out_error = code;
                }
                -1
            }
        }
    })
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn creates_unique_empty_files_and_rejects_missing_directory() {
        let temp = std::env::temp_dir().join(format!(
            "spanky_ctx_test_{}_{}",
            std::process::id(),
            std::time::SystemTime::now()
                .duration_since(std::time::UNIX_EPOCH)
                .map_or(0, |d| d.as_nanos())
        ));
        std::fs::create_dir_all(&temp).expect("create temp dir");
        let dir_wide: Vec<u16> = temp
            .to_string_lossy()
            .encode_utf16()
            .chain(std::iter::once(0))
            .collect();

        let mut buf = vec![0u8; 1024];
        let mut err = -1;
        let len1 = unsafe {
            spanky_create_unique_empty_file_utf8(
                dir_wide.as_ptr(),
                buf.as_mut_ptr(),
                buf.len(),
                &mut err,
            )
        };
        assert!(len1 > 0 && err == 0);
        let first = String::from_utf8_lossy(&buf[..len1 as usize]).into_owned();
        assert!(first.ends_with("New File.txt"));

        let len2 = unsafe {
            spanky_create_unique_empty_file_utf8(
                dir_wide.as_ptr(),
                buf.as_mut_ptr(),
                buf.len(),
                &mut err,
            )
        };
        assert!(len2 > 0 && err == 0);
        let second = String::from_utf8_lossy(&buf[..len2 as usize]).into_owned();
        assert!(second.ends_with("New File (1).txt"));
        assert_ne!(first, second);

        let _ = std::fs::remove_dir_all(&temp);

        let missing: Vec<u16> = r"C:\__spanky_missing_dir_42__\0".encode_utf16().collect();
        let rc = unsafe {
            spanky_create_unique_empty_file_utf8(
                missing.as_ptr(),
                buf.as_mut_ptr(),
                buf.len(),
                &mut err,
            )
        };
        assert_eq!(rc, -1);
        assert_eq!(err, 3);
    }

    #[test]
    fn clipboard_rejects_invalid_arguments_without_touching_clipboard() {
        let mut err = 99;
        assert_eq!(
            unsafe { spanky_clipboard_set_unicode(std::ptr::null(), 5, &mut err) },
            -1
        );
        assert_eq!(err, 0);
        assert_eq!(
            unsafe {
                spanky_clipboard_set_unicode(std::ptr::null(), MAX_CLIPBOARD_UNITS + 1, &mut err)
            },
            -1
        );
    }
}
