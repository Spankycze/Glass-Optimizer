//! Native version, machine identity and power status.

use super::read_registry_string;
use windows::Win32::Foundation::ERROR_SUCCESS;
use windows::Win32::System::Registry::HKEY;
use windows::Win32::System::Registry::KEY_READ;
use windows::Win32::System::Registry::RegCloseKey;
use windows::core::PCWSTR;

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
    use windows::Win32::System::Registry::{HKEY_LOCAL_MACHINE, RegOpenKeyExW};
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
