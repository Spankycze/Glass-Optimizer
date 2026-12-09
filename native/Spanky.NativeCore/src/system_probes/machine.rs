//! System identity, ABI version, session policy, last input, power, system times
//! and local printer usage.

use windows::core::PCWSTR;
use windows::Win32::Foundation::ERROR_SUCCESS;
use windows::Win32::Graphics::Printing::{EnumPrintersW, PRINTER_ENUM_LOCAL, PRINTER_INFO_2W};
use windows::Win32::System::Registry::{RegCloseKey, HKEY, KEY_READ};
use windows::Win32::UI::Input::KeyboardAndMouse::{GetLastInputInfo, LASTINPUTINFO};

use super::read_registry_string;
use crate::event_log;

#[no_mangle]
pub extern "C" fn spanky_native_version() -> u32 {
    0x000D9300
}

/// Reads the read-only Windows and CPU identity values used by the overview.
/// The output is one UTF-8, tab-delimited line with five fields:
/// ProductName, CurrentBuildNumber, DisplayVersion, UBR and ProcessorNameString.
///
/// # Safety
/// `output` must point to a writable byte buffer of `capacity` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_system_identity_utf8(output: *mut u8, capacity: u32) -> i32 {
    if capacity == 0 && !output.is_null() {
        return 0;
    }
    use windows::Win32::System::Registry::{RegOpenKeyExW, HKEY_LOCAL_MACHINE};
    let read_string = |path: &str, name: &str| -> Option<String> {
        let allow_dword = name == "UBR";
        let path: Vec<u16> = path.encode_utf16().chain(std::iter::once(0)).collect();
        let name: Vec<u16> = name.encode_utf16().chain(std::iter::once(0)).collect();
        let mut key = HKEY::default();
        if RegOpenKeyExW(
            HKEY_LOCAL_MACHINE,
            PCWSTR(path.as_ptr()),
            Some(0),
            KEY_READ,
            &mut key,
        ) != ERROR_SUCCESS
        {
            return None;
        }
        let value = read_registry_string(key, PCWSTR(name.as_ptr()), allow_dword);
        let _ = RegCloseKey(key);
        value
    };
    let windows_path = "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion";
    let product = read_string(windows_path, "ProductName");
    let build = read_string(windows_path, "CurrentBuildNumber");
    let display = read_string(windows_path, "DisplayVersion");
    let ubr = read_string(windows_path, "UBR");
    let cpu = read_string(
        "HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0",
        "ProcessorNameString",
    );
    let fields = match (product, build, display, ubr, cpu) {
        (Some(product), Some(build), Some(display), Some(ubr), Some(cpu)) => {
            [product, build, display, ubr, cpu]
        }
        _ => return 0,
    };
    if fields.iter().any(|field| {
        field.is_empty() || field.contains(['\0', '\t', '\r', '\n']) || field.len() > 4096
    }) {
        return 0;
    }
    let text = fields.join("\t");
    let encoded = text.as_bytes();
    if output.is_null() || encoded.len() + 1 > capacity as usize {
        return -(encoded.len() as i32 + 1);
    }
    std::ptr::copy_nonoverlapping(encoded.as_ptr(), output, encoded.len());
    *output.add(encoded.len()) = 0;
    encoded.len() as i32
}

/// Reads the last user-input tick without changing input or system state.
/// Returns 1 only when Windows supplied a non-zero tick.
///
/// # Safety
/// `tick` must point to writable, aligned u32 storage.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_read_last_input_tick(tick: *mut u32) -> i32 {
    if tick.is_null() {
        return 0;
    }
    let mut info = LASTINPUTINFO {
        cbSize: std::mem::size_of::<LASTINPUTINFO>() as u32,
        dwTime: 0,
    };
    if !GetLastInputInfo(&mut info).as_bool() || info.dwTime == 0 {
        return 0;
    }
    *tick = info.dwTime;
    1
}

/// Mirrors the RuntimeHost session policy without touching Windows state.
#[no_mangle]
pub extern "C" fn spanky_runtime_host_should_run_in_session(
    session_id: i32,
    _watchdog: i32,
    _watchdog_loop: i32,
    hardware_bridge: i32,
) -> i32 {
    if hardware_bridge != 0 || session_id != 0 {
        1
    } else {
        0
    }
}

#[no_mangle]
/// Reads the system battery flag without changing power settings.
///
/// # Safety
/// `battery_flag` must be null or point to writable, properly aligned storage
/// for one `u8` for the duration of the call.
pub unsafe extern "C" fn spanky_try_read_system_power_status(battery_flag: *mut u8) -> i32 {
    use windows::Win32::System::Power::{GetSystemPowerStatus, SYSTEM_POWER_STATUS};

    if battery_flag.is_null() {
        return 0;
    }
    let mut status = SYSTEM_POWER_STATUS::default();
    if GetSystemPowerStatus(&mut status).is_err() {
        return 0;
    }
    *battery_flag = status.BatteryFlag;
    1
}

#[no_mangle]
pub(super) unsafe extern "C" fn spanky_try_read_system_times(
    idle: *mut u64,
    kernel: *mut u64,
    user: *mut u64,
) -> i32 {
    use windows::Win32::Foundation::FILETIME;
    use windows::Win32::System::Threading::GetSystemTimes;

    if idle.is_null() || kernel.is_null() || user.is_null() {
        return 0;
    }
    let mut idle_time = FILETIME::default();
    let mut kernel_time = FILETIME::default();
    let mut user_time = FILETIME::default();
    if GetSystemTimes(
        Some(&mut idle_time),
        Some(&mut kernel_time),
        Some(&mut user_time),
    )
    .is_err()
    {
        return 0;
    }
    // Reassemble the FILETIMEs without scaling their 100-nanosecond units.
    let ticks =
        |time: FILETIME| (u64::from(time.dwHighDateTime) << 32) | u64::from(time.dwLowDateTime);
    *idle = ticks(idle_time);
    *kernel = ticks(kernel_time);
    *user = ticks(user_time);
    1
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
