//! The class background brush the acrylic window paints with.

use super::caption_color;
use super::get_class_long_ptr;
use super::set_class_long_ptr;
use super::write_out_u32;
use super::CreateSolidBrush;
use super::DeleteObject;
use super::DARK_CLASS_BRUSH;
use super::GCLP_HBRBACKGROUND;
use super::LIGHT_CLASS_BRUSH;
use std::sync::atomic::Ordering;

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
