use std::io;
use std::thread;
use std::time::Duration;

use super::device::*;
use super::reports::*;
use super::*;
use crate::native::NativeCore;

#[derive(Clone, Debug, Eq, PartialEq)]
pub struct ControllerInfo {
    pub present: bool,
    pub device_path: Option<String>,
    pub display_name: String,
}

pub fn detect(native: &NativeCore) -> ControllerInfo {
    let device_path = native
        .find_hid_controller_path(VENDOR_ID, PRODUCT_ID)
        .ok()
        .flatten()
        .filter(|path| !path.is_empty());
    let present = device_path.is_some();
    let display_name = if present {
        "Lian Li UNI FAN SL-Infinity"
    } else {
        "Lian Li SL-Infinity controller nenalezen"
    }
    .to_owned();

    ControllerInfo {
        present,
        device_path,
        display_name,
    }
}

pub fn read_fan_rpms(native: &NativeCore) -> io::Result<[i32; 4]> {
    with_controller_retry(native, |handle| read_fan_rpms_core(native, handle))
}

pub fn set_all_fan_rpm(native: &NativeCore, rpm: i32) -> io::Result<()> {
    let rpm = rpm.clamp(MINIMUM_SAFE_RPM, MAXIMUM_RPM);
    let percent = rpm_to_percent(rpm).clamp(MINIMUM_SAFE_PERCENT, 100);
    set_all_fan_speed(native, percent)
}

pub fn set_fan_rpm(
    native: &NativeCore,
    channel: i32,
    rpm: i32,
    calibrated_max_rpm: i32,
) -> io::Result<()> {
    validate_fan_channel(channel)?;
    let calibrated_max_rpm = calibrated_max_rpm.clamp(1200, 2600);
    let rpm = rpm.clamp(MINIMUM_SAFE_RPM, calibrated_max_rpm);
    let denominator = (calibrated_max_rpm - MINIMUM_RPM).max(1);
    let percent =
        ((rpm - MINIMUM_RPM) as f64 * 100.0 / denominator as f64).round_ties_even() as i32;
    set_fan_speed(native, channel, percent.clamp(MINIMUM_SAFE_PERCENT, 100))
}

pub fn set_all_fan_speed(native: &NativeCore, percent: i32) -> io::Result<()> {
    let percent = percent.clamp(MINIMUM_SAFE_PERCENT, 100);
    with_controller_retry(native, |handle| {
        for channel in 0..PHYSICAL_FAN_CHANNELS {
            write_fan_speed(handle, channel, percent)?;
        }
        Ok(())
    })
}

pub fn set_fan_speed(native: &NativeCore, channel: i32, percent: i32) -> io::Result<()> {
    validate_fan_channel(channel)?;
    let percent = percent.clamp(MINIMUM_SAFE_PERCENT, 100);
    with_controller_retry(native, |handle| {
        write_fan_speed(handle, channel as usize, percent)
    })
}

pub fn rpm_to_percent(rpm: i32) -> i32 {
    let rpm = rpm.clamp(MINIMUM_RPM, MAXIMUM_RPM);
    let percent = ((rpm - MINIMUM_RPM) as f64 * 100.0 / (MAXIMUM_RPM - MINIMUM_RPM) as f64)
        .round_ties_even() as i32;
    percent.clamp(0, 100)
}

pub fn set_all_motherboard_pwm(native: &NativeCore) -> io::Result<()> {
    with_controller_retry(native, |handle| {
        for channel in 0..PHYSICAL_FAN_CHANNELS {
            send_feature_report(handle, &build_fan_mode_report(channel, true))?;
            thread::sleep(Duration::from_millis(120));
        }
        Ok(())
    })
}

pub fn set_argb_sync(native: &NativeCore, enabled: bool) -> io::Result<()> {
    with_controller_retry(native, |handle| {
        send_feature_report(handle, &build_argb_sync_report(enabled))
    })
}

#[expect(
    clippy::too_many_arguments,
    reason = "Argumenty odpovídají přímému HID effect API."
)]
pub fn set_all_effect(
    native: &NativeCore,
    mode: u8,
    speed: u8,
    direction: u8,
    red: u8,
    green: u8,
    blue: u8,
    brightness_percent: i32,
) -> io::Result<()> {
    with_controller_retry(native, |handle| {
        let brightness = map_brightness(brightness_percent);
        for channel in 0..RGB_CHANNELS {
            write_rgb_effect(
                handle, channel, mode, speed, direction, red, green, blue, brightness, 4,
            )?;
        }
        send_global_rgb_commit(handle)
    })
}

#[expect(
    clippy::too_many_arguments,
    reason = "Argumenty odpovídají přímému HID effect API."
)]
pub fn set_channel_effect(
    native: &NativeCore,
    fan_channel: i32,
    mode: u8,
    speed: u8,
    direction: u8,
    red: u8,
    green: u8,
    blue: u8,
    brightness_percent: i32,
    fan_count: i32,
) -> io::Result<()> {
    validate_fan_channel(fan_channel)?;
    let fan_count = normalize_fan_count(fan_count);
    with_controller_retry(native, |handle| {
        let brightness = map_brightness(brightness_percent);
        let first_rgb_channel = fan_channel as usize * 2;
        write_rgb_effect(
            handle,
            first_rgb_channel,
            mode,
            speed,
            direction,
            red,
            green,
            blue,
            brightness,
            fan_count,
        )?;
        write_rgb_effect(
            handle,
            first_rgb_channel + 1,
            mode,
            speed,
            direction,
            red,
            green,
            blue,
            brightness,
            fan_count,
        )?;
        send_global_rgb_commit(handle)
    })
}

#[expect(
    clippy::too_many_arguments,
    reason = "Argumenty odpovídají přímému HID effect API."
)]
pub fn set_zone_effect(
    native: &NativeCore,
    fan_channel: i32,
    zone: i32,
    mode: u8,
    speed: u8,
    direction: u8,
    red: u8,
    green: u8,
    blue: u8,
    brightness_percent: i32,
    fan_count: i32,
) -> io::Result<()> {
    validate_fan_channel(fan_channel)?;
    if !(0..=1).contains(&zone) {
        return Err(invalid_input("Zone musí být 0-1."));
    }
    let fan_count = normalize_fan_count(fan_count);
    with_controller_retry(native, |handle| {
        let brightness = map_brightness(brightness_percent);
        let rgb_channel = fan_channel as usize * 2 + zone as usize;
        write_rgb_effect(
            handle,
            rgb_channel,
            mode,
            speed,
            direction,
            red,
            green,
            blue,
            brightness,
            fan_count,
        )?;
        send_global_rgb_commit(handle)
    })
}
