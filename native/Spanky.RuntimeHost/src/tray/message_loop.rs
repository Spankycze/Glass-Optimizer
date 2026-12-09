use std::cell::{Cell, RefCell};
use std::io;
use std::panic::{catch_unwind, AssertUnwindSafe};
use std::ptr;

use super::hover_layout::needs_hover_reposition;
use super::win32::*;
use super::window::TrayCore;

pub(super) unsafe fn run_message_loop() -> io::Result<()> {
    // SAFETY: Loop běží na HWND owner vlákně a boxed core zůstává živý.
    unsafe {
        loop {
            let mut message = Msg::default();
            let status = GetMessageW(&mut message, 0, 0, 0);
            if status == 0 {
                return Ok(());
            }
            if status == -1 {
                return Err(io::Error::last_os_error());
            }
            let _ = TranslateMessage(&message);
            DispatchMessageW(&message);
        }
    }
}

pub(super) unsafe fn dispose_tray_core(core: *mut TrayCore) {
    if core.is_null() {
        return;
    }
    let result = catch_unwind(AssertUnwindSafe(|| unsafe {
        // SAFETY: Ukazatel pochází z živého Box<TrayCore> a teardown běží jednou.
        (*core).dispose();
    }));
    if let Err(payload) = result {
        crate::logging::panic_report("lianli", "Fan tray cleanup panicked", &payload);
    }
    // SAFETY: WM_QUIT musí dostat owner vlákno; opakované zaslání je neškodné.
    unsafe {
        PostQuitMessage(0);
    }
}

pub(super) unsafe extern "system" fn window_proc(
    hwnd: isize,
    message: u32,
    w_param: usize,
    l_param: isize,
) -> isize {
    if message == WM_TRAY_SHUTDOWN {
        let cleanup = catch_unwind(AssertUnwindSafe(|| unsafe {
            // SAFETY: userdata je živý core pointer, nebo NULL před/po teardownu.
            let core = GetWindowLongPtrW(hwnd, GWLP_USERDATA) as *mut TrayCore;
            if !core.is_null() {
                (*core).hide_hover_popup();
            }
        }));
        if cleanup.is_err() {
            let _ = catch_unwind(AssertUnwindSafe(|| {
                crate::logging::error("lianli", "Fan tray hover shutdown failed", None);
            }));
        }
        // SAFETY: WM_QUIT se posílá z vlákna vlastnícího message loop.
        unsafe {
            PostQuitMessage(0);
        }
        return 0;
    }

    if WNDPROC_ACTIVE.with(|active| active.replace(true)) {
        defer_nested_tray_message(hwnd, message, w_param, l_param);
        // SAFETY: Nested callback nesmí vytvořit druhou mutable referenci na core.
        return unsafe { DefWindowProcW(hwnd, message, w_param, l_param) };
    }
    let _active_guard = WndProcActiveGuard;
    let result = catch_unwind(AssertUnwindSafe(|| unsafe {
        // SAFETY: userdata je živý core pointer, nebo NULL před/po teardownu.
        let core = GetWindowLongPtrW(hwnd, GWLP_USERDATA) as *mut TrayCore;
        if core.is_null() {
            return DefWindowProcW(hwnd, message, w_param, l_param);
        }
        (*core).handle_window_message(message, w_param, l_param)
    }));

    process_deferred_tray_messages(hwnd);
    match result {
        Ok(result) => result,
        Err(payload) => {
            crate::logging::panic_report(
                "lianli",
                "Fan tray window procedure panicked",
                &payload,
            );
            0
        }
    }
}

pub(super) unsafe extern "system" fn popup_window_proc(
    hwnd: isize,
    message: u32,
    w_param: usize,
    l_param: isize,
) -> isize {
    if WNDPROC_ACTIVE.with(|active| active.replace(true)) {
        // SAFETY: Nested callback nesmí vytvořit druhou mutable referenci na core.
        return unsafe { DefWindowProcW(hwnd, message, w_param, l_param) };
    }
    let _active_guard = WndProcActiveGuard;
    let result = catch_unwind(AssertUnwindSafe(|| unsafe {
        // SAFETY: userdata je živý core pointer, nebo NULL před/po teardownu.
        let core = GetWindowLongPtrW(hwnd, GWLP_USERDATA) as *mut TrayCore;
        if core.is_null() {
            return DefWindowProcW(hwnd, message, w_param, l_param);
        }
        (*core).handle_popup_message(hwnd, message, w_param, l_param)
    }));
    match result {
        Ok(result) => result,
        Err(_) => {
            let recovery = catch_unwind(AssertUnwindSafe(|| unsafe {
                // SAFETY: userdata stále odkazuje na živý core během callbacku.
                let core = GetWindowLongPtrW(hwnd, GWLP_USERDATA) as *mut TrayCore;
                if !core.is_null() {
                    (*core).record_hover_failure("Fan tray hover HWND callback failed", None);
                }
            }));
            if recovery.is_err() {
                let _ = catch_unwind(AssertUnwindSafe(|| {
                    crate::logging::error("lianli", "Fan tray hover recovery failed", None);
                }));
            }
            0
        }
    }
}

#[derive(Clone, Copy)]
struct DeferredTrayMessage {
    message: u32,
    w_param: usize,
    l_param: isize,
}

fn defer_nested_tray_message(hwnd: isize, message: u32, w_param: usize, l_param: isize) {
    let core = unsafe {
        // SAFETY: userdata je čten jen jako ukazatel během platného callbacku.
        GetWindowLongPtrW(hwnd, GWLP_USERDATA) as *const TrayCore
    };
    let taskbar_message = if core.is_null() {
        0
    } else {
        // SAFETY: Pole je Copy a thread je synchronně uvnitř vlastního WndProc.
        unsafe { ptr::addr_of!((*core).taskbar_created_message).read() }
    };
    let shell_close = message == WM_APP_TRAY && (l_param as u32 & 0xFFFF) == NIN_POPUPCLOSE;
    if shell_close
        || message == WM_TRAY_WAKE
        || needs_hover_reposition(message)
        || (taskbar_message != 0 && message == taskbar_message)
    {
        DEFERRED_TRAY_MESSAGES.with(|messages| {
            if let Ok(mut messages) = messages.try_borrow_mut() {
                if messages.len() < 64 {
                    messages.push(DeferredTrayMessage {
                        message,
                        w_param,
                        l_param,
                    });
                }
            }
        });
    }
}

fn process_deferred_tray_messages(hwnd: isize) {
    let messages = DEFERRED_TRAY_MESSAGES.with(|messages| {
        messages
            .try_borrow_mut()
            .map(|mut messages| std::mem::take(&mut *messages))
            .unwrap_or_default()
    });
    let core = unsafe {
        // SAFETY: userdata je čten jen jako ukazatel během platného callbacku.
        GetWindowLongPtrW(hwnd, GWLP_USERDATA) as *mut TrayCore
    };
    if core.is_null() {
        return;
    }
    for message in messages {
        let result = catch_unwind(AssertUnwindSafe(|| unsafe {
            // SAFETY: Core je živý a žádný další WndProc neběží během tohoto zpracování.
            (*core).handle_window_message(message.message, message.w_param, message.l_param)
        }));
        if let Err(payload) = result {
            crate::logging::panic_report(
                "lianli",
                "Deferred fan tray callback panicked",
                &payload,
            );
        }
    }
}

thread_local! {
    static WNDPROC_ACTIVE: Cell<bool> = const { Cell::new(false) };
    static DEFERRED_TRAY_MESSAGES: RefCell<Vec<DeferredTrayMessage>> = const { RefCell::new(Vec::new()) };
}

struct WndProcActiveGuard;

impl Drop for WndProcActiveGuard {
    fn drop(&mut self) {
        let _ = WNDPROC_ACTIVE.try_with(|active| active.set(false));
    }
}
