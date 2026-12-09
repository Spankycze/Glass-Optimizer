//! Switches one allowlisted Intel USB Bluetooth device node on or off.

use windows::core::PCWSTR;
use windows::Win32::Devices::DeviceAndDriverInstallation::{
    CM_Disable_DevNode, CM_Enable_DevNode, SetupDiDestroyDeviceInfoList, SetupDiEnumDeviceInfo,
    SetupDiGetClassDevsW, SetupDiGetDeviceInstanceIdW, DIGCF_ALLCLASSES, DIGCF_PRESENT,
    SPDRP_CLASS, SPDRP_MFG, SP_DEVINFO_DATA,
};

use super::property_into;

/// Changes only an explicitly allowlisted Intel USB Bluetooth device node.
/// `enable` is 0 to disable and 1 to enable; all other values are rejected.
/// Returns 1 on success and otherwise the Configuration Manager status code.
///
/// # Safety
/// `instance_id` must be a readable, NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_set_intel_bluetooth_device_state(
    instance_id: *const u16,
    enable: u32,
) -> i32 {
    if instance_id.is_null() || enable > 1 {
        return -1;
    }
    let mut length = 0usize;
    while length < 256 && *instance_id.add(length) != 0 {
        length += 1;
    }
    if !(28..256).contains(&length) {
        return -1;
    }
    let id = String::from_utf16_lossy(std::slice::from_raw_parts(instance_id, length));
    if !is_allowed_intel_bluetooth_id(&id) {
        return -1;
    }

    let Ok(set) =
        SetupDiGetClassDevsW(None, PCWSTR::null(), None, DIGCF_PRESENT | DIGCF_ALLCLASSES)
    else {
        return -2;
    };
    let mut found = None;
    let mut index = 0u32;
    let mut buffer = vec![0u16; 1024];
    let mut scratch = Vec::new();
    loop {
        let mut data = SP_DEVINFO_DATA {
            cbSize: std::mem::size_of::<SP_DEVINFO_DATA>() as u32,
            ..Default::default()
        };
        if SetupDiEnumDeviceInfo(set, index, &mut data).is_err() {
            break;
        }
        if SetupDiGetDeviceInstanceIdW(set, &data, Some(&mut buffer), None).is_ok() {
            let end = buffer
                .iter()
                .position(|ch| *ch == 0)
                .unwrap_or(buffer.len());
            let candidate = String::from_utf16_lossy(&buffer[..end]);
            if candidate.eq_ignore_ascii_case(&id)
                && property_into(set, &data, SPDRP_CLASS, &mut scratch)
                    .eq_ignore_ascii_case("Bluetooth")
                && property_into(set, &data, SPDRP_MFG, &mut scratch)
                    .to_ascii_lowercase()
                    .contains("intel")
            {
                if found.is_some() {
                    let _ = SetupDiDestroyDeviceInfoList(set);
                    return -3;
                }
                found = Some(data.DevInst);
            }
        }
        index += 1;
    }
    let _ = SetupDiDestroyDeviceInfoList(set);
    let Some(devinst) = found else {
        return -4;
    };
    let result = if enable == 1 {
        CM_Enable_DevNode(devinst, 0)
    } else {
        CM_Disable_DevNode(devinst, 0)
    };
    if result.0 == 0 {
        1
    } else {
        result.0 as i32
    }
}

pub(super) fn is_allowed_intel_bluetooth_id(id: &str) -> bool {
    const PREFIX: &str = "USB\\VID_8087&PID_";
    if id.len() >= 256
        || !id
            .get(..PREFIX.len())
            .is_some_and(|p| p.eq_ignore_ascii_case(PREFIX))
    {
        return false;
    }
    let Some(pid) = id.get(PREFIX.len()..PREFIX.len() + 4) else {
        return false;
    };
    id.as_bytes().get(PREFIX.len() + 4) == Some(&b'\\')
        && pid.bytes().all(|b| b.is_ascii_hexdigit())
        && !id.chars().any(char::is_control)
        && !id.contains('"')
}
