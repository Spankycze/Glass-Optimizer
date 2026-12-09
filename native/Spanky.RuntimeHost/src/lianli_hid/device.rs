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

use super::reports::*;
use super::*;
use crate::native::NativeCore;

pub(super) fn validate_fan_channel(channel: i32) -> io::Result<()> {
    if (0..PHYSICAL_FAN_CHANNELS as i32).contains(&channel) {
        Ok(())
    } else {
        Err(invalid_input("Fan channel must be 0-3."))
    }
}

pub(super) fn write_fan_speed(handle: HANDLE, channel: usize, percent: i32) -> io::Result<()> {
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
pub(super) fn write_rgb_effect(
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

pub(super) fn send_global_rgb_commit(handle: HANDLE) -> io::Result<()> {
    send_feature_report(handle, &build_global_rgb_commit_report())?;
    thread::sleep(Duration::from_millis(20));
    Ok(())
}

pub(super) fn with_controller_retry<T>(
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

pub(super) fn read_fan_rpms_core(native: &NativeCore, handle: HANDLE) -> io::Result<[i32; 4]> {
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

pub(super) fn read_fan_rpms_local(handle: HANDLE) -> io::Result<[i32; 4]> {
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

pub(super) fn get_caps(handle: HANDLE) -> Option<HIDP_CAPS> {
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

pub(super) fn send_feature_report(handle: HANDLE, report: &[u8]) -> io::Result<()> {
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

pub(super) fn write_output_report(handle: HANDLE, report: &[u8]) -> io::Result<()> {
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
        return Err(crate::win32_error::io_error(error));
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

pub(super) fn last_error_code() -> u32 {
    // SAFETY: GetLastError pouze čte poslední chybu aktuálního vlákna.
    unsafe { GetLastError().0 }
}

pub(super) fn invalid_input(message: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidInput, message)
}

pub(super) struct ControllerHandle(HANDLE);

impl ControllerHandle {
    pub(super) fn open(native: &NativeCore) -> io::Result<Self> {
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
        .map_err(crate::win32_error::io_error)?;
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
