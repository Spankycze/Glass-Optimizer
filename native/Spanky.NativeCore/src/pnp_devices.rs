use std::collections::HashSet;

use windows::core::PCWSTR;
use windows::Win32::Devices::DeviceAndDriverInstallation::{
    CM_Disable_DevNode, CM_Enable_DevNode, CM_Get_DevNode_Status, CM_Locate_DevNodeW,
    CM_Uninstall_DevNode, SetupDiClassGuidsFromNameW, SetupDiDestroyDeviceInfoList,
    SetupDiEnumDeviceInfo, SetupDiGetClassDevsW, SetupDiGetDeviceInstanceIdW,
    SetupDiGetDeviceRegistryPropertyW, SetupDiOpenDevRegKey, CM_DEVNODE_STATUS_FLAGS,
    CM_LOCATE_DEVNODE_PHANTOM, CM_PROB, DIGCF_ALLCLASSES, DIGCF_PRESENT, DN_DEVICE_DISCONNECTED,
    HDEVINFO, SETUP_DI_GET_CLASS_DEVS_FLAGS, SETUP_DI_REGISTRY_PROPERTY, SPDRP_CLASS,
    SPDRP_DEVICEDESC, SPDRP_FRIENDLYNAME, SPDRP_MFG, SP_DEVINFO_DATA,
};
use windows::Win32::Foundation::{ERROR_NO_MORE_ITEMS, ERROR_SUCCESS};
use windows::Win32::System::Registry::{
    RegCloseKey, RegQueryValueExW, HKEY, KEY_READ, REG_BINARY, REG_EXPAND_SZ, REG_SZ,
    REG_VALUE_TYPE,
};

use crate::{clean_field, grouping, usb_power};

mod bluetooth;
mod disconnected;
mod exports;
mod health;
mod inventory;
/// The instance ids of every present device, cleaned so a one-cell row can carry
/// them. This is a read of the device tree; nothing is changed.
pub(crate) fn present_device_ids() -> Option<HashSet<String>> {
    let set = unsafe {
        SetupDiGetClassDevsW(None, PCWSTR::null(), None, DIGCF_PRESENT | DIGCF_ALLCLASSES)
    }
    .ok()?;
    let ids = unsafe { instance_ids(set) };
    let _ = unsafe { SetupDiDestroyDeviceInfoList(set) };
    Some(ids)
}

/// The ids one enumeration reports. SetupAPI NUL-terminates a successful
/// instance path, so one buffer serves every node instead of a fresh zeroed
/// allocation per device.
pub(crate) unsafe fn instance_ids(set: HDEVINFO) -> HashSet<String> {
    let mut ids = HashSet::with_capacity(256);
    let mut id = vec![0u16; 1024];
    let mut index = 0u32;
    loop {
        let mut data = SP_DEVINFO_DATA {
            cbSize: std::mem::size_of::<SP_DEVINFO_DATA>() as u32,
            ..Default::default()
        };
        if SetupDiEnumDeviceInfo(set, index, &mut data).is_err() {
            break;
        }
        if SetupDiGetDeviceInstanceIdW(set, &data, Some(&mut id), None).is_ok() {
            ids.insert(instance_id_text(&id));
        }
        index += 1;
    }
    ids
}

/// The id the API just wrote, without the characters a one-cell row cannot carry.
pub(crate) fn instance_id_text(buffer: &[u16]) -> String {
    let end = buffer
        .iter()
        .position(|&unit| unit == 0)
        .unwrap_or(buffer.len());
    clean_field(String::from_utf16_lossy(&buffer[..end]))
}

mod present;
#[cfg(test)]
mod tests;

pub(crate) use health::read_pnp_health_counts;
