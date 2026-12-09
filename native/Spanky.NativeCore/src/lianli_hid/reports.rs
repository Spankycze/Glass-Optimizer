//! SL-Infinity HID report builders, effect mappings and response parsing.

use super::{HidError, STAGE_INVALID_RPM_VALUE, STAGE_SHORT_RPM_REPORT};

pub(super) fn build_fan_mode_report(channel: u8, motherboard_pwm: bool) -> [u8; 65] {
    let mut report = [0u8; 65];
    report[0] = 0xE0;
    report[1] = 0x10;
    report[2] = 0x62;
    let pwm_bit = if motherboard_pwm {
        0x01u8 << channel
    } else {
        0
    };
    report[3] = (0x10u8 << channel) | pwm_bit;
    report
}

pub(super) fn build_fan_speed_report(channel: u8, percent: i32) -> [u8; 65] {
    let mut report = [0u8; 65];
    report[0] = 0xE0;
    report[1] = 0x20u8.wrapping_add(channel);
    report[2] = 0x00;
    report[3] = if percent == 0 {
        10
    } else {
        let scaled = ((250.0_f64 + 17.5_f64 * f64::from(percent)) / 20.0_f64) as i32;
        scaled.clamp(0, 255) as u8
    };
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

pub(super) fn build_rgb_start_report(channel: u8, fan_count: u8) -> [u8; 65] {
    let mut report = [0u8; 65];
    report[0] = 0xE0;
    report[1] = 0x10;
    report[2] = 0x60;
    report[3] = 1u8.wrapping_add(channel / 2);
    report[4] = fan_count.clamp(1, 4);
    report
}

pub(super) fn build_rgb_color_report(
    channel: u8,
    red: u8,
    green: u8,
    blue: u8,
    fan_count: u8,
) -> [u8; 353] {
    let mut report = [0u8; 353];
    report[0] = 0xE0;
    report[1] = 0x30u8.wrapping_add(channel);
    let clamped_fans = usize::from(fan_count.clamp(1, 4));
    let leds_per_fan = if channel.is_multiple_of(2) { 8 } else { 12 };
    let total_leds = clamped_fans * leds_per_fan;
    for led in 0..total_leds {
        let offset = 2 + led * 3;
        report[offset] = red;
        report[offset + 1] = blue; // wire order is R, B, G
        report[offset + 2] = green;
    }
    report
}

pub(super) fn build_rgb_commit_report(
    channel: u8,
    mode: u8,
    speed: u8,
    direction: u8,
    brightness: u8,
) -> [u8; 65] {
    let mut report = [0u8; 65];
    report[0] = 0xE0;
    report[1] = 0x10u8.wrapping_add(channel);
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

pub(super) const fn normalize_effect_speed(speed: u8) -> u8 {
    match speed {
        0 => 0x02,
        1 => 0x01,
        2 => 0x00,
        3 => 0xFE,
        _ => speed,
    }
}

pub(super) const fn map_brightness(percent: i32) -> u8 {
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

pub(super) fn parse_rpm_input_report(input: &[u8]) -> Result<[i32; 4], HidError> {
    let payload_offset = usize::from(input.len() >= 9);
    if input.len().saturating_sub(payload_offset) < 8 {
        return Err(HidError::new(STAGE_SHORT_RPM_REPORT, input.len() as u32, 0));
    }
    let mut rpms = [0i32; 4];
    for (channel, slot) in rpms.iter_mut().enumerate() {
        let offset = payload_offset + channel * 2;
        let value = (u32::from(input[offset]) << 8) | u32::from(input[offset + 1]);
        if value > 6000 {
            return Err(HidError::new(
                STAGE_INVALID_RPM_VALUE,
                value,
                (channel as u32) + 1,
            ));
        }
        *slot = value as i32;
    }
    Ok(rpms)
}
