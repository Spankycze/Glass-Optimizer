use std::io;
use std::thread;
use std::time::Duration;

use windows::core::PCWSTR;
use windows::Win32::Devices::HumanInterfaceDevice::{
    HidD_FreePreparsedData, HidD_GetInputReport, HidD_GetPreparsedData, HidD_SetFeature,
    HidP_GetCaps, HIDP_CAPS, PHIDP_PREPARSED_DATA,
};
use windows::Win32::Foundation::{CloseHandle, GetLastError, HANDLE};
use windows::Win32::Storage::FileSystem::{
    CreateFileW, WriteFile, FILE_FLAGS_AND_ATTRIBUTES, FILE_SHARE_READ, FILE_SHARE_WRITE,
    OPEN_EXISTING,
};

use crate::native::NativeCore;

pub const VENDOR_ID: u16 = 0x0CF2;
pub const PRODUCT_ID: u16 = 0xA102;
pub const PHYSICAL_FAN_CHANNELS: usize = 4;
pub const RGB_CHANNELS: usize = 8;
pub const MINIMUM_RPM: i32 = 200;
pub const MAXIMUM_RPM: i32 = 2100;
pub const MINIMUM_SAFE_RPM: i32 = 500;
pub const MINIMUM_SAFE_PERCENT: i32 = 16;
pub const MAXIMUM_READ_RPM: i32 = 6000;

const RETRY_ATTEMPTS: usize = 3;
const GENERIC_READ: u32 = 0x8000_0000;
const GENERIC_WRITE: u32 = 0x4000_0000;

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

pub fn percent_to_rpm(percent: i32) -> i32 {
    let percent = percent.clamp(0, 100);
    MINIMUM_RPM + (((MAXIMUM_RPM - MINIMUM_RPM) * percent) as f64 / 100.0).round_ties_even() as i32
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

pub fn set_motherboard_pwm(native: &NativeCore, channel: i32) -> io::Result<()> {
    validate_fan_channel(channel)?;
    with_controller_retry(native, |handle| {
        send_feature_report(handle, &build_fan_mode_report(channel as usize, true))?;
        thread::sleep(Duration::from_millis(120));
        Ok(())
    })
}

pub fn set_all_static_color(
    native: &NativeCore,
    red: u8,
    green: u8,
    blue: u8,
    brightness_percent: i32,
) -> io::Result<()> {
    with_controller_retry(native, |handle| {
        let brightness = map_brightness(brightness_percent);
        for channel in 0..RGB_CHANNELS {
            write_rgb_effect(
                handle, channel, 0x01, 0x00, 0x00, red, green, blue, brightness, 4,
            )?;
        }
        send_global_rgb_commit(handle)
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

fn validate_fan_channel(channel: i32) -> io::Result<()> {
    if (0..PHYSICAL_FAN_CHANNELS as i32).contains(&channel) {
        Ok(())
    } else {
        Err(invalid_input("Fan channel must be 0-3."))
    }
}

fn write_fan_speed(handle: HANDLE, channel: usize, percent: i32) -> io::Result<()> {
    send_feature_report(handle, &build_fan_mode_report(channel, false))?;
    thread::sleep(Duration::from_millis(35));
    send_feature_report(handle, &build_fan_speed_report(channel, percent))?;
    thread::sleep(Duration::from_millis(70));
    Ok(())
}

#[expect(
    clippy::too_many_arguments,
    reason = "Argumenty odpovídají přímému HID effect API."
)]
fn write_rgb_effect(
    handle: HANDLE,
    rgb_channel: usize,
    mode: u8,
    speed: u8,
    direction: u8,
    red: u8,
    green: u8,
    blue: u8,
    brightness: u8,
    fan_count: i32,
) -> io::Result<()> {
    let speed = normalize_effect_speed(speed);
    send_feature_report(handle, &build_rgb_start_report(rgb_channel, fan_count))?;
    thread::sleep(Duration::from_millis(15));
    write_output_report(
        handle,
        &build_rgb_color_report(rgb_channel, red, green, blue, fan_count),
    )?;
    thread::sleep(Duration::from_millis(15));
    send_feature_report(
        handle,
        &build_rgb_commit_report(rgb_channel, mode, speed, direction, brightness),
    )?;
    thread::sleep(Duration::from_millis(15));
    Ok(())
}

fn send_global_rgb_commit(handle: HANDLE) -> io::Result<()> {
    send_feature_report(handle, &build_global_rgb_commit_report())?;
    thread::sleep(Duration::from_millis(20));
    Ok(())
}

fn with_controller_retry<T>(
    native: &NativeCore,
    mut action: impl FnMut(HANDLE) -> io::Result<T>,
) -> io::Result<T> {
    let mut last_error = io::Error::other("Lian Li controller neodpověděl.");
    for attempt in 0..RETRY_ATTEMPTS {
        let result = match ControllerHandle::open(native) {
            Ok(controller) => action(controller.0),
            Err(error) => Err(error),
        };
        match result {
            Ok(value) => return Ok(value),
            Err(error) => {
                last_error = error;
                if attempt + 1 < RETRY_ATTEMPTS {
                    thread::sleep(Duration::from_millis(120 + attempt as u64 * 180));
                }
            }
        }
    }

    Err(io::Error::other(format!(
        "Lian Li controller nereaguje ani po automatickém reconnectu: {last_error}"
    )))
}

fn build_fan_mode_report(channel: usize, motherboard_pwm: bool) -> [u8; 65] {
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

fn build_fan_speed_report(channel: usize, percent: i32) -> [u8; 65] {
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

fn build_rgb_start_report(channel: usize, fan_count: i32) -> [u8; 65] {
    let mut report = [0u8; 65];
    report[0] = 0xE0;
    report[1] = 0x10;
    report[2] = 0x60;
    report[3] = (1 + channel / 2) as u8;
    report[4] = normalize_fan_count(fan_count) as u8;
    report
}

fn build_rgb_color_report(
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

fn build_rgb_commit_report(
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

fn build_global_rgb_commit_report() -> [u8; 65] {
    let mut report = [0u8; 65];
    report[0] = 0xE0;
    report[1] = 0x60;
    report[2] = 0x00;
    report[3] = 0x01;
    report
}

fn build_argb_sync_report(enabled: bool) -> [u8; 65] {
    let mut report = [0u8; 65];
    report[0] = 0xE0;
    report[1] = 0x10;
    report[2] = 0x61;
    report[3] = u8::from(enabled);
    report
}

fn build_rpm_query_report() -> [u8; 65] {
    let mut report = [0u8; 65];
    report[0] = 0xE0;
    report[1] = 0x50;
    report[2] = 0x00;
    report
}

fn normalize_effect_speed(speed: u8) -> u8 {
    match speed {
        0 => 0x02,
        1 => 0x01,
        2 => 0x00,
        3 => 0xFE,
        _ => speed,
    }
}

fn map_brightness(percent: i32) -> u8 {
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

fn normalize_fan_count(fan_count: i32) -> i32 {
    if fan_count <= 0 {
        4
    } else {
        fan_count.clamp(1, 4)
    }
}

fn read_fan_rpms_core(native: &NativeCore, handle: HANDLE) -> io::Result<[i32; 4]> {
    let mut rpms = [0i32; 4];
    let result = native.lianli_read_fan_rpms(handle, &mut rpms)?;
    match result.stage {
        1 => Ok(result.rpms),
        2 => Err(io::Error::new(
            io::ErrorKind::InvalidData,
            "Lian Li HID rozhraní nemá Input Report.",
        )),
        3 => Err(io::Error::new(
            io::ErrorKind::InvalidData,
            "Lian Li HID rozhraní nemá Feature Report.",
        )),
        4 => Err(io::Error::other(format!(
            "Lian Li Feature Report selhal ({} B, win32={}).",
            result.detail_b, result.detail_a as i32
        ))),
        5 => Err(io::Error::other(format!(
            "Lian Li RPM Input Report selhal (win32={}).",
            result.detail_a as i32
        ))),
        6 => Err(io::Error::new(
            io::ErrorKind::InvalidData,
            format!("Lian Li RPM report je krátký ({} B).", result.detail_a),
        )),
        7 => Err(io::Error::new(
            io::ErrorKind::InvalidData,
            format!(
                "Lian Li RPM report obsahuje neplatnou hodnotu {} na kanálu {}.",
                result.detail_a, result.detail_b
            ),
        )),
        _ => read_fan_rpms_local(handle),
    }
}

fn read_fan_rpms_local(handle: HANDLE) -> io::Result<[i32; 4]> {
    let caps = get_caps(handle)
        .filter(|caps| caps.InputReportByteLength > 0)
        .ok_or_else(|| {
            io::Error::new(
                io::ErrorKind::InvalidData,
                "Lian Li HID rozhraní nemá Input Report.",
            )
        })?;
    if caps.FeatureReportByteLength == 0 {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            "Lian Li HID rozhraní nemá Feature Report.",
        ));
    }

    send_feature_report(handle, &build_rpm_query_report())?;
    thread::sleep(Duration::from_millis(20));

    let mut input = vec![0u8; caps.InputReportByteLength as usize];
    input[0] = 0xE0;
    // SAFETY: Handle je platný HID handle a buffer má velikost uvedenou třetím argumentem.
    let ok = unsafe { HidD_GetInputReport(handle, input.as_mut_ptr().cast(), input.len() as u32) };
    if !ok {
        return Err(io::Error::from_raw_os_error(last_error_code() as i32));
    }

    let payload_offset = usize::from(input.len() >= 9);
    if input.len() - payload_offset < 8 {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            format!("Lian Li RPM report je krátký ({} B).", input.len()),
        ));
    }

    let mut rpms = [0i32; 4];
    for (channel, rpm) in rpms.iter_mut().enumerate() {
        let offset = payload_offset + channel * 2;
        let value = (u16::from(input[offset]) << 8) | u16::from(input[offset + 1]);
        if value > MAXIMUM_READ_RPM as u16 {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                format!(
                    "Lian Li RPM report obsahuje neplatnou hodnotu {value} na kanálu {}.",
                    channel + 1
                ),
            ));
        }
        *rpm = i32::from(value);
    }
    Ok(rpms)
}

fn get_caps(handle: HANDLE) -> Option<HIDP_CAPS> {
    let mut preparsed = PHIDP_PREPARSED_DATA(0);
    // SAFETY: Handle je platný HID handle a preparsed je writable lokální proměnná.
    let obtained = unsafe { HidD_GetPreparsedData(handle, &mut preparsed) };
    if !obtained || preparsed.0 == 0 {
        return None;
    }

    let mut caps = HIDP_CAPS::default();
    // SAFETY: preparsed pochází z úspěšného HID dotazu a caps je writable; free jej uvolní.
    let status = unsafe {
        let status = HidP_GetCaps(preparsed, &mut caps);
        let _ = HidD_FreePreparsedData(preparsed);
        status
    };
    status.is_ok().then_some(caps)
}

fn send_feature_report(handle: HANDLE, report: &[u8]) -> io::Result<()> {
    let caps = get_caps(handle)
        .filter(|caps| caps.FeatureReportByteLength > 0)
        .ok_or_else(|| {
            io::Error::new(
                io::ErrorKind::InvalidData,
                "Lian Li HID rozhraní nemá Feature Report.",
            )
        })?;
    let transport_length = caps.FeatureReportByteLength as usize;
    let mut wire = vec![0u8; transport_length];
    let copied = report.len().min(wire.len());
    wire[..copied].copy_from_slice(&report[..copied]);

    // SAFETY: Handle je platný HID handle a wire je čitelná buffer po celou délku volání.
    let ok = unsafe { HidD_SetFeature(handle, wire.as_ptr().cast(), wire.len() as u32) };
    if !ok {
        return Err(io::Error::from_raw_os_error(last_error_code() as i32));
    }
    Ok(())
}

fn write_output_report(handle: HANDLE, report: &[u8]) -> io::Result<()> {
    let caps = get_caps(handle)
        .filter(|caps| caps.OutputReportByteLength > 0)
        .ok_or_else(|| {
            io::Error::new(
                io::ErrorKind::InvalidData,
                "Lian Li HID rozhraní nemá Output Report.",
            )
        })?;
    let transport_length = caps.OutputReportByteLength as usize;
    if report.len() > transport_length {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            format!(
                "Lian Li Output Report je moc dlouhý ({}>{transport_length}).",
                report.len()
            ),
        ));
    }

    let mut wire = vec![0u8; transport_length];
    wire[..report.len()].copy_from_slice(report);
    let mut written = 0u32;
    // SAFETY: Handle je platný, wire je čitelná a written je writable lokální proměnná.
    let result = unsafe { WriteFile(handle, Some(wire.as_slice()), Some(&mut written), None) };
    if let Err(error) = result {
        return Err(io::Error::from_raw_os_error(error.code().0));
    }
    if written as usize != wire.len() {
        let code = last_error_code();
        return Err(io::Error::new(
            io::ErrorKind::WriteZero,
            format!(
                "Lian Li Output Report selhal ({}/{} B, win32={code}).",
                written,
                wire.len()
            ),
        ));
    }
    Ok(())
}

fn last_error_code() -> u32 {
    // SAFETY: GetLastError pouze čte poslední chybu aktuálního vlákna.
    unsafe { GetLastError().0 }
}

fn invalid_input(message: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidInput, message)
}

struct ControllerHandle(HANDLE);

impl ControllerHandle {
    fn open(native: &NativeCore) -> io::Result<Self> {
        let path = native
            .find_hid_controller_path(VENDOR_ID, PRODUCT_ID)?
            .filter(|path| !path.is_empty())
            .ok_or_else(|| {
                io::Error::new(
                    io::ErrorKind::NotFound,
                    "Lian Li SL-Infinity controller 0CF2:A102 nebyl nalezen.",
                )
            })?;
        let wide: Vec<u16> = path.encode_utf16().chain(Some(0)).collect();
        // SAFETY: wide je null-terminated UTF-16 a CreateFileW neukládá pointer po návratu.
        let handle = unsafe {
            CreateFileW(
                PCWSTR(wide.as_ptr()),
                GENERIC_READ | GENERIC_WRITE,
                FILE_SHARE_READ | FILE_SHARE_WRITE,
                None,
                OPEN_EXISTING,
                FILE_FLAGS_AND_ATTRIBUTES(0),
                None,
            )
        }
        .map_err(|error| io::Error::from_raw_os_error(error.code().0))?;
        Ok(Self(handle))
    }
}

impl Drop for ControllerHandle {
    fn drop(&mut self) {
        if !self.0.is_invalid() {
            // SAFETY: Tato instance vlastní platný handle z CreateFileW a drop nastane jednou.
            let _ = unsafe { CloseHandle(self.0) };
        }
    }
}
