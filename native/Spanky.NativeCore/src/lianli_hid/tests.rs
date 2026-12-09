use std::ptr::null_mut;

use super::device::pack_write_counts;
use super::exports::{
    spanky_lianli_read_fan_rpms_retry, spanky_lianli_set_all_effect,
    spanky_lianli_set_all_fan_speed, spanky_lianli_set_all_motherboard_pwm,
    spanky_lianli_set_argb_sync, spanky_lianli_set_fan_speed,
};
use super::reports::{
    build_argb_sync_report, build_fan_mode_report, build_fan_speed_report,
    build_global_rgb_commit_report, build_rgb_color_report, build_rgb_commit_report,
    build_rgb_start_report, map_brightness, normalize_effect_speed, parse_rpm_input_report,
};
use super::{HidError, STAGE_INVALID_RPM_VALUE, STAGE_SHORT_RPM_REPORT};

#[test]
fn fan_mode_report_encodes_channel_and_pwm_bits() {
    for ch in 0..4u8 {
        let manual = build_fan_mode_report(ch, false);
        assert_eq!(manual.len(), 65);
        assert_eq!(&manual[..4], &[0xE0, 0x10, 0x62, 0x10 << ch]);
        assert!(manual[4..].iter().all(|&b| b == 0));

        let pwm = build_fan_mode_report(ch, true);
        assert_eq!(&pwm[..4], &[0xE0, 0x10, 0x62, (0x10 << ch) | (0x01 << ch)]);
        assert!(pwm[4..].iter().all(|&b| b == 0));
    }
}

#[test]
fn fan_speed_report_matches_protocol_formula() {
    let zero = build_fan_speed_report(0, 0);
    assert_eq!(&zero[..4], &[0xE0, 0x20, 0x00, 10]);

    let min_safe = build_fan_speed_report(1, 16);
    assert_eq!(&min_safe[..4], &[0xE0, 0x21, 0x00, 26]);

    let half = build_fan_speed_report(2, 50);
    assert_eq!(&half[..4], &[0xE0, 0x22, 0x00, 56]);

    let full = build_fan_speed_report(3, 100);
    assert_eq!(&full[..4], &[0xE0, 0x23, 0x00, 100]);
    assert!(full[4..].iter().all(|&b| b == 0));
}

#[test]
fn argb_sync_and_global_commit_reports_match_bytes() {
    let off = build_argb_sync_report(false);
    assert_eq!(&off[..4], &[0xE0, 0x10, 0x61, 0x00]);
    assert!(off[4..].iter().all(|&b| b == 0));

    let on = build_argb_sync_report(true);
    assert_eq!(&on[..4], &[0xE0, 0x10, 0x61, 0x01]);

    let commit = build_global_rgb_commit_report();
    assert_eq!(&commit[..4], &[0xE0, 0x60, 0x00, 0x01]);
    assert!(commit[4..].iter().all(|&b| b == 0));
}

#[test]
fn rgb_start_color_and_commit_reports_encode_wire_order_and_clamping() {
    let start0 = build_rgb_start_report(0, 0);
    assert_eq!(&start0[..5], &[0xE0, 0x10, 0x60, 1, 1]);
    let start7 = build_rgb_start_report(7, 9);
    assert_eq!(&start7[..5], &[0xE0, 0x10, 0x60, 4, 4]);

    // Even channel: 8 LEDs/fan * 4 fans = 32 LEDs -> bytes 2..98.
    let even = build_rgb_color_report(0, 0xAA, 0xBB, 0xCC, 4);
    assert_eq!(even.len(), 353);
    assert_eq!(&even[..2], &[0xE0, 0x30]);
    assert_eq!(&even[2..5], &[0xAA, 0xCC, 0xBB]); // R, B, G
    assert_eq!(&even[95..98], &[0xAA, 0xCC, 0xBB]);
    assert!(even[98..].iter().all(|&b| b == 0));

    // Odd channel: 12 LEDs/fan * 4 fans = 48 LEDs -> bytes 2..146.
    let odd = build_rgb_color_report(3, 0x11, 0x22, 0x33, 4);
    assert_eq!(&odd[..2], &[0xE0, 0x33]);
    assert_eq!(&odd[2..5], &[0x11, 0x33, 0x22]);
    assert_eq!(&odd[143..146], &[0x11, 0x33, 0x22]);
    assert!(odd[146..].iter().all(|&b| b == 0));

    let commit = build_rgb_commit_report(5, 0x05, 0xFE, 0x01, 0x02);
    assert_eq!(&commit[..6], &[0xE0, 0x15, 0x05, 0xFE, 0x01, 0x02]);
    assert!(commit[6..].iter().all(|&b| b == 0));
}

#[test]
fn speed_and_brightness_mappings_match_managed_table() {
    assert_eq!(normalize_effect_speed(0), 0x02);
    assert_eq!(normalize_effect_speed(1), 0x01);
    assert_eq!(normalize_effect_speed(2), 0x00);
    assert_eq!(normalize_effect_speed(3), 0xFE);
    assert_eq!(normalize_effect_speed(0x42), 0x42);

    assert_eq!(map_brightness(-10), 0x08);
    assert_eq!(map_brightness(0), 0x08);
    assert_eq!(map_brightness(1), 0x03);
    assert_eq!(map_brightness(25), 0x03);
    assert_eq!(map_brightness(26), 0x02);
    assert_eq!(map_brightness(50), 0x02);
    assert_eq!(map_brightness(51), 0x01);
    assert_eq!(map_brightness(75), 0x01);
    assert_eq!(map_brightness(76), 0x00);
    assert_eq!(map_brightness(100), 0x00);
}

#[test]
fn parse_rpm_input_report_handles_valid_short_and_out_of_range() {
    // 9-byte report with leading 0xE0 report ID.
    let with_id = [0xE0, 0x03, 0xE8, 0x04, 0xB0, 0x00, 0x00, 0x17, 0x70];
    assert_eq!(parse_rpm_input_report(&with_id), Ok([1000, 1200, 0, 6000]));

    // 8-byte report without leading report ID.
    let raw = [0x01, 0xF4, 0x02, 0x58, 0x03, 0x20, 0x03, 0x84];
    assert_eq!(parse_rpm_input_report(&raw), Ok([500, 600, 800, 900]));

    // Short report (< 8 bytes).
    let short = [0xE0, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06];
    assert_eq!(
        parse_rpm_input_report(&short),
        Err(HidError::new(STAGE_SHORT_RPM_REPORT, 7, 0))
    );

    // Invalid value (> 6000) on channel 2 (1-based).
    let invalid = [0xE0, 0x03, 0xE8, 0x17, 0x71, 0x00, 0x00, 0x00, 0x00];
    assert_eq!(
        parse_rpm_input_report(&invalid),
        Err(HidError::new(STAGE_INVALID_RPM_VALUE, 6001, 2))
    );
}

#[test]
fn pack_write_counts_and_ffi_argument_guards() {
    let packed = pack_write_counts(128, 353);
    assert_eq!(packed >> 16, 128);
    assert_eq!(packed & 0xFFFF, 353);

    let mut a = 99u32;
    let mut b = 99u32;
    let mut rpms = [0i32; 4];

    // Null pointer guards must return -1 immediately without touching HID hardware.
    unsafe {
        assert_eq!(spanky_lianli_set_all_fan_speed(50, null_mut(), &mut b), -1);
        assert_eq!(spanky_lianli_set_all_fan_speed(50, &mut a, null_mut()), -1);
        assert_eq!(spanky_lianli_set_fan_speed(-1, 50, &mut a, &mut b), -1);
        assert_eq!(spanky_lianli_set_fan_speed(4, 50, &mut a, &mut b), -1);
        assert_eq!(spanky_lianli_set_fan_speed(0, 50, null_mut(), &mut b), -1);
        assert_eq!(
            spanky_lianli_set_all_motherboard_pwm(null_mut(), &mut b),
            -1
        );
        assert_eq!(spanky_lianli_set_argb_sync(1, null_mut(), &mut b), -1);
        assert_eq!(
            spanky_lianli_set_all_effect(1, 2, 0, 255, 0, 0, 100, null_mut(), &mut b),
            -1
        );
        assert_eq!(
            spanky_lianli_read_fan_rpms_retry(null_mut(), &mut a, &mut b),
            -1
        );
        assert_eq!(
            spanky_lianli_read_fan_rpms_retry(rpms.as_mut_ptr(), null_mut(), &mut b),
            -1
        );
    }
}
