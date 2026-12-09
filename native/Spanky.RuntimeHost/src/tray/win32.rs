use std::ffi::c_void;
use std::io;
use std::os::windows::ffi::OsStrExt;
use std::path::Path;

use windows::core::GUID;

#[repr(C)]
pub(crate) struct NotifyIconDataW {
    pub(crate) cb_size: u32,
    pub(crate) h_wnd: isize,
    pub(crate) u_id: u32,
    pub(crate) u_flags: u32,
    pub(crate) u_callback_message: u32,
    pub(crate) h_icon: isize,
    pub(crate) sz_tip: [u16; 128],
    pub(crate) dw_state: u32,
    pub(crate) dw_state_mask: u32,
    pub(crate) sz_info: [u16; 256],
    pub(crate) u_timeout_or_version: u32,
    pub(crate) sz_info_title: [u16; 64],
    pub(crate) dw_info_flags: u32,
    pub(crate) guid_item: GUID,
    pub(crate) h_balloon_icon: isize,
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
pub(crate) struct NotifyIconIdentifier {
    pub(crate) cb_size: u32,
    pub(crate) h_wnd: isize,
    pub(crate) u_id: u32,
    pub(crate) guid_item: GUID,
}

#[repr(C)]
#[derive(Default)]
pub(crate) struct Msg {
    pub(crate) hwnd: isize,
    pub(crate) message: u32,
    pub(crate) w_param: usize,
    pub(crate) l_param: isize,
    pub(crate) time: u32,
    pub(crate) point: Point,
    pub(crate) l_private: u32,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub(crate) struct Point {
    pub(crate) x: i32,
    pub(crate) y: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub(crate) struct Rect {
    pub(crate) left: i32,
    pub(crate) top: i32,
    pub(crate) right: i32,
    pub(crate) bottom: i32,
}

#[repr(C)]
#[derive(Default)]
pub(crate) struct MonitorInfo {
    pub(crate) cb_size: u32,
    pub(crate) rc_monitor: Rect,
    pub(crate) rc_work: Rect,
    pub(crate) flags: u32,
}

#[repr(C)]
#[derive(Default)]
pub(crate) struct PaintStruct {
    pub(crate) hdc: isize,
    pub(crate) f_erase: i32,
    pub(crate) rc_paint: Rect,
    pub(crate) f_restore: i32,
    pub(crate) f_inc_update: i32,
    pub(crate) rgb_reserved: [u8; 32],
}

#[cfg(target_arch = "x86_64")]
const _: () = {
    assert!(std::mem::size_of::<NotifyIconDataW>() == 976);
    assert!(std::mem::size_of::<NotifyIconIdentifier>() == 40);
    assert!(std::mem::size_of::<Msg>() == 48);
    assert!(std::mem::size_of::<MonitorInfo>() == 40);
    assert!(std::mem::size_of::<PaintStruct>() == 72);
};

#[link(name = "user32")]
extern "system" {
    pub(crate) fn CreateWindowExW(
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
    pub(crate) fn DestroyWindow(hwnd: isize) -> i32;
    pub(crate) fn DefWindowProcW(hwnd: isize, message: u32, w_param: usize, l_param: isize) -> isize;
    pub(crate) fn CallWindowProcW(
        procedure: Option<WindowProc>,
        hwnd: isize,
        message: u32,
        w_param: usize,
        l_param: isize,
    ) -> isize;
    pub(crate) fn SetWindowLongPtrW(hwnd: isize, index: i32, value: isize) -> isize;
    pub(crate) fn GetWindowLongPtrW(hwnd: isize, index: i32) -> isize;
    pub(crate) fn GetMessageW(message: *mut Msg, hwnd: isize, min: u32, max: u32) -> i32;
    pub(crate) fn TranslateMessage(message: *const Msg) -> i32;
    pub(crate) fn DispatchMessageW(message: *const Msg) -> isize;
    pub(crate) fn PostMessageW(hwnd: isize, message: u32, w_param: usize, l_param: isize) -> i32;
    pub(crate) fn PostQuitMessage(exit_code: i32);
    pub(crate) fn CreatePopupMenu() -> isize;
    pub(crate) fn AppendMenuW(menu: isize, flags: u32, command: usize, text: *const u16) -> i32;
    pub(crate) fn DestroyMenu(menu: isize) -> i32;
    pub(crate) fn TrackPopupMenuEx(
        menu: isize,
        flags: u32,
        x: i32,
        y: i32,
        reserved: isize,
        parameters: *const c_void,
    ) -> u32;
    pub(crate) fn SetForegroundWindow(hwnd: isize) -> i32;
    pub(crate) fn GetCursorPos(point: *mut Point) -> i32;
    pub(crate) fn GetDoubleClickTime() -> u32;
    pub(crate) fn RegisterWindowMessageW(message: *const u16) -> u32;
    pub(crate) fn LoadIconW(instance: isize, name: *const u16) -> isize;
    pub(crate) fn LoadImageW(
        instance: isize,
        name: *const u16,
        image_type: u32,
        width: i32,
        height: i32,
        flags: u32,
    ) -> isize;
    pub(crate) fn DestroyIcon(icon: isize) -> i32;
    pub(crate) fn GetDpiForSystem() -> u32;
    pub(crate) fn GetDpiForWindow(hwnd: isize) -> u32;
    pub(crate) fn MonitorFromPoint(point: Point, flags: u32) -> isize;
    pub(crate) fn GetMonitorInfoW(monitor: isize, info: *mut MonitorInfo) -> i32;
    pub(crate) fn SetWindowPos(
        hwnd: isize,
        insert_after: isize,
        x: i32,
        y: i32,
        width: i32,
        height: i32,
        flags: u32,
    ) -> i32;
    pub(crate) fn SetLayeredWindowAttributes(hwnd: isize, color_key: u32, alpha: u8, flags: u32) -> i32;
    pub(crate) fn GetLayeredWindowAttributes(
        hwnd: isize,
        color_key: *mut u32,
        alpha: *mut u8,
        flags: *mut u32,
    ) -> i32;
    pub(crate) fn ShowWindow(hwnd: isize, command: i32) -> i32;
    pub(crate) fn InvalidateRect(hwnd: isize, rect: *const Rect, erase: i32) -> i32;
    pub(crate) fn CreateRoundRectRgn(
        left: i32,
        top: i32,
        right: i32,
        bottom: i32,
        ellipse_width: i32,
        ellipse_height: i32,
    ) -> isize;
    pub(crate) fn SetWindowRgn(hwnd: isize, region: isize, redraw: i32) -> i32;
    pub(crate) fn BeginPaint(hwnd: isize, paint: *mut PaintStruct) -> isize;
    pub(crate) fn EndPaint(hwnd: isize, paint: *const PaintStruct) -> i32;
    pub(crate) fn GetClientRect(hwnd: isize, rect: *mut Rect) -> i32;
    pub(crate) fn DrawTextW(dc: isize, text: *const u16, characters: i32, rect: *mut Rect, format: u32)
        -> i32;
    pub(crate) fn FillRect(dc: isize, rect: *const Rect, brush: isize) -> i32;
}

#[link(name = "shell32")]
extern "system" {
    pub(crate) fn Shell_NotifyIconW(message: u32, data: *mut NotifyIconDataW) -> i32;
    pub(crate) fn Shell_NotifyIconGetRect(identifier: *const NotifyIconIdentifier, rect: *mut Rect) -> i32;
}

#[link(name = "shcore")]
extern "system" {
    pub(crate) fn GetDpiForMonitor(monitor: isize, dpi_type: i32, dpi_x: *mut u32, dpi_y: *mut u32) -> i32;
}

#[link(name = "gdi32")]
extern "system" {
    pub(crate) fn CreateSolidBrush(color: u32) -> isize;
    pub(crate) fn DeleteObject(object: isize) -> i32;
    pub(crate) fn FillRgn(dc: isize, region: isize, brush: isize) -> i32;
    pub(crate) fn CreateCompatibleDC(dc: isize) -> isize;
    pub(crate) fn CreateCompatibleBitmap(dc: isize, width: i32, height: i32) -> isize;
    pub(crate) fn DeleteDC(dc: isize) -> i32;
    pub(crate) fn BitBlt(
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
    pub(crate) fn SelectObject(dc: isize, object: isize) -> isize;
    pub(crate) fn SetBkMode(dc: isize, mode: i32) -> i32;
    pub(crate) fn SetTextColor(dc: isize, color: u32) -> u32;
    pub(crate) fn CreateFontW(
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
    pub(crate) fn SetLastError(error: u32);
    pub(crate) fn GetTickCount64() -> u64;
}

pub(crate) const GWLP_WNDPROC: i32 = -4;
pub(crate) const GWLP_USERDATA: i32 = -21;
pub(crate) const IDI_APPLICATION: isize = 32512;
pub(crate) const IDI_WARNING: isize = 32515;
pub(crate) const IDI_ERROR: isize = 32513;
pub(crate) const TRAY_ICON_ID: u32 = 1;

pub(crate) const NIM_ADD: u32 = 0x00000000;
pub(crate) const NIM_MODIFY: u32 = 0x00000001;
pub(crate) const NIM_DELETE: u32 = 0x00000002;
pub(crate) const NIM_SETVERSION: u32 = 0x00000004;
pub(crate) const NIF_MESSAGE: u32 = 0x00000001;
pub(crate) const NIF_ICON: u32 = 0x00000002;
pub(crate) const NIF_TIP: u32 = 0x00000004;
pub(crate) const NOTIFY_ICON_VERSION_4: u32 = 4;

pub(crate) const WM_NULL: u32 = 0x0000;
pub(crate) const WM_PAINT: u32 = 0x000F;
pub(crate) const WM_ERASEBKGND: u32 = 0x0014;
pub(crate) const WM_SETTINGCHANGE: u32 = 0x001A;
pub(crate) const WM_MOUSEMOVE: u32 = 0x0200;
pub(crate) const WM_LBUTTONUP: u32 = 0x0202;
pub(crate) const WM_LBUTTONDBLCLK: u32 = 0x0203;
pub(crate) const WM_RBUTTONUP: u32 = 0x0205;
pub(crate) const WM_CONTEXTMENU: u32 = 0x007B;
pub(crate) const WM_DISPLAYCHANGE: u32 = 0x007E;
pub(crate) const WM_NCHITTEST: u32 = 0x0084;
pub(crate) const WM_DPICHANGED: u32 = 0x02E0;
pub(crate) const WM_APP_TRAY: u32 = 0x8000 + 77;
pub(crate) const WM_TRAY_WAKE: u32 = 0x8000 + 78;
pub(crate) const WM_TRAY_SHUTDOWN: u32 = 0x8000 + 79;
pub(crate) const WM_POPUP_REFRESH: u32 = 0x8000 + 80;
// shellapi.h: NIN_POPUPOPEN = WM_USER + 6, NIN_POPUPCLOSE = WM_USER + 7.
// Hodnoty 0x0404/0x0405 od shellu nikdy nedorazily, takže hover popup se po
// odjetí myši nezavíral (hlášení 28. 11.).
pub(crate) const NIN_POPUPOPEN: u32 = 0x0400 + 6;
pub(crate) const NIN_POPUPCLOSE: u32 = 0x0400 + 7;

pub(crate) const WS_POPUP: u32 = 0x80000000;
pub(crate) const WS_EX_TOPMOST: u32 = 0x00000008;
pub(crate) const WS_EX_TOOLWINDOW: u32 = 0x00000080;
pub(crate) const WS_EX_NOACTIVATE: u32 = 0x08000000;
pub(crate) const WS_EX_LAYERED: u32 = 0x00080000;
pub(crate) const LWA_ALPHA: u32 = 0x00000002;
pub(crate) const SWP_NOACTIVATE: u32 = 0x0010;
pub(crate) const SWP_SHOWWINDOW: u32 = 0x0040;
pub(crate) const SW_HIDE: i32 = 0;
pub(crate) const DT_SINGLELINE: u32 = 0x0020;
pub(crate) const DT_VCENTER: u32 = 0x0004;
pub(crate) const DT_END_ELLIPSIS: u32 = 0x8000;
pub(crate) const DT_NOPREFIX: u32 = 0x0800;
pub(crate) const HTTRANSPARENT: i32 = -1;
pub(crate) const MONITOR_DEFAULT_NEAREST: u32 = 2;
pub(crate) const SRCCOPY: u32 = 0x00CC0020;
pub(crate) const IMAGE_ICON: u32 = 1;
pub(crate) const LR_LOADFROMFILE: u32 = 0x00000010;
pub(crate) const TRAY_GLASS_OPACITY: u8 = 255;

/// Přenos C# `TryPromoteSelfIcon`. Výhradně volat po explicitním bezpečnostním rozhodnutí.
pub(crate) fn wide(value: &str) -> Vec<u16> {
    value.encode_utf16().chain(std::iter::once(0)).collect()
}

pub(crate) fn wide_path(path: &Path) -> Vec<u16> {
    path.as_os_str()
        .encode_wide()
        .chain(std::iter::once(0))
        .collect()
}

pub(crate) fn log_last_os_error(message: &str) {
    let error = io::Error::last_os_error();
    log_error(message, &error);
}

pub(crate) fn log_error(message: &str, error: &dyn std::error::Error) {
    crate::logging::error("lianli", message, Some(error));
}

pub(crate) type WindowProc =
    unsafe extern "system" fn(hwnd: isize, message: u32, w_param: usize, l_param: isize) -> isize;
