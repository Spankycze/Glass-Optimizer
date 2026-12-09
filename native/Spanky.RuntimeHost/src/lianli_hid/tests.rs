//! Wire-level coverage for the SL-Infinity report builders, effect mappings and
//! RPM conversion the recent `lianli_hid` split moved into `reports`/`api`.

use super::api::rpm_to_percent;
use super::reports::{
    build_argb_sync_report, build_fan_mode_report, build_fan_speed_report,
    build_global_rgb_commit_report, build_rgb_color_report, build_rgb_commit_report,
    build_rgb_start_report, build_rpm_query_report, map_brightness, normalize_effect_speed,
    normalize_fan_count,
};
use super::{MAXIMUM_RPM, MINIMUM_RPM, PHYSICAL_FAN_CHANNELS};

#[test]
fn fan_mode_report_encodes_channel_and_pwm_bits() {
    for channel in 0..PHYSICAL_FAN_CHANNELS {
        let manual = build_fan_mode_report(channel, false);
        assert_eq!(manual.len(), 65);
        assert_eq!(&manual[..4], &[0xE0, 0x10, 0x62, 0x10 << channel]);
        assert!(manual[4..].iter().all(|&byte| byte == 0));

        let motherboard = build_fan_mode_report(channel, true);
        assert_eq!(
            &motherboard[..4],
            &[0xE0, 0x10, 0x62, (0x10 << channel) | (0x01 << channel)]
        );
        assert!(motherboard[4..].iter().all(|&byte| byte == 0));
    }
}

#[test]
fn fan_speed_report_matches_protocol_formula() {
    let stopped = build_fan_speed_report(0, 0);
    assert_eq!(&stopped[..4], &[0xE0, 0x20, 0x00, 10]);

    let min_safe = build_fan_speed_report(1, 16);
    assert_eq!(&min_safe[..4], &[0xE0, 0x21, 0x00, 26]);

    let half = build_fan_speed_report(2, 50);
    assert_eq!(&half[..4], &[0xE0, 0x22, 0x00, 56]);

    let full = build_fan_speed_report(3, 100);
    assert_eq!(&full[..4], &[0xE0, 0x23, 0x00, 100]);
    assert!(full[4..].iter().all(|&byte| byte == 0));
}

#[test]
fn rgb_start_report_splits_channels_into_pairs_and_defaults_the_fan_count() {
    // Nesmyslný počet ventilátorů se bere jako plná čtyřka, ne jako nula LED.
    let first = build_rgb_start_report(0, 0);
    assert_eq!(&first[..5], &[0xE0, 0x10, 0x60, 1, 4]);

    let last = build_rgb_start_report(7, 9);
    assert_eq!(&last[..5], &[0xE0, 0x10, 0x60, 4, 4]);
    assert!(last[5..].iter().all(|&byte| byte == 0));
}

#[test]
fn rgb_color_report_writes_red_blue_green_per_led_of_each_fan() {
    // Sudý kanál: 8 LED na ventilátor, 4 ventilátory -> bajty 2..98.
    let even = build_rgb_color_report(0, 0xAA, 0xBB, 0xCC, 4);
    assert_eq!(even.len(), 353);
    assert_eq!(&even[..2], &[0xE0, 0x30]);
    assert_eq!(&even[2..5], &[0xAA, 0xCC, 0xBB]);
    assert_eq!(&even[95..98], &[0xAA, 0xCC, 0xBB]);
    assert!(even[98..].iter().all(|&byte| byte == 0));

    // Lichý kanál: 12 LED na ventilátor -> bajty 2..146.
    let odd = build_rgb_color_report(3, 0x11, 0x22, 0x33, 4);
    assert_eq!(&odd[..2], &[0xE0, 0x33]);
    assert_eq!(&odd[2..5], &[0x11, 0x33, 0x22]);
    assert_eq!(&odd[143..146], &[0x11, 0x33, 0x22]);
    assert!(odd[146..].iter().all(|&byte| byte == 0));

    // Jeden ventilátor na sudém kanálu obsadí jen prvních osm LED.
    let single = build_rgb_color_report(2, 0x01, 0x02, 0x03, 1);
    assert_eq!(&single[..2], &[0xE0, 0x32]);
    assert_eq!(&single[23..26], &[0x01, 0x03, 0x02]);
    assert!(single[26..].iter().all(|&byte| byte == 0));
}

#[test]
fn commit_sync_and_rpm_query_reports_match_bytes() {
    let commit = build_rgb_commit_report(5, 0x05, 0xFE, 0x01, 0x02);
    assert_eq!(&commit[..6], &[0xE0, 0x15, 0x05, 0xFE, 0x01, 0x02]);
    assert!(commit[6..].iter().all(|&byte| byte == 0));

    let global = build_global_rgb_commit_report();
    assert_eq!(&global[..4], &[0xE0, 0x60, 0x00, 0x01]);
    assert!(global[4..].iter().all(|&byte| byte == 0));

    let off = build_argb_sync_report(false);
    assert_eq!(&off[..4], &[0xE0, 0x10, 0x61, 0x00]);
    let on = build_argb_sync_report(true);
    assert_eq!(&on[..4], &[0xE0, 0x10, 0x61, 0x01]);

    let query = build_rpm_query_report();
    assert_eq!(&query[..3], &[0xE0, 0x50, 0x00]);
    assert!(query[3..].iter().all(|&byte| byte == 0));
}

#[test]
fn effect_speed_and_brightness_mappings_follow_the_managed_table() {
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
fn fan_count_normalization_keeps_one_to_four_fans() {
    assert_eq!(normalize_fan_count(-3), 4);
    assert_eq!(normalize_fan_count(0), 4);
    assert_eq!(normalize_fan_count(1), 1);
    assert_eq!(normalize_fan_count(4), 4);
    assert_eq!(normalize_fan_count(9), 4);
}

#[test]
fn rpm_to_percent_spans_the_module_range_and_clamps() {
    assert_eq!(rpm_to_percent(MINIMUM_RPM), 0);
    assert_eq!(rpm_to_percent(MAXIMUM_RPM), 100);
    // Mimo rozsah se hodnota přichytí na krajní body rozsahu.
    assert_eq!(rpm_to_percent(MINIMUM_RPM - 400), 0);
    assert_eq!(rpm_to_percent(0), 0);
    assert_eq!(rpm_to_percent(MAXIMUM_RPM + 900), 100);
    assert_eq!(rpm_to_percent(1150), 50);
    assert_eq!(rpm_to_percent(390), 10);
    assert_eq!(rpm_to_percent(1250), 55);
    assert_eq!(rpm_to_percent(210), 1);
}
