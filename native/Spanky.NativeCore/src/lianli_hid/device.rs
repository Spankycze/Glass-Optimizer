//! HID interface discovery, controller open, report transport and retries.

use std::ffi::c_void;
use std::ptr::null_mut;
use std::thread::sleep;
use std::time::Duration;

use windows::core::PCWSTR;
use windows::Win32::Devices::DeviceAndDriverInstallation::{
    SetupDiDestroyDeviceInfoList, SetupDiEnumDeviceInterfaces, SetupDiGetClassDevsW,
    SetupDiGetDeviceInterfaceDetailW, DIGCF_DEVICEINTERFACE, DIGCF_PRESENT, HDEVINFO,
    SP_DEVICE_INTERFACE_DATA, SP_DEVICE_INTERFACE_DETAIL_DATA_W,
};
use windows::Win32::Devices::HumanInterfaceDevice::{
    HidD_FreePreparsedData, HidD_GetAttributes, HidD_GetHidGuid, HidD_GetInputReport,
    HidD_GetPreparsedData, HidD_SetFeature, HidP_GetCaps, HIDD_ATTRIBUTES, HIDP_CAPS,
    PHIDP_PREPARSED_DATA,
};
use windows::Win32::Foundation::{CloseHandle, GetLastError, ERROR_NO_MORE_ITEMS, HANDLE};
use windows::Win32::Storage::FileSystem::{
    CreateFileW, WriteFile, FILE_ATTRIBUTE_NORMAL, FILE_SHARE_READ, FILE_SHARE_WRITE, OPEN_EXISTING,
};

use crate::disk_probe::interface_detail_path;

use super::reports::{
    build_fan_mode_report, build_fan_speed_report, build_rgb_color_report, build_rgb_commit_report,
    build_rgb_start_report, normalize_effect_speed, parse_rpm_input_report,
};
use super::{
    HidError, STAGE_FEATURE_SEND_FAILED, STAGE_INPUT_REPORT_FAILED, STAGE_NOT_FOUND,
    STAGE_NO_FEATURE_REPORT, STAGE_NO_INPUT_REPORT, STAGE_NO_OUTPUT_REPORT, STAGE_OPEN_FAILED,
    STAGE_OUTPUT_REPORT_TOO_LONG, STAGE_OUTPUT_WRITE_FAILED,
};

const VENDOR_ID: u16 = 0x0CF2;
const PRODUCT_ID: u16 = 0xA102;
const RETRY_ATTEMPTS: usize = 3;
const MAX_ENUM_INTERFACES: u32 = 8192;

const GENERIC_READ: u32 = 0x8000_0000;
const GENERIC_WRITE: u32 = 0x4000_0000;

struct OwnedHandle(HANDLE);

impl Drop for OwnedHandle {
    fn drop(&mut self) {
        if !self.0.is_invalid() && !self.0 .0.is_null() {
            // SAFETY: handle was acquired from CreateFileW and is closed exactly once.
            unsafe {
                let _ = CloseHandle(self.0);
            }
        }
    }
}

struct OwnedDevInfoSet(HDEVINFO);

impl Drop for OwnedDevInfoSet {
    fn drop(&mut self) {
        if !self.0.is_invalid() {
            // SAFETY: info set was acquired from SetupDiGetClassDevsW and is destroyed once.
            unsafe {
                let _ = SetupDiDestroyDeviceInfoList(self.0);
            }
        }
    }
}

struct OwnedPreparsedData(PHIDP_PREPARSED_DATA);

impl Drop for OwnedPreparsedData {
    fn drop(&mut self) {
        if self.0 .0 != 0 {
            // SAFETY: preparsed data was acquired from HidD_GetPreparsedData and is freed once.
            unsafe {
                let _ = HidD_FreePreparsedData(self.0);
            }
        }
    }
}

fn win32_code(error: &windows::core::Error) -> u32 {
    let raw = error.code().0 as u32;
    if (raw & 0xFFFF_0000) == 0x8007_0000 {
        raw & 0xFFFF
    } else {
        raw
    }
}

pub(super) fn pack_write_counts(written: u32, wire_len: usize) -> u32 {
    let w = written.min(u32::from(u16::MAX)) << 16;
    let total = (wire_len as u32).min(u32::from(u16::MAX));
    w | total
}

unsafe fn read_caps(handle: HANDLE) -> Option<HIDP_CAPS> {
    let mut preparsed = PHIDP_PREPARSED_DATA(null_mut::<c_void>() as isize);
    if !HidD_GetPreparsedData(handle, &mut preparsed) || preparsed.0 == 0 {
        return None;
    }
    let guard = OwnedPreparsedData(preparsed);
    let mut caps = HIDP_CAPS::default();
    HidP_GetCaps(guard.0, &mut caps).is_ok().then_some(caps)
}

unsafe fn hid_interface_matches(handle: HANDLE, vendor_id: u16, product_id: u16) -> bool {
    let mut attributes = HIDD_ATTRIBUTES {
        Size: std::mem::size_of::<HIDD_ATTRIBUTES>() as u32,
        ..Default::default()
    };
    if !HidD_GetAttributes(handle, &mut attributes)
        || attributes.VendorID != vendor_id
        || attributes.ProductID != product_id
    {
        return false;
    }
    read_caps(handle).is_some_and(|caps| {
        caps.FeatureReportByteLength > 0
            && caps.InputReportByteLength > 0
            && caps.OutputReportByteLength > 0
    })
}

unsafe fn find_controller_path() -> Option<String> {
    let class = HidD_GetHidGuid();
    let Ok(raw_set) = SetupDiGetClassDevsW(
        Some(&class),
        PCWSTR::null(),
        None,
        DIGCF_PRESENT | DIGCF_DEVICEINTERFACE,
    ) else {
        return None;
    };
    if raw_set.is_invalid() {
        return None;
    }
    let set = OwnedDevInfoSet(raw_set);
    let header_size = std::mem::size_of::<SP_DEVICE_INTERFACE_DETAIL_DATA_W>() as u32;

    let mut member = 0u32;
    while member < MAX_ENUM_INTERFACES {
        let mut interface = SP_DEVICE_INTERFACE_DATA {
            cbSize: std::mem::size_of::<SP_DEVICE_INTERFACE_DATA>() as u32,
            ..Default::default()
        };
        if let Err(error) = SetupDiEnumDeviceInterfaces(set.0, None, &class, member, &mut interface)
        {
            if error.code() == ERROR_NO_MORE_ITEMS.to_hresult() {
                break;
            }
            member += 1;
            continue;
        }
        member += 1;

        let mut required = 0u32;
        let _ =
            SetupDiGetDeviceInterfaceDetailW(set.0, &interface, None, 0, Some(&mut required), None);
        if !(header_size..=64 * 1024).contains(&required) {
            continue;
        }
        let words = (required as usize).div_ceil(4);
        let mut detail_words = vec![0u32; words];
        detail_words[0] = header_size;
        if SetupDiGetDeviceInterfaceDetailW(
            set.0,
            &interface,
            Some(
                detail_words
                    .as_mut_ptr()
                    .cast::<SP_DEVICE_INTERFACE_DETAIL_DATA_W>(),
            ),
            required,
            Some(&mut required),
            None,
        )
        .is_err()
        {
            continue;
        }
        let detail_bytes = std::slice::from_raw_parts(
            detail_words.as_ptr().cast::<u8>(),
            (required as usize).min(detail_words.len() * 4),
        );
        let Some(path) = interface_detail_path(detail_bytes) else {
            continue;
        };
        let wide_path: Vec<u16> = path.encode_utf16().chain(std::iter::once(0)).collect();
        let Ok(raw_handle) = CreateFileW(
            PCWSTR(wide_path.as_ptr()),
            0,
            FILE_SHARE_READ | FILE_SHARE_WRITE,
            None,
            OPEN_EXISTING,
            FILE_ATTRIBUTE_NORMAL,
            None,
        ) else {
            continue;
        };
        let handle = OwnedHandle(raw_handle);
        if hid_interface_matches(handle.0, VENDOR_ID, PRODUCT_ID) {
            return Some(path);
        }
    }
    None
}

unsafe fn open_controller() -> Result<OwnedHandle, HidError> {
    let Some(path) = find_controller_path() else {
        return Err(HidError::new(STAGE_NOT_FOUND, 0, 0));
    };
    let wide_path: Vec<u16> = path.encode_utf16().chain(std::iter::once(0)).collect();
    match CreateFileW(
        PCWSTR(wide_path.as_ptr()),
        GENERIC_READ | GENERIC_WRITE,
        FILE_SHARE_READ | FILE_SHARE_WRITE,
        None,
        OPEN_EXISTING,
        FILE_ATTRIBUTE_NORMAL,
        None,
    ) {
        Ok(handle) if !handle.is_invalid() && !handle.0.is_null() => Ok(OwnedHandle(handle)),
        Ok(_) => Err(HidError::new(STAGE_OPEN_FAILED, GetLastError().0, 0)),
        Err(error) => Err(HidError::new(STAGE_OPEN_FAILED, win32_code(&error), 0)),
    }
}

pub(super) unsafe fn send_feature_report(handle: HANDLE, report: &[u8]) -> Result<(), HidError> {
    let Some(caps) = read_caps(handle).filter(|c| c.FeatureReportByteLength > 0) else {
        return Err(HidError::new(STAGE_NO_FEATURE_REPORT, 0, 0));
    };
    let transport_len = usize::from(caps.FeatureReportByteLength);
    let mut wire = vec![0u8; transport_len];
    let copied = wire.len().min(report.len());
    wire[..copied].copy_from_slice(&report[..copied]);
    if !HidD_SetFeature(handle, wire.as_ptr().cast(), wire.len() as u32) {
        return Err(HidError::new(
            STAGE_FEATURE_SEND_FAILED,
            GetLastError().0,
            wire.len() as u32,
        ));
    }
    Ok(())
}

unsafe fn write_output_report(handle: HANDLE, report: &[u8]) -> Result<(), HidError> {
    let Some(caps) = read_caps(handle).filter(|c| c.OutputReportByteLength > 0) else {
        return Err(HidError::new(STAGE_NO_OUTPUT_REPORT, 0, 0));
    };
    let transport_len = usize::from(caps.OutputReportByteLength);
    if report.len() > transport_len {
        return Err(HidError::new(
            STAGE_OUTPUT_REPORT_TOO_LONG,
            report.len() as u32,
            transport_len as u32,
        ));
    }
    let mut wire = vec![0u8; transport_len];
    wire[..report.len()].copy_from_slice(report);
    let mut written = 0u32;
    if let Err(error) = WriteFile(handle, Some(&wire), Some(&mut written), None) {
        return Err(HidError::new(
            STAGE_OUTPUT_WRITE_FAILED,
            win32_code(&error),
            pack_write_counts(written, wire.len()),
        ));
    }
    if written as usize != wire.len() {
        return Err(HidError::new(
            STAGE_OUTPUT_WRITE_FAILED,
            GetLastError().0,
            pack_write_counts(written, wire.len()),
        ));
    }
    Ok(())
}

pub(super) unsafe fn write_fan_speed(
    handle: HANDLE,
    channel: u8,
    percent: i32,
) -> Result<(), HidError> {
    send_feature_report(handle, &build_fan_mode_report(channel, false))?;
    sleep(Duration::from_millis(35));
    send_feature_report(handle, &build_fan_speed_report(channel, percent))?;
    sleep(Duration::from_millis(70));
    Ok(())
}

#[derive(Clone, Copy)]
pub(super) struct RgbEffectParams {
    pub(super) mode: u8,
    pub(super) speed: u8,
    pub(super) direction: u8,
    pub(super) red: u8,
    pub(super) green: u8,
    pub(super) blue: u8,
    pub(super) brightness: u8,
}

pub(super) unsafe fn write_rgb_effect(
    handle: HANDLE,
    channel: u8,
    params: RgbEffectParams,
) -> Result<(), HidError> {
    let normalized_speed = normalize_effect_speed(params.speed);
    send_feature_report(handle, &build_rgb_start_report(channel, 4))?;
    sleep(Duration::from_millis(15));
    write_output_report(
        handle,
        &build_rgb_color_report(channel, params.red, params.green, params.blue, 4),
    )?;
    sleep(Duration::from_millis(15));
    send_feature_report(
        handle,
        &build_rgb_commit_report(
            channel,
            params.mode,
            normalized_speed,
            params.direction,
            params.brightness,
        ),
    )?;
    sleep(Duration::from_millis(15));
    Ok(())
}

pub(super) unsafe fn read_fan_rpms_on_handle(handle: HANDLE) -> Result<[i32; 4], HidError> {
    let Some(caps) = read_caps(handle).filter(|c| c.InputReportByteLength > 0) else {
        return Err(HidError::new(STAGE_NO_INPUT_REPORT, 0, 0));
    };
    let mut query = [0u8; 65];
    query[0] = 0xE0;
    query[1] = 0x50;
    send_feature_report(handle, &query)?;
    sleep(Duration::from_millis(20));

    let mut input = vec![0u8; usize::from(caps.InputReportByteLength)];
    input[0] = 0xE0;
    if !HidD_GetInputReport(handle, input.as_mut_ptr().cast(), input.len() as u32) {
        return Err(HidError::new(
            STAGE_INPUT_REPORT_FAILED,
            GetLastError().0,
            0,
        ));
    }
    parse_rpm_input_report(&input)
}

pub(super) unsafe fn with_controller_retry<T, F>(mut action: F) -> Result<T, HidError>
where
    F: FnMut(HANDLE) -> Result<T, HidError>,
{
    let mut last_error = HidError::new(STAGE_NOT_FOUND, 0, 0);
    for attempt in 0..RETRY_ATTEMPTS {
        match open_controller().and_then(|handle| action(handle.0)) {
            Ok(value) => return Ok(value),
            Err(error) => {
                last_error = error;
                if attempt + 1 < RETRY_ATTEMPTS {
                    sleep(Duration::from_millis(120 + (attempt as u64) * 180));
                }
            }
        }
    }
    Err(last_error)
}
