use std::ffi::c_void;
use std::panic::{catch_unwind, AssertUnwindSafe};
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

const VENDOR_ID: u16 = 0x0CF2;
const PRODUCT_ID: u16 = 0xA102;
const PHYSICAL_FAN_CHANNELS: u8 = 4;
const RGB_CHANNELS: u8 = 8;
const MINIMUM_SAFE_PERCENT: i32 = 16;
const RETRY_ATTEMPTS: usize = 3;
const MAX_ENUM_INTERFACES: u32 = 8192;

const GENERIC_READ: u32 = 0x8000_0000;
const GENERIC_WRITE: u32 = 0x4000_0000;

const STATUS_OK: i32 = 1;
const STATUS_INVALID_ARGS: i32 = -1;

// Stage codes 2..=12 map 1:1 to the managed exception messages in
// LianLiSlInfinityService so callers preserve exact error semantics.
const STAGE_NOT_FOUND: i32 = 2;
const STAGE_OPEN_FAILED: i32 = 3;
const STAGE_NO_INPUT_REPORT: i32 = 4;
const STAGE_NO_OUTPUT_REPORT: i32 = 5;
const STAGE_NO_FEATURE_REPORT: i32 = 6;
const STAGE_OUTPUT_REPORT_TOO_LONG: i32 = 7;
const STAGE_OUTPUT_WRITE_FAILED: i32 = 8;
const STAGE_FEATURE_SEND_FAILED: i32 = 9;
const STAGE_INPUT_REPORT_FAILED: i32 = 10;
const STAGE_SHORT_RPM_REPORT: i32 = 11;
const STAGE_INVALID_RPM_VALUE: i32 = 12;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
struct HidError {
    stage: i32,
    detail_a: u32,
    detail_b: u32,
}

impl HidError {
    const fn new(stage: i32, detail_a: u32, detail_b: u32) -> Self {
        Self {
            stage,
            detail_a,
            detail_b,
        }
    }
}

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

fn pack_write_counts(written: u32, wire_len: usize) -> u32 {
    let w = written.min(u32::from(u16::MAX)) << 16;
    let total = (wire_len as u32).min(u32::from(u16::MAX));
    w | total
}

fn build_fan_mode_report(channel: u8, motherboard_pwm: bool) -> [u8; 65] {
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

fn build_fan_speed_report(channel: u8, percent: i32) -> [u8; 65] {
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

fn build_argb_sync_report(enabled: bool) -> [u8; 65] {
    let mut report = [0u8; 65];
    report[0] = 0xE0;
    report[1] = 0x10;
    report[2] = 0x61;
    report[3] = u8::from(enabled);
    report
}

fn build_rgb_start_report(channel: u8, fan_count: u8) -> [u8; 65] {
    let mut report = [0u8; 65];
    report[0] = 0xE0;
    report[1] = 0x10;
    report[2] = 0x60;
    report[3] = 1u8.wrapping_add(channel / 2);
    report[4] = fan_count.clamp(1, 4);
    report
}

fn build_rgb_color_report(channel: u8, red: u8, green: u8, blue: u8, fan_count: u8) -> [u8; 353] {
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

fn build_rgb_commit_report(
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

fn build_global_rgb_commit_report() -> [u8; 65] {
    let mut report = [0u8; 65];
    report[0] = 0xE0;
    report[1] = 0x60;
    report[2] = 0x00;
    report[3] = 0x01;
    report
}

const fn normalize_effect_speed(speed: u8) -> u8 {
    match speed {
        0 => 0x02,
        1 => 0x01,
        2 => 0x00,
        3 => 0xFE,
        _ => speed,
    }
}

const fn map_brightness(percent: i32) -> u8 {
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

fn parse_rpm_input_report(input: &[u8]) -> Result<[i32; 4], HidError> {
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

unsafe fn send_feature_report(handle: HANDLE, report: &[u8]) -> Result<(), HidError> {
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

unsafe fn write_fan_speed(handle: HANDLE, channel: u8, percent: i32) -> Result<(), HidError> {
    send_feature_report(handle, &build_fan_mode_report(channel, false))?;
    sleep(Duration::from_millis(35));
    send_feature_report(handle, &build_fan_speed_report(channel, percent))?;
    sleep(Duration::from_millis(70));
    Ok(())
}

#[derive(Clone, Copy)]
struct RgbEffectParams {
    mode: u8,
    speed: u8,
    direction: u8,
    red: u8,
    green: u8,
    blue: u8,
    brightness: u8,
}

unsafe fn write_rgb_effect(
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

unsafe fn read_fan_rpms_on_handle(handle: HANDLE) -> Result<[i32; 4], HidError> {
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

unsafe fn with_controller_retry<T, F>(mut action: F) -> Result<T, HidError>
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

unsafe fn write_result(
    result: Result<(), HidError>,
    out_detail_a: *mut u32,
    out_detail_b: *mut u32,
) -> i32 {
    match result {
        Ok(()) => STATUS_OK,
        Err(error) => {
            *out_detail_a = error.detail_a;
            *out_detail_b = error.detail_b;
            error.stage
        }
    }
}

/// Sets all four physical SL-Infinity fan channels to `percent` (clamped to
/// `16..=100`), handling discovery, open, HID feature reports and retries.
///
/// # Safety
/// `out_detail_a` and `out_detail_b` must point to writable `u32` locations.
#[no_mangle]
pub unsafe extern "C" fn spanky_lianli_set_all_fan_speed(
    percent: i32,
    out_detail_a: *mut u32,
    out_detail_b: *mut u32,
) -> i32 {
    if out_detail_a.is_null() || out_detail_b.is_null() {
        return STATUS_INVALID_ARGS;
    }
    *out_detail_a = 0;
    *out_detail_b = 0;
    catch_unwind(AssertUnwindSafe(|| {
        let clamped = percent.clamp(MINIMUM_SAFE_PERCENT, 100);
        let result = with_controller_retry(|handle| {
            for channel in 0..PHYSICAL_FAN_CHANNELS {
                write_fan_speed(handle, channel, clamped)?;
            }
            Ok(())
        });
        write_result(result, out_detail_a, out_detail_b)
    }))
    .unwrap_or(STATUS_INVALID_ARGS)
}

/// Sets one SL-Infinity physical fan channel (`0..=3`) to `percent` (clamped to
/// `16..=100`), handling discovery, open, HID feature reports and retries.
///
/// # Safety
/// `out_detail_a` and `out_detail_b` must point to writable `u32` locations.
#[no_mangle]
pub unsafe extern "C" fn spanky_lianli_set_fan_speed(
    channel: i32,
    percent: i32,
    out_detail_a: *mut u32,
    out_detail_b: *mut u32,
) -> i32 {
    if out_detail_a.is_null()
        || out_detail_b.is_null()
        || !(0..i32::from(PHYSICAL_FAN_CHANNELS)).contains(&channel)
    {
        return STATUS_INVALID_ARGS;
    }
    *out_detail_a = 0;
    *out_detail_b = 0;
    catch_unwind(AssertUnwindSafe(|| {
        let ch = channel as u8;
        let clamped = percent.clamp(MINIMUM_SAFE_PERCENT, 100);
        let result = with_controller_retry(|handle| write_fan_speed(handle, ch, clamped));
        write_result(result, out_detail_a, out_detail_b)
    }))
    .unwrap_or(STATUS_INVALID_ARGS)
}

/// Switches all four physical SL-Infinity fan channels to motherboard PWM mode.
///
/// # Safety
/// `out_detail_a` and `out_detail_b` must point to writable `u32` locations.
#[no_mangle]
pub unsafe extern "C" fn spanky_lianli_set_all_motherboard_pwm(
    out_detail_a: *mut u32,
    out_detail_b: *mut u32,
) -> i32 {
    if out_detail_a.is_null() || out_detail_b.is_null() {
        return STATUS_INVALID_ARGS;
    }
    *out_detail_a = 0;
    *out_detail_b = 0;
    catch_unwind(AssertUnwindSafe(|| {
        let result = with_controller_retry(|handle| {
            for channel in 0..PHYSICAL_FAN_CHANNELS {
                send_feature_report(handle, &build_fan_mode_report(channel, true))?;
                sleep(Duration::from_millis(120));
            }
            Ok(())
        });
        write_result(result, out_detail_a, out_detail_b)
    }))
    .unwrap_or(STATUS_INVALID_ARGS)
}

/// Enables or disables motherboard ARGB sync (`enabled != 0`) on the SL-Infinity hub.
///
/// # Safety
/// `out_detail_a` and `out_detail_b` must point to writable `u32` locations.
#[no_mangle]
pub unsafe extern "C" fn spanky_lianli_set_argb_sync(
    enabled: u8,
    out_detail_a: *mut u32,
    out_detail_b: *mut u32,
) -> i32 {
    if out_detail_a.is_null() || out_detail_b.is_null() {
        return STATUS_INVALID_ARGS;
    }
    *out_detail_a = 0;
    *out_detail_b = 0;
    catch_unwind(AssertUnwindSafe(|| {
        let report = build_argb_sync_report(enabled != 0);
        let result = with_controller_retry(|handle| send_feature_report(handle, &report));
        write_result(result, out_detail_a, out_detail_b)
    }))
    .unwrap_or(STATUS_INVALID_ARGS)
}

/// Applies an RGB lighting effect across all eight SL-Infinity RGB channels and
/// sends the global RGB commit report.
///
/// # Safety
/// `out_detail_a` and `out_detail_b` must point to writable `u32` locations.
#[no_mangle]
pub unsafe extern "C" fn spanky_lianli_set_all_effect(
    mode: u8,
    speed: u8,
    direction: u8,
    red: u8,
    green: u8,
    blue: u8,
    brightness_percent: i32,
    out_detail_a: *mut u32,
    out_detail_b: *mut u32,
) -> i32 {
    if out_detail_a.is_null() || out_detail_b.is_null() {
        return STATUS_INVALID_ARGS;
    }
    *out_detail_a = 0;
    *out_detail_b = 0;
    catch_unwind(AssertUnwindSafe(|| {
        let params = RgbEffectParams {
            mode,
            speed,
            direction,
            red,
            green,
            blue,
            brightness: map_brightness(brightness_percent),
        };
        let global_commit = build_global_rgb_commit_report();
        let result = with_controller_retry(|handle| {
            for channel in 0..RGB_CHANNELS {
                write_rgb_effect(handle, channel, params)?;
            }
            send_feature_report(handle, &global_commit)?;
            sleep(Duration::from_millis(20));
            Ok(())
        });
        write_result(result, out_detail_a, out_detail_b)
    }))
    .unwrap_or(STATUS_INVALID_ARGS)
}

/// Reads all four SL-Infinity tachometer channels including controller discovery,
/// open and retry logic so callers need no Win32 handle P/Invoke at all.
///
/// # Safety
/// `out_rpms` must point to four writable `i32` slots; `out_detail_a` and
/// `out_detail_b` must point to writable `u32` locations.
#[no_mangle]
pub unsafe extern "C" fn spanky_lianli_read_fan_rpms_retry(
    out_rpms: *mut i32,
    out_detail_a: *mut u32,
    out_detail_b: *mut u32,
) -> i32 {
    if out_rpms.is_null() || out_detail_a.is_null() || out_detail_b.is_null() {
        return STATUS_INVALID_ARGS;
    }
    *out_detail_a = 0;
    *out_detail_b = 0;
    catch_unwind(AssertUnwindSafe(|| {
        match with_controller_retry(|handle| read_fan_rpms_on_handle(handle)) {
            Ok(rpms) => {
                for (index, value) in rpms.iter().enumerate() {
                    *out_rpms.add(index) = *value;
                }
                STATUS_OK
            }
            Err(error) => {
                *out_detail_a = error.detail_a;
                *out_detail_b = error.detail_b;
                error.stage
            }
        }
    }))
    .unwrap_or(STATUS_INVALID_ARGS)
}

#[cfg(test)]
mod tests {
    use super::*;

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
}
