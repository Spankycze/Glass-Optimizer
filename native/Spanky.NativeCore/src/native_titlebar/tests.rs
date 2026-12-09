use super::apply::{
    spanky_titlebar_apply_colors, spanky_titlebar_apply_glass_border,
    spanky_titlebar_remove_popup_frame, spanky_titlebar_round_corners,
    spanky_titlebar_set_dwm_u32_attribute,
};
use super::class_background::spanky_titlebar_apply_class_background;
use super::region::{
    spanky_titlebar_has_custom_region, spanky_titlebar_probe_rounded_region,
    spanky_titlebar_set_rounded_region,
};
use super::verify::{spanky_titlebar_verify_caption_pixels, spanky_titlebar_verify_resize_edges};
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
