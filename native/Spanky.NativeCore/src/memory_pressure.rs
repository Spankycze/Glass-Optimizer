//! Nativní detekce pozadí okna a soft working-set trim pro `MemoryPressureService`.

use std::ffi::c_void;
use std::panic::catch_unwind;

use windows::Win32::Foundation::{GetLastError, HWND};
use windows::Win32::System::ProcessStatus::K32EmptyWorkingSet;
use windows::Win32::System::Threading::GetCurrentProcess;
use windows::Win32::UI::WindowsAndMessaging::{GetForegroundWindow, IsIconic};

fn is_window_background_impl(hwnd: isize) -> i32 {
    if hwnd == 0 {
        return 0;
    }
    let handle = HWND(hwnd as *mut c_void);
    // SAFETY: `IsIconic` a `GetForegroundWindow` jsou čistě čtecí dotazy Win32;
    // neplatný HWND způsobí false / rozdílný handle bez dereference paměti.
    let iconic = unsafe { IsIconic(handle).as_bool() };
    if iconic {
        return 1;
    }
    let foreground = unsafe { GetForegroundWindow() };
    i32::from(foreground != handle)
}

fn trim_current_working_set_impl(out_win32_error: *mut u32) -> i32 {
    if !out_win32_error.is_null() {
        // SAFETY: Volající předal platný ukazatel na u32 (C# `out uint`).
        unsafe {
            *out_win32_error = 0;
        }
    }
    // SAFETY: `GetCurrentProcess` vrací pseudo-handle aktuálního procesu a `K32EmptyWorkingSet`
    // uvolní pouze rezidentní stránky bez změny commitnuté paměti či nastavení Windows.
    let ok = unsafe { K32EmptyWorkingSet(GetCurrentProcess()).as_bool() };
    if ok {
        return 1;
    }
    let err = unsafe { GetLastError().0 };
    if !out_win32_error.is_null() {
        // SAFETY: Volající předal platný ukazatel na u32 (C# `out uint`).
        unsafe {
            *out_win32_error = err;
        }
    }
    0
}

#[no_mangle]
pub extern "C" fn spanky_is_window_background(hwnd: isize) -> i32 {
    catch_unwind(|| is_window_background_impl(hwnd)).unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_trim_current_working_set(out_win32_error: *mut u32) -> i32 {
    catch_unwind(|| trim_current_working_set_impl(out_win32_error)).unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn null_hwnd_is_never_background() {
        assert_eq!(spanky_is_window_background(0), 0);
    }
}
