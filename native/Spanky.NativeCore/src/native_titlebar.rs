use std::ffi::c_void;
use std::sync::atomic::{AtomicIsize, Ordering};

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

static DARK_CLASS_BRUSH: AtomicIsize = AtomicIsize::new(0);
static LIGHT_CLASS_BRUSH: AtomicIsize = AtomicIsize::new(0);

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

/// Sets a validated 32-bit DWM window attribute.
/// Returns `1` on `S_OK`, `0` on DWM HRESULT failure (writes `*out_hr`), `-1` on invalid arguments.
///
/// # Safety
/// `out_hr` must be null or a valid writable pointer.
#[no_mangle]
pub unsafe extern "C" fn spanky_titlebar_set_dwm_u32_attribute(
    hwnd: isize,
    attribute: u32,
    value: u32,
    out_hr: *mut i32,
) -> i32 {
    std::panic::catch_unwind(|| {
        write_out_i32(out_hr, 0);
        if hwnd == 0 || !is_valid_dwm_u32_attribute(attribute, value) {
            write_out_i32(out_hr, -1);
            return -1;
        }
        let hr = dwm_set_u32(hwnd, attribute, value);
        write_out_i32(out_hr, hr);
        i32::from(hr == 0)
    })
    .unwrap_or(-1)
}

/// Requests Windows 11 rounded corners (`DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND`).
/// Returns `1` on success, `0` on DWM error (writes `*out_error`), `-1` on null HWND.
///
/// # Safety
/// `out_error` must be null or a valid writable pointer.
#[no_mangle]
pub unsafe extern "C" fn spanky_titlebar_round_corners(hwnd: isize, out_error: *mut i32) -> i32 {
    std::panic::catch_unwind(|| {
        write_out_i32(out_error, 0);
        if hwnd == 0 {
            write_out_i32(out_error, -1);
            return -1;
        }
        let hr = dwm_set_u32(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_ROUND);
        write_out_i32(out_error, hr);
        i32::from(hr == 0)
    })
    .unwrap_or(-1)
}

/// Enables native DWM NC rendering, extends a 1 px frame for shadow depth, and suppresses the colored border.
/// Returns `1` on success, `0` on DWM error (writes `*out_error`), `-1` on invalid arguments.
///
/// # Safety
/// `out_error` must be null or a valid writable pointer.
#[no_mangle]
pub unsafe extern "C" fn spanky_titlebar_apply_glass_border(
    hwnd: isize,
    dark: u8,
    out_error: *mut i32,
) -> i32 {
    std::panic::catch_unwind(|| {
        write_out_i32(out_error, 0);
        if hwnd == 0 || dark > 1 {
            write_out_i32(out_error, -1);
            return -1;
        }
        let policy_hr = dwm_set_u32(hwnd, DWMWA_NCRENDERING_POLICY, DWMNCRP_ENABLED);
        let margins = Margins {
            cx_left_width: 1,
            cx_right_width: 1,
            cy_top_height: 1,
            cy_bottom_height: 1,
        };
        // SAFETY: `margins` is a valid initialized MARGINS struct for the call duration.
        let frame_hr = DwmExtendFrameIntoClientArea(hwnd, &margins);
        let border_hr = dwm_set_u32(hwnd, DWMWA_BORDER_COLOR, DWM_COLOR_NONE);
        let err = if border_hr != 0 {
            border_hr
        } else if policy_hr != 0 {
            policy_hr
        } else {
            frame_hr
        };
        write_out_i32(out_error, err);
        i32::from(err == 0)
    })
    .unwrap_or(-1)
}

/// Applies Dark/Light DWM caption, text, and border colors.
/// Returns `1` on success, `0` on DWM error (writes `*out_error`), `-1` on invalid arguments.
///
/// # Safety
/// `out_error` must be null or a valid writable pointer.
#[no_mangle]
pub unsafe extern "C" fn spanky_titlebar_apply_colors(
    hwnd: isize,
    dark: u8,
    out_error: *mut i32,
) -> i32 {
    std::panic::catch_unwind(|| {
        write_out_i32(out_error, 0);
        if hwnd == 0 || dark > 1 {
            write_out_i32(out_error, -1);
            return -1;
        }
        let is_dark = dark != 0;
        let caption = caption_color(is_dark);
        let text = text_color(is_dark);
        let border = caption;

        let caption_hr = dwm_set_u32(hwnd, DWMWA_CAPTION_COLOR, caption);
        let text_hr = dwm_set_u32(hwnd, DWMWA_TEXT_COLOR, text);
        let border_hr = dwm_set_u32(hwnd, DWMWA_BORDER_COLOR, border);
        let err = if caption_hr != 0 {
            caption_hr
        } else if text_hr != 0 {
            text_hr
        } else {
            border_hr
        };
        write_out_i32(out_error, err);
        i32::from(err == 0)
    })
    .unwrap_or(-1)
}

/// Removes `WS_CAPTION` (caption + border) from a popup window and triggers frame recalculation,
/// restoring the previous style if frame recalculation fails.
/// Returns `1` on success, `0` on Win32 failure (writes `*out_error`), `-1` on null HWND.
///
/// # Safety
/// `out_error` must be null or a valid writable pointer.
#[no_mangle]
pub unsafe extern "C" fn spanky_titlebar_remove_popup_frame(
    hwnd: isize,
    out_error: *mut i32,
) -> i32 {
    std::panic::catch_unwind(|| {
        write_out_i32(out_error, 0);
        if hwnd == 0 {
            write_out_i32(out_error, -1);
            return -1;
        }

        clear_last_win32_error();
        let before = get_window_long_ptr(hwnd, GWL_STYLE);
        if before == 0 {
            write_out_i32(out_error, last_win32_error());
            return 0;
        }

        let after = before & !WS_CAPTION;
        if after == before {
            return 1;
        }

        clear_last_win32_error();
        if set_window_long_ptr(hwnd, GWL_STYLE, after) == 0 {
            write_out_i32(out_error, last_win32_error());
            return 0;
        }

        let pos_ok = SetWindowPos(hwnd, 0, 0, 0, 0, 0, SWP_FRAMECHANGED_NOACTIVATE) != 0;
        if pos_ok && (get_window_long_ptr(hwnd, GWL_STYLE) & WS_CAPTION) == 0 {
            return 1;
        }

        let mut err = last_win32_error();
        if err == 0 {
            err = -2;
        }
        write_out_i32(out_error, err);

        // Restore the previous style if frame recalculation fails.
        let _ = set_window_long_ptr(hwnd, GWL_STYLE, before);
        let _ = SetWindowPos(hwnd, 0, 0, 0, 0, 0, SWP_FRAMECHANGED_NOACTIVATE);
        0
    })
    .unwrap_or(-1)
}

/// Applies or clears a rounded `HRGN` matching the client area of `hwnd`.
/// Subclassing for resize edges remains in C# (`GlassResizeWindowProc`).
/// Returns `1` on success, `0` on Win32 failure (writes `*out_error`), `-1` on invalid arguments.
///
/// # Safety
/// `out_error` must be null or a valid writable pointer.
#[no_mangle]
pub unsafe extern "C" fn spanky_titlebar_set_rounded_region(
    hwnd: isize,
    rounded: u8,
    radius: f64,
    out_error: *mut i32,
) -> i32 {
    std::panic::catch_unwind(|| {
        write_out_i32(out_error, 0);
        if hwnd == 0 || rounded > 1 || (rounded == 1 && !is_valid_radius(radius)) {
            write_out_i32(out_error, -1);
            return -1;
        }

        if rounded == 0 {
            clear_last_win32_error();
            if SetWindowRgn(hwnd, 0, 1) != 0 {
                return 1;
            }
            write_out_i32(out_error, last_win32_error());
            return 0;
        }

        let mut window = Rect::default();
        let mut client = Rect::default();
        clear_last_win32_error();
        if GetWindowRect(hwnd, &mut window) == 0 || GetClientRect(hwnd, &mut client) == 0 {
            write_out_i32(out_error, last_win32_error());
            return 0;
        }

        let mut origin = Point::default();
        clear_last_win32_error();
        if ClientToScreen(hwnd, &mut origin) == 0 {
            write_out_i32(out_error, last_win32_error());
            return 0;
        }

        let left = origin.x.wrapping_sub(window.left);
        let top = origin.y.wrapping_sub(window.top);
        let diameter = ((radius * 2.0).round_ties_even() as i32).max(2);
        let raw_region = CreateRoundRectRgn(
            left,
            top,
            left.wrapping_add(client.right).wrapping_add(1),
            top.wrapping_add(client.bottom).wrapping_add(1),
            diameter,
            diameter,
        );
        if raw_region == 0 {
            write_out_i32(out_error, -2);
            return 0;
        }

        let region = GdiObjectGuard::new(raw_region);
        clear_last_win32_error();
        if SetWindowRgn(hwnd, region.raw(), 1) != 0 {
            // Windows owns the HRGN after SetWindowRgn succeeds.
            let _ = region.disarm();
            return 1;
        }

        write_out_i32(out_error, last_win32_error());
        0
    })
    .unwrap_or(-1)
}

/// Probes the active window region and geometry to verify rounded glass clipping.
/// Returns `1` on probe completion, `0` on Win32 geometry/region failure, `-1` on invalid arguments.
///
/// # Safety
/// `out_probe` must be a valid writable pointer.
#[no_mangle]
pub unsafe extern "C" fn spanky_titlebar_probe_rounded_region(
    hwnd: isize,
    out_probe: *mut RoundedRegionProbe,
) -> i32 {
    std::panic::catch_unwind(|| {
        if hwnd == 0 || out_probe.is_null() {
            return -1;
        }
        *out_probe = RoundedRegionProbe::default();

        let mut window = Rect::default();
        let mut client = Rect::default();
        if GetWindowRect(hwnd, &mut window) == 0 || GetClientRect(hwnd, &mut client) == 0 {
            return 0;
        }

        let mut origin = Point::default();
        if ClientToScreen(hwnd, &mut origin) == 0 {
            return 0;
        }

        let raw_region = CreateRoundRectRgn(0, 0, 1, 1, 1, 1);
        if raw_region == 0 {
            return 0;
        }
        let region = GdiObjectGuard::new(raw_region);

        let left = origin.x.wrapping_sub(window.left);
        let top = origin.y.wrapping_sub(window.top);
        let kind = GetWindowRgn(hwnd, region.raw());
        let corner = PtInRegion(region.raw(), left, top) != 0;
        let center = PtInRegion(
            region.raw(),
            left.wrapping_add(client.right / 2),
            top.wrapping_add(client.bottom / 2),
        ) != 0;

        *out_probe = RoundedRegionProbe {
            kind,
            origin_x: left,
            origin_y: top,
            client_width: client.right,
            client_height: client.bottom,
            window_width: window.right.wrapping_sub(window.left),
            window_height: window.bottom.wrapping_sub(window.top),
            corner_in: u8::from(corner),
            center_in: u8::from(center),
            valid: u8::from(kind > 0 && !corner && center),
            _reserved: 0,
        };
        1
    })
    .unwrap_or(-1)
}

/// Checks whether `hwnd` currently has a custom `HRGN` attached.
/// Returns `1` if custom region is present, `0` if not, `-2` on GDI allocation failure, `-1` on null HWND.
#[no_mangle]
pub extern "C" fn spanky_titlebar_has_custom_region(hwnd: isize) -> i32 {
    std::panic::catch_unwind(|| {
        if hwnd == 0 {
            return -1;
        }
        // SAFETY: Allocates a temporary 1x1 HRGN owned by GdiObjectGuard.
        let raw_region = unsafe { CreateRoundRectRgn(0, 0, 1, 1, 1, 1) };
        if raw_region == 0 {
            return -2;
        }
        let region = GdiObjectGuard::new(raw_region);
        // SAFETY: `region.raw()` is a valid HRGN owned for this call.
        let kind = unsafe { GetWindowRgn(hwnd, region.raw()) };
        i32::from(kind > 0)
    })
    .unwrap_or(-1)
}

/// Queries `WM_NCHITTEST` on the four client edges to verify resize hit-testing.
/// Returns `1` on probe completion (inspect `out_probe.status`), `-1` on invalid arguments.
///
/// # Safety
/// `out_probe` must be a valid writable pointer.
#[no_mangle]
pub unsafe extern "C" fn spanky_titlebar_verify_resize_edges(
    hwnd: isize,
    out_probe: *mut ResizeEdgeProbe,
) -> i32 {
    std::panic::catch_unwind(|| {
        if hwnd == 0 || out_probe.is_null() {
            return -1;
        }
        *out_probe = ResizeEdgeProbe::default();

        let mut client = Rect::default();
        if GetClientRect(hwnd, &mut client) == 0 {
            (*out_probe).status = 1;
            return 1;
        }

        let mut origin = Point::default();
        if ClientToScreen(hwnd, &mut origin) == 0 {
            (*out_probe).status = 2;
            return 1;
        }

        let probes = [
            (3, client.bottom / 2, 10),
            (client.right - 3, client.bottom / 2, 11),
            (client.right / 2, 3, 12),
            (client.right / 2, client.bottom - 3, 15),
        ];

        for (x, y, expected) in probes {
            let sx = origin.x.wrapping_add(x);
            let sy = origin.y.wrapping_add(y);
            let packed = pack_screen_point(sx, sy);
            // WM_NCHITTEST: query only, no input injection.
            let actual = SendMessageW(hwnd, WM_NCHITTEST, 0, packed) as i32;
            if actual != expected {
                *out_probe = ResizeEdgeProbe {
                    status: 3,
                    failed_x: x,
                    failed_y: y,
                    actual,
                    expected,
                };
                return 1;
            }
        }

        (*out_probe).status = 0;
        1
    })
    .unwrap_or(-1)
}

/// Flushes DWM and samples three caption-bar screen pixels to verify title bar color.
/// Returns `1` on probe completion (inspect `out_probe.status`), `-1` on invalid arguments.
///
/// # Safety
/// `out_probe` must be a valid writable pointer.
#[no_mangle]
pub unsafe extern "C" fn spanky_titlebar_verify_caption_pixels(
    hwnd: isize,
    dark: u8,
    out_probe: *mut CaptionPixelProbe,
) -> i32 {
    std::panic::catch_unwind(|| {
        if hwnd == 0 || dark > 1 || out_probe.is_null() {
            return -1;
        }

        let expected = caption_color(dark != 0);
        *out_probe = CaptionPixelProbe {
            status: 1,
            expected,
            ..CaptionPixelProbe::default()
        };

        let mut rect = Rect::default();
        if GetWindowRect(hwnd, &mut rect) == 0 {
            (*out_probe).status = 1;
            return 1;
        }

        let width = rect.right.wrapping_sub(rect.left);
        (*out_probe).width = width;
        if width < MIN_VERIFY_WIDTH {
            (*out_probe).status = 2;
            return 1;
        }

        let flush_hr = DwmFlush();
        (*out_probe).flush_hr = flush_hr;
        if flush_hr != 0 {
            (*out_probe).status = 3;
            return 1;
        }

        let Some(dc) = ScreenDcGuard::acquire() else {
            (*out_probe).status = 4;
            return 1;
        };

        let p1 = GetPixel(dc.raw(), rect.left + width / 3, rect.top + 10) & 0x00FF_FFFF;
        let p2 = GetPixel(dc.raw(), rect.left + width / 2, rect.top + 10) & 0x00FF_FFFF;
        let p3 = GetPixel(dc.raw(), rect.right - 200, rect.top + 10) & 0x00FF_FFFF;
        (*out_probe).status = 0;
        (*out_probe).p1 = p1;
        (*out_probe).p2 = p2;
        (*out_probe).p3 = p3;
        1
    })
    .unwrap_or(-1)
}

/// Applies the cached dark/light `HBRUSH` to the window class background (`GCLP_HBRBACKGROUND`).
/// Returns `2` if already applied, `1` if newly applied, `0` if rejected by the class (brush freed),
/// `-2` if `CreateSolidBrush` failed, `-1` on invalid arguments.
///
/// # Safety
/// `out_color` must be null or a valid writable pointer.
#[no_mangle]
pub unsafe extern "C" fn spanky_titlebar_apply_class_background(
    hwnd: isize,
    dark: u8,
    out_color: *mut u32,
) -> i32 {
    std::panic::catch_unwind(|| {
        write_out_u32(out_color, 0);
        if hwnd == 0 || dark > 1 {
            return -1;
        }

        let is_dark = dark != 0;
        let color = caption_color(is_dark);
        write_out_u32(out_color, color);

        let slot = if is_dark {
            &DARK_CLASS_BRUSH
        } else {
            &LIGHT_CLASS_BRUSH
        };

        let mut brush = slot.load(Ordering::Acquire);
        let current = get_class_long_ptr(hwnd, GCLP_HBRBACKGROUND);
        if brush != 0 && current == brush {
            return 2;
        }

        if brush == 0 {
            let created = CreateSolidBrush(color);
            if created == 0 {
                return -2;
            }
            match slot.compare_exchange(0, created, Ordering::AcqRel, Ordering::Acquire) {
                Ok(_) => brush = created,
                Err(existing) => {
                    // Another thread populated the cache first; free our duplicate brush.
                    let _ = DeleteObject(created);
                    brush = existing;
                    if brush != 0 && current == brush {
                        return 2;
                    }
                }
            }
        }

        let _ = set_class_long_ptr(hwnd, GCLP_HBRBACKGROUND, brush);
        if get_class_long_ptr(hwnd, GCLP_HBRBACKGROUND) != brush {
            if slot
                .compare_exchange(brush, 0, Ordering::AcqRel, Ordering::Acquire)
                .is_ok()
            {
                let _ = DeleteObject(brush);
            }
            return 0;
        }

        1
    })
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn color_ref_and_palette_values_match_win32_bgr_layout() {
        assert_eq!(color_ref(12, 16, 53), 0x0035_100C);
        assert_eq!(color_ref(247, 248, 252), 0x00FC_F8F7);
        assert_eq!(color_ref(238, 240, 246), 0x00F6_F0EE);
        assert_eq!(color_ref(30, 33, 43), 0x002B_211E);
        assert_eq!(caption_color(true), 0x0035_100C);
        assert_eq!(caption_color(false), 0x00FC_F8F7);
        assert_eq!(text_color(true), 0x00F6_F0EE);
        assert_eq!(text_color(false), 0x002B_211E);
    }

    #[test]
    fn dwm_attribute_validation_enforces_allowlist_and_value_bounds() {
        assert!(is_valid_dwm_u32_attribute(DWMWA_NCRENDERING_POLICY, 0));
        assert!(is_valid_dwm_u32_attribute(DWMWA_NCRENDERING_POLICY, 2));
        assert!(!is_valid_dwm_u32_attribute(DWMWA_NCRENDERING_POLICY, 3));

        assert!(is_valid_dwm_u32_attribute(DWMWA_USE_IMMERSIVE_DARK_MODE, 0));
        assert!(is_valid_dwm_u32_attribute(DWMWA_USE_IMMERSIVE_DARK_MODE, 1));
        assert!(!is_valid_dwm_u32_attribute(
            DWMWA_USE_IMMERSIVE_DARK_MODE,
            2
        ));

        assert!(is_valid_dwm_u32_attribute(
            DWMWA_WINDOW_CORNER_PREFERENCE,
            0
        ));
        assert!(is_valid_dwm_u32_attribute(
            DWMWA_WINDOW_CORNER_PREFERENCE,
            3
        ));
        assert!(!is_valid_dwm_u32_attribute(
            DWMWA_WINDOW_CORNER_PREFERENCE,
            4
        ));

        assert!(is_valid_dwm_u32_attribute(
            DWMWA_BORDER_COLOR,
            DWM_COLOR_NONE
        ));
        assert!(is_valid_dwm_u32_attribute(DWMWA_CAPTION_COLOR, 0x0035_100C));
        assert!(is_valid_dwm_u32_attribute(DWMWA_TEXT_COLOR, 0x00F6_F0EE));

        // Unknown / unsupported attribute IDs must be rejected before calling Win32.
        assert!(!is_valid_dwm_u32_attribute(0, 0));
        assert!(!is_valid_dwm_u32_attribute(1, 0));
        assert!(!is_valid_dwm_u32_attribute(99, 0));
        assert!(!is_valid_dwm_u32_attribute(u32::MAX, 0));
    }

    #[test]
    fn null_hwnd_and_invalid_arguments_are_rejected_without_calling_win32() {
        let mut err = 0;
        assert_eq!(
            unsafe {
                spanky_titlebar_set_dwm_u32_attribute(
                    0,
                    DWMWA_WINDOW_CORNER_PREFERENCE,
                    DWMWCP_ROUND,
                    &mut err,
                )
            },
            -1
        );
        assert_eq!(err, -1);

        // Out-of-bounds attribute ID with non-zero dummy HWND is rejected before Win32 call.
        err = 0;
        assert_eq!(
            unsafe { spanky_titlebar_set_dwm_u32_attribute(0x1234, 999, 0, &mut err) },
            -1
        );
        assert_eq!(err, -1);

        // Out-of-bounds value for DWMWA_WINDOW_CORNER_PREFERENCE is rejected before Win32 call.
        err = 0;
        assert_eq!(
            unsafe {
                spanky_titlebar_set_dwm_u32_attribute(
                    0x1234,
                    DWMWA_WINDOW_CORNER_PREFERENCE,
                    9,
                    &mut err,
                )
            },
            -1
        );
        assert_eq!(err, -1);

        err = 0;
        assert_eq!(unsafe { spanky_titlebar_round_corners(0, &mut err) }, -1);
        assert_eq!(err, -1);

        err = 0;
        assert_eq!(
            unsafe { spanky_titlebar_apply_glass_border(0, 1, &mut err) },
            -1
        );
        assert_eq!(err, -1);
        assert_eq!(
            unsafe { spanky_titlebar_apply_glass_border(0x1234, 2, &mut err) },
            -1
        );

        err = 0;
        assert_eq!(unsafe { spanky_titlebar_apply_colors(0, 1, &mut err) }, -1);
        assert_eq!(err, -1);
        assert_eq!(
            unsafe { spanky_titlebar_apply_colors(0x1234, 2, &mut err) },
            -1
        );

        err = 0;
        assert_eq!(
            unsafe { spanky_titlebar_remove_popup_frame(0, &mut err) },
            -1
        );
        assert_eq!(err, -1);
    }

    #[test]
    fn region_and_probe_exports_reject_null_and_invalid_bounds() {
        let mut err = 0;
        assert_eq!(
            unsafe { spanky_titlebar_set_rounded_region(0, 1, 25.0, &mut err) },
            -1
        );
        assert_eq!(err, -1);
        assert_eq!(
            unsafe { spanky_titlebar_set_rounded_region(0x1234, 2, 25.0, &mut err) },
            -1
        );
        assert_eq!(
            unsafe { spanky_titlebar_set_rounded_region(0x1234, 1, f64::NAN, &mut err) },
            -1
        );
        assert_eq!(
            unsafe { spanky_titlebar_set_rounded_region(0x1234, 1, -1.0, &mut err) },
            -1
        );
        assert_eq!(
            unsafe { spanky_titlebar_set_rounded_region(0x1234, 1, 100_000.0, &mut err) },
            -1
        );

        assert_eq!(spanky_titlebar_has_custom_region(0), -1);

        let mut region_probe = RoundedRegionProbe::default();
        assert_eq!(
            unsafe { spanky_titlebar_probe_rounded_region(0, &mut region_probe) },
            -1
        );
        assert_eq!(
            unsafe { spanky_titlebar_probe_rounded_region(0x1234, std::ptr::null_mut()) },
            -1
        );

        let mut resize_probe = ResizeEdgeProbe::default();
        assert_eq!(
            unsafe { spanky_titlebar_verify_resize_edges(0, &mut resize_probe) },
            -1
        );
        assert_eq!(
            unsafe { spanky_titlebar_verify_resize_edges(0x1234, std::ptr::null_mut()) },
            -1
        );

        let mut pixel_probe = CaptionPixelProbe::default();
        assert_eq!(
            unsafe { spanky_titlebar_verify_caption_pixels(0, 1, &mut pixel_probe) },
            -1
        );
        assert_eq!(
            unsafe { spanky_titlebar_verify_caption_pixels(0x1234, 2, &mut pixel_probe) },
            -1
        );
        assert_eq!(
            unsafe { spanky_titlebar_verify_caption_pixels(0x1234, 1, std::ptr::null_mut()) },
            -1
        );

        let mut color = 123;
        assert_eq!(
            unsafe { spanky_titlebar_apply_class_background(0, 1, &mut color) },
            -1
        );
        assert_eq!(color, 0);
        assert_eq!(
            unsafe { spanky_titlebar_apply_class_background(0x1234, 2, &mut color) },
            -1
        );
    }

    #[test]
    fn ffi_struct_sizes_and_point_packing_are_stable() {
        assert_eq!(std::mem::size_of::<RoundedRegionProbe>(), 32);
        assert_eq!(std::mem::size_of::<ResizeEdgeProbe>(), 20);
        assert_eq!(std::mem::size_of::<CaptionPixelProbe>(), 28);
        assert_eq!(pack_screen_point(100, 200), ((200 << 16) | 100) as isize);
        assert_eq!(
            pack_screen_point(-10, -20),
            (((((-20i16) as u16) as u32) << 16) | (((-10i16) as u16) as u32)) as i32 as isize
        );
    }
}
