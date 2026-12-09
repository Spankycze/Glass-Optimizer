//! DWM attribute, dark-mode, glass border, colour and popup-frame application.

use super::caption_color;
use super::clear_last_win32_error;
use super::dwm_set_u32;
use super::get_window_long_ptr;
use super::is_valid_dwm_u32_attribute;
use super::last_win32_error;
use super::set_window_long_ptr;
use super::text_color;
use super::write_out_i32;
use super::DwmExtendFrameIntoClientArea;
use super::Margins;
use super::SetWindowPos;
use super::DWMNCRP_ENABLED;
use super::DWMWA_BORDER_COLOR;
use super::DWMWA_CAPTION_COLOR;
use super::DWMWA_NCRENDERING_POLICY;
use super::DWMWA_TEXT_COLOR;
use super::DWMWA_WINDOW_CORNER_PREFERENCE;
use super::DWMWCP_ROUND;
use super::DWM_COLOR_NONE;
use super::GWL_STYLE;
use super::SWP_FRAMECHANGED_NOACTIVATE;
use super::WS_CAPTION;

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
