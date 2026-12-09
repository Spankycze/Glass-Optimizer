//! Fan RPM, NVML GPU readings and local printer usage probes.

use crate::event_log;
use crate::nvml;
use std::ffi::c_void;
use std::ptr::null_mut;
use windows::Win32::Devices::HumanInterfaceDevice::HIDP_CAPS;
use windows::Win32::Devices::HumanInterfaceDevice::HidD_FreePreparsedData;
use windows::Win32::Devices::HumanInterfaceDevice::HidD_GetInputReport;
use windows::Win32::Devices::HumanInterfaceDevice::HidD_GetPreparsedData;
use windows::Win32::Devices::HumanInterfaceDevice::HidD_SetFeature;
use windows::Win32::Devices::HumanInterfaceDevice::HidP_GetCaps;
use windows::Win32::Devices::HumanInterfaceDevice::PHIDP_PREPARSED_DATA;
use windows::Win32::Foundation::GetLastError;
use windows::Win32::Foundation::HANDLE;
use windows::Win32::Graphics::Printing::EnumPrintersW;
use windows::Win32::Graphics::Printing::PRINTER_ENUM_LOCAL;
use windows::Win32::Graphics::Printing::PRINTER_INFO_2W;
use windows::core::PCWSTR;

// Stages 2..=7 are the transaction's own refusal reasons, so the caller can
// pick the error text it would have produced itself. 1 is the only success.
const LIANLI_STAGE_NO_INPUT_REPORT: i32 = 2;

const LIANLI_STAGE_NO_FEATURE_REPORT: i32 = 3;

const LIANLI_STAGE_FEATURE_SEND_FAILED: i32 = 4;

const LIANLI_STAGE_INPUT_REPORT_FAILED: i32 = 5;

const LIANLI_STAGE_SHORT_REPORT: i32 = 6;

const LIANLI_STAGE_INVALID_VALUE: i32 = 7;

/// One SL-Infinity tachometer transaction on a handle the caller already owns:
/// the `E0 50` feature-report query, the driver's 20 ms window and the input
/// report carrying four big-endian RPM words. Nothing here changes fan speed,
/// colour or mode. `out_detail_a`/`out_detail_b` explain a refusal; `-1` only
/// reports unusable arguments, never a device answer, so the caller keeps its
/// own implementation for that case.
///
/// # Safety
/// `handle` must be a valid HID device handle kept open by the caller for the
/// duration of the call, and `out_rpms` must point to four writable `u32`s.
#[no_mangle]
pub unsafe extern "C" fn spanky_lianli_read_fan_rpms(
    handle: isize,
    out_rpms: *mut u32,
    out_detail_a: *mut u32,
    out_detail_b: *mut u32,
) -> i32 {
    if handle == 0
        || handle == -1
        || out_rpms.is_null()
        || out_detail_a.is_null()
        || out_detail_b.is_null()
    {
        return -1;
    }
    let handle = HANDLE(handle as *mut c_void);
    *out_detail_a = 0;
    *out_detail_b = 0;

    let mut preparsed = PHIDP_PREPARSED_DATA(null_mut::<c_void>() as isize);
    let caps = if HidD_GetPreparsedData(handle, &mut preparsed) {
        let mut value = HIDP_CAPS::default();
        let ok = HidP_GetCaps(preparsed, &mut value).is_ok();
        HidD_FreePreparsedData(preparsed);
        ok.then_some(value)
    } else {
        None
    };
    let Some(caps) = caps.filter(|c| c.InputReportByteLength > 0) else {
        return LIANLI_STAGE_NO_INPUT_REPORT;
    };
    if caps.FeatureReportByteLength == 0 {
        return LIANLI_STAGE_NO_FEATURE_REPORT;
    }

    // The query is padded or truncated to the transport size exactly like the
    // managed writer, so the driver sees an identical report length.
    let mut query = [0u8; 65];
    query[0] = 0xE0;
    query[1] = 0x50;
    let mut wire = vec![0u8; caps.FeatureReportByteLength as usize];
    let copied = wire.len().min(query.len());
    wire[..copied].copy_from_slice(&query[..copied]);
    if !HidD_SetFeature(handle, wire.as_ptr().cast(), wire.len() as u32) {
        *out_detail_a = GetLastError().0;
        *out_detail_b = wire.len() as u32;
        return LIANLI_STAGE_FEATURE_SEND_FAILED;
    }

    std::thread::sleep(std::time::Duration::from_millis(20));

    let mut input = vec![0u8; caps.InputReportByteLength as usize];
    input[0] = 0xE0;
    if !HidD_GetInputReport(handle, input.as_mut_ptr().cast(), input.len() as u32) {
        *out_detail_a = GetLastError().0;
        return LIANLI_STAGE_INPUT_REPORT_FAILED;
    }

    let payload_offset = usize::from(input.len() >= 9);
    if input.len() - payload_offset < 8 {
        *out_detail_a = input.len() as u32;
        return LIANLI_STAGE_SHORT_REPORT;
    }
    for channel in 0..4 {
        let offset = payload_offset + channel * 2;
        let value = (u32::from(input[offset]) << 8) | u32::from(input[offset + 1]);
        if value > 6000 {
            *out_detail_a = value;
            *out_detail_b = channel as u32 + 1;
            return LIANLI_STAGE_INVALID_VALUE;
        }
        *out_rpms.add(channel) = value;
    }
    1
}

/// GPU utilisation percentage from the optionally installed NVIDIA driver.
/// `1` carries a value in 0..=100, `0` honestly means "no reading" and the
/// caller keeps its PDH fallback; the probe cooldown and stale-handle recovery
/// are owned by `nvml`, not by the caller.
///
/// # Safety
/// `out_gpu` must be null or point to one writable `u32`.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_nvml_utilization(out_gpu: *mut u32) -> i32 {
    if out_gpu.is_null() {
        return -1;
    }
    match nvml::read_utilization() {
        Some(value) => {
            *out_gpu = value;
            1
        }
        None => 0,
    }
}

/// GPU core temperature in Celsius from the same optional provider. See
/// [`spanky_read_nvml_utilization`] for the return codes and safety contract.
///
/// # Safety
/// `out_celsius` must be null or point to one writable `u32`.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_nvml_temperature(out_celsius: *mut u32) -> i32 {
    if out_celsius.is_null() {
        return -1;
    }
    match nvml::read_temperature() {
        Some(value) => {
            *out_celsius = value;
            1
        }
        None => 0,
    }
}

/// Releases the optional NVIDIA provider on shutdown so the driver DLL is no
/// longer held by this process.
#[no_mangle]
pub extern "C" fn spanky_shutdown_nvml() {
    nvml::shutdown();
}

/// Reads local printer queues and their current job counts without changing
/// spooler state. Returns 1 only when both output values are valid.
///
/// # Safety
/// `local_queues` and `pending_jobs` must point to writable, aligned `i32`
/// storage for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_read_local_printer_usage(
    local_queues: *mut i32,
    pending_jobs: *mut i32,
) -> i32 {
    if local_queues.is_null() || pending_jobs.is_null() {
        return 0;
    }
    const MAX_BYTES: u32 = 4 * 1024 * 1024;
    // EnumPrintersW reports the sizing request as ERROR_INSUFFICIENT_BUFFER,
    // and the binding hands it back in the 0x8007xxxx form.
    const ERROR_INSUFFICIENT_BUFFER: u32 = 122;
    let mut needed = 0u32;
    let mut returned = 0u32;
    let first = EnumPrintersW(
        PRINTER_ENUM_LOCAL,
        PCWSTR::null(),
        2,
        None,
        &mut needed,
        &mut returned,
    );
    if first.is_ok() && needed == 0 {
        *local_queues = 0;
        *pending_jobs = 0;
        return 1;
    }
    if first.is_ok()
        || first
            .as_ref()
            .err()
            .is_none_or(|error| event_log::win32_code(error) != ERROR_INSUFFICIENT_BUFFER)
        || needed == 0
        || needed > MAX_BYTES
    {
        return 0;
    }
    let stride = std::mem::size_of::<PRINTER_INFO_2W>();
    let capacity = (needed as usize).div_ceil(stride);
    let mut records = vec![PRINTER_INFO_2W::default(); capacity];
    let bytes =
        std::slice::from_raw_parts_mut(records.as_mut_ptr().cast::<u8>(), records.len() * stride);
    needed = 0;
    returned = 0;
    if EnumPrintersW(
        PRINTER_ENUM_LOCAL,
        PCWSTR::null(),
        2,
        Some(bytes),
        &mut needed,
        &mut returned,
    )
    .is_err()
        || returned as usize > records.len()
        || returned > i32::MAX as u32
    {
        return 0;
    }
    let mut jobs = 0i64;
    for record in &records[..returned as usize] {
        jobs = jobs.saturating_add(record.cJobs as i64);
        if jobs > i32::MAX as i64 {
            return 0;
        }
    }
    *local_queues = returned as i32;
    *pending_jobs = jobs as i32;
    1
}
