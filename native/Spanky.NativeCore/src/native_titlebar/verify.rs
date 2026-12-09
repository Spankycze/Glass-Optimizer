//! Pixel and edge verification of the applied chrome.

use super::caption_color;
use super::pack_screen_point;
use super::CaptionPixelProbe;
use super::ClientToScreen;
use super::DwmFlush;
use super::GetClientRect;
use super::GetPixel;
use super::GetWindowRect;
use super::Point;
use super::Rect;
use super::ResizeEdgeProbe;
use super::ScreenDcGuard;
use super::SendMessageW;
use super::MIN_VERIFY_WIDTH;
use super::WM_NCHITTEST;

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
