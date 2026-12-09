//! Native title bar FFI: DWM frame and caption colors, the rounded window region,
//! resize-edge and caption-pixel probes, and the cached class background brush.
//!
//! Split along its seams: the shared Win32 bindings, ABI structs, guards and
//! validation helpers stay here, the DWM application lives in `apply`, the
//! rounded region in `region`, the probes in `verify` and the brush cache in
//! `class_background`. Every export and its ABI stays unchanged.

mod apply;
mod class_background;
mod region;
mod verify;

#[cfg(test)]
mod tests;

use std::ffi::c_void;

use windows::Win32::Foundation::GetLastError;

const DWMWA_NCRENDERING_POLICY: u32 = 2;
const DWMWA_USE_IMMERSIVE_DARK_MODE: u32 = 20;
const DWMWA_WINDOW_CORNER_PREFERENCE: u32 = 33;
const DWMWA_BORDER_COLOR: u32 = 34;
const DWMWA_CAPTION_COLOR: u32 = 35;
const DWMWA_TEXT_COLOR: u32 = 36;

const DWMNCRP_ENABLED: u32 = 2;
const DWMWCP_ROUND: u32 = 2;
const DWM_COLOR_NONE: u32 = 0xFFFF_FFFE;

const GWL_STYLE: i32 = -16;
const GCLP_HBRBACKGROUND: i32 = -10;
const WS_CAPTION: isize = 0x00C0_0000;
const SWP_FRAMECHANGED_NOACTIVATE: u32 = 0x0037;
const WM_NCHITTEST: u32 = 0x0084;

const MAX_CORNER_RADIUS: f64 = 16_384.0;
const MIN_VERIFY_WIDTH: i32 = 240;

#[repr(C)]
#[derive(Clone, Copy, Default)]
struct Rect {
    left: i32,
    top: i32,
    right: i32,
    bottom: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
struct Point {
    x: i32,
    y: i32,
}

#[repr(C)]
#[derive(Clone, Copy)]
struct Margins {
    cx_left_width: i32,
    cx_right_width: i32,
    cy_top_height: i32,
    cy_bottom_height: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Default, Debug, PartialEq, Eq)]
pub struct RoundedRegionProbe {
    pub kind: i32,
    pub origin_x: i32,
    pub origin_y: i32,
    pub client_width: i32,
    pub client_height: i32,
    pub window_width: i32,
    pub window_height: i32,
    pub corner_in: u8,
    pub center_in: u8,
    pub valid: u8,
    pub _reserved: u8,
}

#[repr(C)]
#[derive(Clone, Copy, Default, Debug, PartialEq, Eq)]
pub struct ResizeEdgeProbe {
    pub status: i32,
    pub failed_x: i32,
    pub failed_y: i32,
    pub actual: i32,
    pub expected: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Default, Debug, PartialEq, Eq)]
pub struct CaptionPixelProbe {
    pub status: i32,
    pub width: i32,
    pub flush_hr: i32,
    pub expected: u32,
    pub p1: u32,
    pub p2: u32,
    pub p3: u32,
}
#[link(name = "kernel32")]
extern "system" {
    fn SetLastError(dw_err_code: u32);
}

#[link(name = "dwmapi")]
extern "system" {
    fn DwmSetWindowAttribute(
        hwnd: isize,
        dw_attribute: u32,
        pv_attribute: *const c_void,
        cb_attribute: u32,
    ) -> i32;
    fn DwmExtendFrameIntoClientArea(hwnd: isize, p_mar_inset: *const Margins) -> i32;
    fn DwmFlush() -> i32;
}

#[link(name = "user32")]
extern "system" {
    fn GetWindowRect(hwnd: isize, lp_rect: *mut Rect) -> i32;
    fn GetClientRect(hwnd: isize, lp_rect: *mut Rect) -> i32;
    fn ClientToScreen(hwnd: isize, lp_point: *mut Point) -> i32;
    fn SetWindowRgn(hwnd: isize, hrgn: isize, redraw: i32) -> i32;
    fn GetWindowRgn(hwnd: isize, hrgn: isize) -> i32;
    fn GetDC(hwnd: isize) -> isize;
    fn ReleaseDC(hwnd: isize, hdc: isize) -> i32;
    fn SendMessageW(hwnd: isize, msg: u32, wparam: usize, lparam: isize) -> isize;
    fn SetWindowPos(
        hwnd: isize,
        insert_after: isize,
        x: i32,
        y: i32,
        cx: i32,
        cy: i32,
        flags: u32,
    ) -> i32;
    #[cfg(target_pointer_width = "64")]
    fn GetWindowLongPtrW(hwnd: isize, index: i32) -> isize;
    #[cfg(target_pointer_width = "64")]
    fn SetWindowLongPtrW(hwnd: isize, index: i32, new_long: isize) -> isize;
    #[cfg(target_pointer_width = "64")]
    fn GetClassLongPtrW(hwnd: isize, index: i32) -> isize;
    #[cfg(target_pointer_width = "64")]
    fn SetClassLongPtrW(hwnd: isize, index: i32, new_long: isize) -> isize;
    #[cfg(target_pointer_width = "32")]
    fn GetWindowLongW(hwnd: isize, index: i32) -> isize;
    #[cfg(target_pointer_width = "32")]
    fn SetWindowLongW(hwnd: isize, index: i32, new_long: isize) -> isize;
    #[cfg(target_pointer_width = "32")]
    fn GetClassLongW(hwnd: isize, index: i32) -> isize;
    #[cfg(target_pointer_width = "32")]
    fn SetClassLongW(hwnd: isize, index: i32, new_long: isize) -> isize;
}

#[link(name = "gdi32")]
extern "system" {
    fn CreateRoundRectRgn(x1: i32, y1: i32, x2: i32, y2: i32, w: i32, h: i32) -> isize;
    fn DeleteObject(ho: isize) -> i32;
    fn PtInRegion(hrgn: isize, x: i32, y: i32) -> i32;
    fn GetPixel(hdc: isize, x: i32, y: i32) -> u32;
    fn CreateSolidBrush(color: u32) -> isize;
}

struct GdiObjectGuard(isize);

impl GdiObjectGuard {
    fn new(handle: isize) -> Self {
        Self(handle)
    }

    fn raw(&self) -> isize {
        self.0
    }

    fn disarm(self) -> isize {
        let handle = self.0;
        std::mem::forget(self);
        handle
    }
}

impl Drop for GdiObjectGuard {
    fn drop(&mut self) {
        if self.0 != 0 {
            // SAFETY: The guard exclusively owns this GDI object and releases it once.
            unsafe {
                let _ = DeleteObject(self.0);
            }
        }
    }
}

struct ScreenDcGuard(isize);

impl ScreenDcGuard {
    fn acquire() -> Option<Self> {
        // SAFETY: Passing 0 acquires the screen device context.
        let hdc = unsafe { GetDC(0) };
        if hdc == 0 {
            None
        } else {
            Some(Self(hdc))
        }
    }

    fn raw(&self) -> isize {
        self.0
    }
}

impl Drop for ScreenDcGuard {
    fn drop(&mut self) {
        if self.0 != 0 {
            // SAFETY: Releases the screen DC acquired via GetDC(0).
            unsafe {
                let _ = ReleaseDC(0, self.0);
            }
        }
    }
}

#[inline]
const fn color_ref(r: u8, g: u8, b: u8) -> u32 {
    (r as u32) | ((g as u32) << 8) | ((b as u32) << 16)
}

#[inline]
const fn caption_color(dark: bool) -> u32 {
    if dark {
        color_ref(12, 16, 53)
    } else {
        color_ref(247, 248, 252)
    }
}

#[inline]
const fn text_color(dark: bool) -> u32 {
    if dark {
        color_ref(238, 240, 246)
    } else {
        color_ref(30, 33, 43)
    }
}

#[inline]
fn is_valid_dwm_u32_attribute(attribute: u32, value: u32) -> bool {
    match attribute {
        DWMWA_NCRENDERING_POLICY => value <= 2,
        DWMWA_USE_IMMERSIVE_DARK_MODE => value <= 1,
        DWMWA_WINDOW_CORNER_PREFERENCE => value <= 3,
        DWMWA_BORDER_COLOR | DWMWA_CAPTION_COLOR | DWMWA_TEXT_COLOR => true,
        _ => false,
    }
}

#[inline]
fn is_valid_radius(radius: f64) -> bool {
    radius.is_finite() && (0.0..=MAX_CORNER_RADIUS).contains(&radius)
}

#[inline]
fn last_win32_error() -> i32 {
    // SAFETY: Reads thread-local Win32 error state.
    unsafe { GetLastError().0 as i32 }
}

#[inline]
fn clear_last_win32_error() {
    // SAFETY: Clears thread-local Win32 error state.
    unsafe {
        SetLastError(0);
    }
}

#[inline]
unsafe fn write_out_i32(out: *mut i32, value: i32) {
    if !out.is_null() {
        *out = value;
    }
}

#[inline]
unsafe fn write_out_u32(out: *mut u32, value: u32) {
    if !out.is_null() {
        *out = value;
    }
}

#[inline]
unsafe fn get_window_long_ptr(hwnd: isize, index: i32) -> isize {
    #[cfg(target_pointer_width = "64")]
    {
        GetWindowLongPtrW(hwnd, index)
    }
    #[cfg(target_pointer_width = "32")]
    {
        GetWindowLongW(hwnd, index)
    }
}

#[inline]
unsafe fn set_window_long_ptr(hwnd: isize, index: i32, value: isize) -> isize {
    #[cfg(target_pointer_width = "64")]
    {
        SetWindowLongPtrW(hwnd, index, value)
    }
    #[cfg(target_pointer_width = "32")]
    {
        SetWindowLongW(hwnd, index, value)
    }
}

#[inline]
unsafe fn get_class_long_ptr(hwnd: isize, index: i32) -> isize {
    #[cfg(target_pointer_width = "64")]
    {
        GetClassLongPtrW(hwnd, index)
    }
    #[cfg(target_pointer_width = "32")]
    {
        GetClassLongW(hwnd, index)
    }
}

#[inline]
unsafe fn set_class_long_ptr(hwnd: isize, index: i32, value: isize) -> isize {
    #[cfg(target_pointer_width = "64")]
    {
        SetClassLongPtrW(hwnd, index, value)
    }
    #[cfg(target_pointer_width = "32")]
    {
        SetClassLongW(hwnd, index, value)
    }
}

#[inline]
fn dwm_set_u32(hwnd: isize, attribute: u32, value: u32) -> i32 {
    // SAFETY: `value` is a valid 4-byte u32 living across the DwmSetWindowAttribute call.
    unsafe {
        DwmSetWindowAttribute(
            hwnd,
            attribute,
            (&value as *const u32).cast::<c_void>(),
            std::mem::size_of::<u32>() as u32,
        )
    }
}

#[inline]
fn pack_screen_point(sx: i32, sy: i32) -> isize {
    let packed = ((sx as u16) as u32) | (((sy as u16) as u32) << 16);
    (packed as i32) as isize
}
