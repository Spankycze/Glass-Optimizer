//! SL-Infinity HID report builders and effect mappings.

pub(super) fn build_fan_mode_report(channel: usize, motherboard_pwm: bool) -> [u8; 65] {
    let mut report = [0u8; 65];
    report[0] = 0xE0;
    report[1] = 0x10;
    report[2] = 0x62;
    report[3] = (0x10u8 << channel)
        | if motherboard_pwm {
            0x01u8 << channel
        } else {
            0
        };
    report
}

pub(super) fn build_fan_speed_report(channel: usize, percent: i32) -> [u8; 65] {
    let mut report = [0u8; 65];
    report[0] = 0xE0;
    report[1] = 0x20 + channel as u8;
    report[2] = 0x00;
    report[3] = if percent == 0 {
        10
    } else {
        (((250.0 + 17.5 * f64::from(percent)) / 20.0) as i32).clamp(0, 255) as u8
    };
    report
}

pub(super) fn build_rgb_start_report(channel: usize, fan_count: i32) -> [u8; 65] {
    let mut report = [0u8; 65];
    report[0] = 0xE0;
    report[1] = 0x10;
    report[2] = 0x60;
    report[3] = (1 + channel / 2) as u8;
    report[4] = normalize_fan_count(fan_count) as u8;
    report
}

pub(super) fn build_rgb_color_report(
    channel: usize,
    red: u8,
    green: u8,
    blue: u8,
    fan_count: i32,
) -> [u8; 353] {
    let mut report = [0u8; 353];
    report[0] = 0xE0;
    report[1] = 0x30 + channel as u8;
    let fan_count = normalize_fan_count(fan_count) as usize;
    let leds_per_fan = if channel.is_multiple_of(2) { 8 } else { 12 };
    let total_leds = fan_count * leds_per_fan;
    for led in 0..total_leds {
        let offset = 2 + led * 3;
        report[offset] = red;
        report[offset + 1] = blue;
        report[offset + 2] = green;
    }
    report
}

pub(super) fn build_rgb_commit_report(
    channel: usize,
    mode: u8,
    speed: u8,
    direction: u8,
    brightness: u8,
) -> [u8; 65] {
    let mut report = [0u8; 65];
    report[0] = 0xE0;
    report[1] = 0x10 + channel as u8;
    report[2] = mode;
    report[3] = speed;
    report[4] = direction;
    report[5] = brightness;
    report
}

pub(super) fn build_global_rgb_commit_report() -> [u8; 65] {
    let mut report = [0u8; 65];
    report[0] = 0xE0;
    report[1] = 0x60;
    report[2] = 0x00;
    report[3] = 0x01;
    report
}

pub(super) fn build_argb_sync_report(enabled: bool) -> [u8; 65] {
    let mut report = [0u8; 65];
    report[0] = 0xE0;
    report[1] = 0x10;
    report[2] = 0x61;
    report[3] = u8::from(enabled);
    report
}

pub(super) fn build_rpm_query_report() -> [u8; 65] {
    let mut report = [0u8; 65];
    report[0] = 0xE0;
    report[1] = 0x50;
    report[2] = 0x00;
    report
}

pub(super) fn normalize_effect_speed(speed: u8) -> u8 {
    match speed {
        0 => 0x02,
        1 => 0x01,
        2 => 0x00,
        3 => 0xFE,
        _ => speed,
    }
}

pub(super) fn map_brightness(percent: i32) -> u8 {
    if percent <= 0 {
        0x08
    } else if percent <= 25 {
        0x03
    } else if percent <= 50 {
        0x02
    } else if percent <= 75 {
        0x01
    } else {
        0x00
    }
}

pub(super) fn normalize_fan_count(fan_count: i32) -> i32 {
    if fan_count <= 0 {
        4
    } else {
        fan_count.clamp(1, 4)
    }
}
