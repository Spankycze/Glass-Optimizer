//! Rounded-region creation, probing and the custom-region answer.

use super::clear_last_win32_error;
use super::is_valid_radius;
use super::last_win32_error;
use super::write_out_i32;
use super::ClientToScreen;
use super::CreateRoundRectRgn;
use super::GdiObjectGuard;
use super::GetClientRect;
use super::GetWindowRect;
use super::GetWindowRgn;
use super::Point;
use super::PtInRegion;
use super::Rect;
use super::RoundedRegionProbe;
use super::SetWindowRgn;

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
