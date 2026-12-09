use super::*;

pub(crate) fn rgb(red: u8, green: u8, blue: u8) -> u32 {
    u32::from(red) | (u32::from(green) << 8) | (u32::from(blue) << 16)
}

pub(crate) fn hover_status_accent(state: FanTrayState) -> u32 {
    match state {
        FanTrayState::Error => rgb(251, 130, 133),
        FanTrayState::Warning => rgb(248, 192, 96),
        FanTrayState::Ok => rgb(94, 181, 255),
    }
}

pub(crate) fn has_usable_hover_anchor(rect: Rect) -> bool {
    rect.right > rect.left && rect.bottom > rect.top
}

pub(crate) fn hover_anchor_center(rect: Rect) -> (i32, i32) {
    let x = (i64::from(rect.left) + (i64::from(rect.right) - i64::from(rect.left)) / 2)
        .clamp(i64::from(i32::MIN), i64::from(i32::MAX)) as i32;
    let y = (i64::from(rect.top) + (i64::from(rect.bottom) - i64::from(rect.top)) / 2)
        .clamp(i64::from(i32::MIN), i64::from(i32::MAX)) as i32;
    (x, y)
}

pub(crate) fn can_make_hover_cursor_anchor(x: i32, y: i32) -> bool {
    x <= i32::MAX - 16 && y <= i32::MAX - 16
}

pub(crate) fn has_usable_hover_work_area(rect: Rect) -> bool {
    i64::from(rect.right) - i64::from(rect.left) >= 12
        && i64::from(rect.bottom) - i64::from(rect.top) >= 12
}

pub(crate) fn calculate_hover_size(dpi: i32, work_width: i32, work_height: i32) -> (i32, i32) {
    let dpi_scale = f64::from(dpi.clamp(96, 288)) / 96.0;
    let available_width = (f64::from(work_width) - 10.0).max(1.0);
    let available_height = (f64::from(work_height) - 10.0).max(1.0);
    let scale = dpi_scale
        .min(available_width / 480.0)
        .min(available_height / 220.0);
    (
        ((480.0 * scale).floor() as i32).max(1),
        ((220.0 * scale).floor() as i32).max(1),
    )
}

pub(crate) fn calculate_hover_position(
    anchor: Rect,
    work: Rect,
    width: i32,
    height: i32,
) -> (i32, i32) {
    const GAP: i64 = 10;
    const MARGIN: i64 = 5;
    let center = hover_anchor_center(anchor);
    let mut x = i64::from(center.0) - i64::from(width / 2);
    let mut y = i64::from(anchor.top) - i64::from(height) - GAP;
    if i64::from(anchor.right) <= i64::from(work.left) {
        x = i64::from(anchor.right) + GAP;
        y = i64::from(center.1) - i64::from(height / 2);
    } else if i64::from(anchor.left) >= i64::from(work.right) {
        x = i64::from(anchor.left) - i64::from(width) - GAP;
        y = i64::from(center.1) - i64::from(height / 2);
    } else if i64::from(anchor.bottom) <= i64::from(work.top) || y < i64::from(work.top) + MARGIN {
        y = i64::from(anchor.bottom) + GAP;
    }

    let min_x = (i64::from(work.left) + MARGIN).clamp(i64::from(i32::MIN), i64::from(i32::MAX));
    let min_y = (i64::from(work.top) + MARGIN).clamp(i64::from(i32::MIN), i64::from(i32::MAX));
    let max_x = (min_x.max(i64::from(work.right) - i64::from(width) - MARGIN))
        .clamp(i64::from(i32::MIN), i64::from(i32::MAX));
    let max_y = (min_y.max(i64::from(work.bottom) - i64::from(height) - MARGIN))
        .clamp(i64::from(i32::MIN), i64::from(i32::MAX));
    (x.clamp(min_x, max_x) as i32, y.clamp(min_y, max_y) as i32)
}

pub(crate) fn needs_hover_reposition(message: u32) -> bool {
    matches!(message, WM_DISPLAYCHANGE | WM_SETTINGCHANGE | WM_DPICHANGED)
}

pub(crate) fn apply_verified_hover_alpha(hwnd: isize, opacity: u8) -> bool {
    let applied = unsafe {
        // SAFETY: HWND je platné a alpha/flag odpovídají layered window API.
        SetLayeredWindowAttributes(hwnd, 0, opacity, LWA_ALPHA)
    };
    if applied == 0 {
        return false;
    }
    let mut alpha = 0u8;
    let mut flags = 0u32;
    let read = unsafe {
        // SAFETY: Oba výstupy jsou platné po celé GetLayeredWindowAttributes.
        GetLayeredWindowAttributes(hwnd, ptr::null_mut(), &mut alpha, &mut flags)
    };
    read != 0 && alpha == opacity && flags & LWA_ALPHA != 0
}
