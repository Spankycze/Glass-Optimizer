use super::core::*;
use super::visuals::*;
use super::*;

#[derive(Clone, Copy)]
pub(super) struct DeferredTrayMessage {
    pub(super) message: u32,
    pub(super) w_param: usize,
    pub(super) l_param: isize,
}

pub(super) fn defer_nested_tray_message(hwnd: isize, message: u32, w_param: usize, l_param: isize) {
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

pub(super) fn process_deferred_tray_messages(hwnd: isize) {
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
            crate::logging::panic_report("lianli", "Deferred fan tray callback panicked", &payload);
        }
    }
}

thread_local! {
    pub(super) static WNDPROC_ACTIVE: Cell<bool> = const { Cell::new(false) };
    pub(super) static DEFERRED_TRAY_MESSAGES: RefCell<Vec<DeferredTrayMessage>> = const { RefCell::new(Vec::new()) };
}

pub(super) struct WndProcActiveGuard;

impl Drop for WndProcActiveGuard {
    fn drop(&mut self) {
        let _ = WNDPROC_ACTIVE.try_with(|active| active.set(false));
    }
}

pub(super) type WindowProc =
    unsafe extern "system" fn(hwnd: isize, message: u32, w_param: usize, l_param: isize) -> isize;

#[repr(C)]
pub(super) struct NotifyIconDataW {
    pub(super) cb_size: u32,
    pub(super) h_wnd: isize,
    pub(super) u_id: u32,
    pub(super) u_flags: u32,
    pub(super) u_callback_message: u32,
    pub(super) h_icon: isize,
    pub(super) sz_tip: [u16; 128],
    pub(super) dw_state: u32,
    pub(super) dw_state_mask: u32,
    pub(super) sz_info: [u16; 256],
    pub(super) u_timeout_or_version: u32,
    pub(super) sz_info_title: [u16; 64],
    pub(super) dw_info_flags: u32,
    pub(super) guid_item: GUID,
    pub(super) h_balloon_icon: isize,
}

impl Default for NotifyIconDataW {
    fn default() -> Self {
        Self {
            cb_size: 0,
            h_wnd: 0,
            u_id: 0,
            u_flags: 0,
            u_callback_message: 0,
            h_icon: 0,
            sz_tip: [0; 128],
            dw_state: 0,
            dw_state_mask: 0,
            sz_info: [0; 256],
            u_timeout_or_version: 0,
            sz_info_title: [0; 64],
            dw_info_flags: 0,
            guid_item: GUID::default(),
            h_balloon_icon: 0,
        }
    }
}

#[repr(C)]
#[derive(Default)]
pub(super) struct NotifyIconIdentifier {
    pub(super) cb_size: u32,
    pub(super) h_wnd: isize,
    pub(super) u_id: u32,
    pub(super) guid_item: GUID,
}

#[repr(C)]
#[derive(Default)]
pub(super) struct Msg {
    pub(super) hwnd: isize,
    pub(super) message: u32,
    pub(super) w_param: usize,
    pub(super) l_param: isize,
    pub(super) time: u32,
    pub(super) point: Point,
    pub(super) l_private: u32,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub(super) struct Point {
    pub(super) x: i32,
    pub(super) y: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub(super) struct Rect {
    pub(super) left: i32,
    pub(super) top: i32,
    pub(super) right: i32,
    pub(super) bottom: i32,
}

#[repr(C)]
#[derive(Default)]
pub(super) struct MonitorInfo {
    pub(super) cb_size: u32,
    pub(super) rc_monitor: Rect,
    pub(super) rc_work: Rect,
    pub(super) flags: u32,
}

#[repr(C)]
#[derive(Default)]
pub(super) struct PaintStruct {
    pub(super) hdc: isize,
    pub(super) f_erase: i32,
    pub(super) rc_paint: Rect,
    pub(super) f_restore: i32,
    pub(super) f_inc_update: i32,
    pub(super) rgb_reserved: [u8; 32],
}

#[link(name = "user32")]
extern "system" {
    pub(super) fn CreateWindowExW(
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
        parameter: *mut c_void,
    ) -> isize;
    pub(super) fn DestroyWindow(hwnd: isize) -> i32;
    pub(super) fn DefWindowProcW(
        hwnd: isize,
        message: u32,
        w_param: usize,
        l_param: isize,
    ) -> isize;
    pub(super) fn CallWindowProcW(
        procedure: Option<WindowProc>,
        hwnd: isize,
        message: u32,
        w_param: usize,
        l_param: isize,
    ) -> isize;
    pub(super) fn SetWindowLongPtrW(hwnd: isize, index: i32, value: isize) -> isize;
    pub(super) fn GetWindowLongPtrW(hwnd: isize, index: i32) -> isize;
    pub(super) fn GetMessageW(message: *mut Msg, hwnd: isize, min: u32, max: u32) -> i32;
    pub(super) fn TranslateMessage(message: *const Msg) -> i32;
    pub(super) fn DispatchMessageW(message: *const Msg) -> isize;
    pub(super) fn PostMessageW(hwnd: isize, message: u32, w_param: usize, l_param: isize) -> i32;
    pub(super) fn PostQuitMessage(exit_code: i32);
    pub(super) fn CreatePopupMenu() -> isize;
    pub(super) fn AppendMenuW(menu: isize, flags: u32, command: usize, text: *const u16) -> i32;
    pub(super) fn DestroyMenu(menu: isize) -> i32;
    pub(super) fn TrackPopupMenuEx(
        menu: isize,
        flags: u32,
        x: i32,
        y: i32,
        reserved: isize,
        parameters: *const c_void,
    ) -> u32;
    pub(super) fn SetForegroundWindow(hwnd: isize) -> i32;
    pub(super) fn GetCursorPos(point: *mut Point) -> i32;
    pub(super) fn GetDoubleClickTime() -> u32;
    pub(super) fn RegisterWindowMessageW(message: *const u16) -> u32;
    pub(super) fn LoadIconW(instance: isize, name: *const u16) -> isize;
    pub(super) fn LoadImageW(
        instance: isize,
        name: *const u16,
        image_type: u32,
        width: i32,
        height: i32,
        flags: u32,
    ) -> isize;
    pub(super) fn DestroyIcon(icon: isize) -> i32;
    pub(super) fn GetDpiForSystem() -> u32;
    pub(super) fn GetDpiForWindow(hwnd: isize) -> u32;
    pub(super) fn MonitorFromPoint(point: Point, flags: u32) -> isize;
    pub(super) fn GetMonitorInfoW(monitor: isize, info: *mut MonitorInfo) -> i32;
    pub(super) fn SetWindowPos(
        hwnd: isize,
        insert_after: isize,
        x: i32,
        y: i32,
        width: i32,
        height: i32,
        flags: u32,
    ) -> i32;
    pub(super) fn SetLayeredWindowAttributes(
        hwnd: isize,
        color_key: u32,
        alpha: u8,
        flags: u32,
    ) -> i32;
    pub(super) fn GetLayeredWindowAttributes(
        hwnd: isize,
        color_key: *mut u32,
        alpha: *mut u8,
        flags: *mut u32,
    ) -> i32;
    pub(super) fn ShowWindow(hwnd: isize, command: i32) -> i32;
    pub(super) fn InvalidateRect(hwnd: isize, rect: *const Rect, erase: i32) -> i32;
    pub(super) fn CreateRoundRectRgn(
        left: i32,
        top: i32,
        right: i32,
        bottom: i32,
        ellipse_width: i32,
        ellipse_height: i32,
    ) -> isize;
    pub(super) fn SetWindowRgn(hwnd: isize, region: isize, redraw: i32) -> i32;
    pub(super) fn BeginPaint(hwnd: isize, paint: *mut PaintStruct) -> isize;
    pub(super) fn EndPaint(hwnd: isize, paint: *const PaintStruct) -> i32;
    pub(super) fn GetClientRect(hwnd: isize, rect: *mut Rect) -> i32;
    pub(super) fn DrawTextW(
        dc: isize,
        text: *const u16,
        characters: i32,
        rect: *mut Rect,
        format: u32,
    ) -> i32;
    pub(super) fn FillRect(dc: isize, rect: *const Rect, brush: isize) -> i32;
}

#[link(name = "shell32")]
extern "system" {
    pub(super) fn Shell_NotifyIconW(message: u32, data: *mut NotifyIconDataW) -> i32;
    pub(super) fn Shell_NotifyIconGetRect(
        identifier: *const NotifyIconIdentifier,
        rect: *mut Rect,
    ) -> i32;
}

#[link(name = "shcore")]
extern "system" {
    pub(super) fn GetDpiForMonitor(
        monitor: isize,
        dpi_type: i32,
        dpi_x: *mut u32,
        dpi_y: *mut u32,
    ) -> i32;
}

#[link(name = "gdi32")]
extern "system" {
    pub(super) fn CreateSolidBrush(color: u32) -> isize;
    pub(super) fn DeleteObject(object: isize) -> i32;
    pub(super) fn FillRgn(dc: isize, region: isize, brush: isize) -> i32;
    pub(super) fn CreateCompatibleDC(dc: isize) -> isize;
    pub(super) fn CreateCompatibleBitmap(dc: isize, width: i32, height: i32) -> isize;
    pub(super) fn DeleteDC(dc: isize) -> i32;
    pub(super) fn BitBlt(
        destination: isize,
        x: i32,
        y: i32,
        width: i32,
        height: i32,
        source: isize,
        source_x: i32,
        source_y: i32,
        raster_operation: u32,
    ) -> i32;
    pub(super) fn SelectObject(dc: isize, object: isize) -> isize;
    pub(super) fn SetBkMode(dc: isize, mode: i32) -> i32;
    pub(super) fn SetTextColor(dc: isize, color: u32) -> u32;
    pub(super) fn CreateFontW(
        height: i32,
        width: i32,
        escapement: i32,
        orientation: i32,
        weight: i32,
        italic: u32,
        underline: u32,
        strike_out: u32,
        character_set: u32,
        output_precision: u32,
        clip_precision: u32,
        quality: u32,
        pitch_and_family: u32,
        face_name: *const u16,
    ) -> isize;
}

#[link(name = "kernel32")]
extern "system" {
    pub(super) fn SetLastError(error: u32);
    pub(super) fn GetTickCount64() -> u64;
}

pub(super) const GWLP_WNDPROC: i32 = -4;
pub(super) const GWLP_USERDATA: i32 = -21;
pub(super) const IDI_APPLICATION: isize = 32512;
pub(super) const IDI_WARNING: isize = 32515;
pub(super) const IDI_ERROR: isize = 32513;
pub(super) const TRAY_ICON_ID: u32 = 1;

pub(super) const NIM_ADD: u32 = 0x00000000;
pub(super) const NIM_MODIFY: u32 = 0x00000001;
pub(super) const NIM_DELETE: u32 = 0x00000002;
pub(super) const NIM_SETVERSION: u32 = 0x00000004;
pub(super) const NIF_MESSAGE: u32 = 0x00000001;
pub(super) const NIF_ICON: u32 = 0x00000002;
pub(super) const NIF_TIP: u32 = 0x00000004;
pub(super) const NOTIFY_ICON_VERSION_4: u32 = 4;

pub(super) const WM_NULL: u32 = 0x0000;
pub(super) const WM_PAINT: u32 = 0x000F;
pub(super) const WM_ERASEBKGND: u32 = 0x0014;
pub(super) const WM_SETTINGCHANGE: u32 = 0x001A;
pub(super) const WM_MOUSEMOVE: u32 = 0x0200;
pub(super) const WM_LBUTTONUP: u32 = 0x0202;
pub(super) const WM_LBUTTONDBLCLK: u32 = 0x0203;
pub(super) const WM_RBUTTONUP: u32 = 0x0205;
pub(super) const WM_CONTEXTMENU: u32 = 0x007B;
pub(super) const WM_DISPLAYCHANGE: u32 = 0x007E;
pub(super) const WM_NCHITTEST: u32 = 0x0084;
pub(super) const WM_DPICHANGED: u32 = 0x02E0;
pub(super) const WM_APP_TRAY: u32 = 0x8000 + 77;
pub(super) const WM_TRAY_WAKE: u32 = 0x8000 + 78;
pub(super) const WM_TRAY_SHUTDOWN: u32 = 0x8000 + 79;
pub(super) const WM_POPUP_REFRESH: u32 = 0x8000 + 80;
// shellapi.h: NIN_POPUPOPEN = WM_USER + 6, NIN_POPUPCLOSE = WM_USER + 7.
// Hodnoty 0x0404/0x0405 od shellu nikdy nedorazily, takže hover popup se po
// odjetí myši nezavíral (hlášení 28. 11.).
pub(super) const NIN_POPUPOPEN: u32 = 0x0400 + 6;
pub(super) const NIN_POPUPCLOSE: u32 = 0x0400 + 7;

pub(super) const MF_STRING: u32 = 0x00000000;
pub(super) const MF_DISABLED: u32 = 0x00000002;
pub(super) const MF_CHECKED: u32 = 0x00000008;
pub(super) const MF_SEPARATOR: u32 = 0x0800;
pub(super) const TPM_RIGHTBUTTON: u32 = 0x0002;
pub(super) const TPM_RETURNCMD: u32 = 0x0100;

pub(super) const WS_POPUP: u32 = 0x80000000;
pub(super) const WS_EX_TOPMOST: u32 = 0x00000008;
pub(super) const WS_EX_TOOLWINDOW: u32 = 0x00000080;
pub(super) const WS_EX_NOACTIVATE: u32 = 0x08000000;
pub(super) const WS_EX_LAYERED: u32 = 0x00080000;
pub(super) const LWA_ALPHA: u32 = 0x00000002;
pub(super) const SWP_NOACTIVATE: u32 = 0x0010;
pub(super) const SWP_SHOWWINDOW: u32 = 0x0040;
pub(super) const SW_HIDE: i32 = 0;
pub(super) const DT_SINGLELINE: u32 = 0x0020;
pub(super) const DT_VCENTER: u32 = 0x0004;
pub(super) const DT_END_ELLIPSIS: u32 = 0x8000;
pub(super) const DT_NOPREFIX: u32 = 0x0800;
pub(super) const HTTRANSPARENT: i32 = -1;
pub(super) const MONITOR_DEFAULT_NEAREST: u32 = 2;
pub(super) const SRCCOPY: u32 = 0x00CC0020;
pub(super) const IMAGE_ICON: u32 = 1;
pub(super) const LR_LOADFROMFILE: u32 = 0x00000010;
pub(super) const TRAY_GLASS_OPACITY: u8 = 255;

pub(super) const CMD_AUTO65: u32 = 1001;
pub(super) const CMD_700: u32 = 1002;
pub(super) const CMD_1100: u32 = 1003;
pub(super) const CMD_1620: u32 = 1004;
pub(super) const CMD_2100: u32 = 1005;
pub(super) const CMD_OPEN_FANS: u32 = 1006;
pub(super) const CMD_RESTART: u32 = 1007;
