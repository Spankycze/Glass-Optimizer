//! Compares the present and remembered PnP device sets and removes phantom USB/HID nodes.

use std::collections::HashSet;

use windows::core::PCWSTR;
use windows::Win32::Devices::DeviceAndDriverInstallation::{
    CM_Get_DevNode_Status, CM_Locate_DevNodeW, CM_Uninstall_DevNode, SetupDiDestroyDeviceInfoList,
    SetupDiEnumDeviceInfo, SetupDiGetClassDevsW, SetupDiGetDeviceInstanceIdW,
    CM_DEVNODE_STATUS_FLAGS, CM_LOCATE_DEVNODE_PHANTOM, CM_PROB, DIGCF_ALLCLASSES, DIGCF_PRESENT,
    DN_DEVICE_DISCONNECTED, HDEVINFO, SETUP_DI_GET_CLASS_DEVS_FLAGS, SP_DEVINFO_DATA,
};

use super::class_guid;
use crate::clean_field;

/// Enumerates disconnected USB/HID device instance IDs from SetupAPI.
/// This is read-only inventory data; device removal remains a separate path.
pub(super) unsafe fn enumerate_disconnected_usb_hid() -> Option<String> {
    let Ok(present_set) =
        SetupDiGetClassDevsW(None, PCWSTR::null(), None, DIGCF_PRESENT | DIGCF_ALLCLASSES)
    else {
        return None;
    };
    let mut present_ids = HashSet::with_capacity(256);
    // SetupAPI NUL-terminates a successful instance path, so one buffer serves
    // every node instead of a fresh zeroed allocation per device.
    let mut id = vec![0u16; 1024];
    let mut index = 0u32;
    loop {
        let mut data = SP_DEVINFO_DATA {
            cbSize: std::mem::size_of::<SP_DEVINFO_DATA>() as u32,
            ..Default::default()
        };
        if SetupDiEnumDeviceInfo(present_set, index, &mut data).is_err() {
            break;
        }
        if SetupDiGetDeviceInstanceIdW(present_set, &data, Some(&mut id), None).is_ok() {
            let end = id.iter().position(|&x| x == 0).unwrap_or(id.len());
            present_ids.insert(clean_field(String::from_utf16_lossy(&id[..end])));
        }
        index += 1;
    }
    let _ = SetupDiDestroyDeviceInfoList(present_set);

    let Ok(all_set) = SetupDiGetClassDevsW(None, PCWSTR::null(), None, DIGCF_ALLCLASSES) else {
        return None;
    };
    let mut output = String::with_capacity(8 * 1024);
    let mut all_index = 0u32;
    loop {
        let mut data = SP_DEVINFO_DATA {
            cbSize: std::mem::size_of::<SP_DEVINFO_DATA>() as u32,
            ..Default::default()
        };
        if SetupDiEnumDeviceInfo(all_set, all_index, &mut data).is_err() {
            break;
        }
        if SetupDiGetDeviceInstanceIdW(all_set, &data, Some(&mut id), None).is_ok() {
            let end = id.iter().position(|&x| x == 0).unwrap_or(id.len());
            let instance = clean_field(String::from_utf16_lossy(&id[..end]));
            if (instance.starts_with("USB\\") || instance.starts_with("HID\\"))
                && !present_ids.contains(&instance)
            {
                output.push_str(&instance);
                output.push('\n');
            }
        }
        all_index += 1;
    }
    let _ = SetupDiDestroyDeviceInfoList(all_set);
    Some(output)
}

/// Collects the cleaned instance path of every device node in a SetupAPI set.
unsafe fn collect_instance_paths(set: HDEVINFO, ids: &mut HashSet<String>) {
    let mut buffer = vec![0u16; 1024];
    let mut index = 0u32;
    loop {
        let mut data = SP_DEVINFO_DATA {
            cbSize: std::mem::size_of::<SP_DEVINFO_DATA>() as u32,
            ..Default::default()
        };
        if SetupDiEnumDeviceInfo(set, index, &mut data).is_err() {
            break;
        }
        if SetupDiGetDeviceInstanceIdW(set, &data, Some(&mut buffer), None).is_ok() {
            let end = buffer.iter().position(|&x| x == 0).unwrap_or(buffer.len());
            ids.insert(clean_field(String::from_utf16_lossy(&buffer[..end])));
        }
        index += 1;
    }
}

/// Enumerates the PnP devices the devnode tree still remembers but does not
/// report as present, optionally limited to one SetupAPI class name. That is
/// the read `pnputil /enum-devices /disconnected [/class X]` performs, which
/// costs a process launch plus a second of text parsing on every call.
///
/// `None` means the walk could not be trusted. An empty list is a verdict only
/// when both enumerations completed, because a shorter ghost list would hide
/// devices the caller is about to remove.
pub(super) unsafe fn disconnected_devices(class: Option<&str>) -> Option<String> {
    let guid = match class {
        Some(name) => Some(class_guid(name)?),
        None => None,
    };
    // A class GUID must not be combined with DIGCF_ALLCLASSES, and the walk
    // deliberately omits DIGCF_DEVICE_INTERFACE so it yields devnodes rather
    // than the interfaces of a devnode.
    let (class_ptr, present_flags, all_flags) = match &guid {
        Some(found) => (
            Some(found as *const windows::core::GUID),
            DIGCF_PRESENT,
            SETUP_DI_GET_CLASS_DEVS_FLAGS(0),
        ),
        None => (None, DIGCF_PRESENT | DIGCF_ALLCLASSES, DIGCF_ALLCLASSES),
    };
    let Ok(present_set) = SetupDiGetClassDevsW(class_ptr, PCWSTR::null(), None, present_flags)
    else {
        return None;
    };
    let mut present_ids = HashSet::with_capacity(256);
    collect_instance_paths(present_set, &mut present_ids);
    let _ = SetupDiDestroyDeviceInfoList(present_set);

    let Ok(all_set) = SetupDiGetClassDevsW(class_ptr, PCWSTR::null(), None, all_flags) else {
        return None;
    };
    let mut output = String::with_capacity(8 * 1024);
    let mut buffer = vec![0u16; 1024];
    let mut index = 0u32;
    loop {
        let mut data = SP_DEVINFO_DATA {
            cbSize: std::mem::size_of::<SP_DEVINFO_DATA>() as u32,
            ..Default::default()
        };
        if SetupDiEnumDeviceInfo(all_set, index, &mut data).is_err() {
            break;
        }
        if SetupDiGetDeviceInstanceIdW(all_set, &data, Some(&mut buffer), None).is_ok() {
            let end = buffer.iter().position(|&x| x == 0).unwrap_or(buffer.len());
            let instance = clean_field(String::from_utf16_lossy(&buffer[..end]));
            if !present_ids.contains(&instance) {
                output.push_str(&instance);
                output.push('\n');
            }
        }
        index += 1;
    }
    let _ = SetupDiDestroyDeviceInfoList(all_set);
    Some(output)
}

/// Removes an explicitly identified disconnected USB/HID phantom devnode.
/// Returns 1 on success, 0 if the devnode is not a disconnected USB/HID node,
/// or the Configuration Manager status code on failure.
///
/// # Safety
/// `instance_id` must point to a readable NUL-terminated UTF-16 string of at
/// most 255 code units.
#[no_mangle]
pub unsafe extern "C" fn spanky_remove_disconnected_usb_hid_device(instance_id: *const u16) -> i32 {
    if instance_id.is_null() {
        return -1;
    }
    let mut length = 0usize;
    while length < 256 && *instance_id.add(length) != 0 {
        length += 1;
    }
    if !(5..256).contains(&length) {
        return -1;
    }
    let id = String::from_utf16_lossy(std::slice::from_raw_parts(instance_id, length));
    let upper = id.to_ascii_uppercase();
    if !(upper.starts_with("USB\\") || upper.starts_with("HID\\"))
        || id.chars().any(|ch| ch.is_control() || ch == '"')
    {
        return -1;
    }
    let Some(current_disconnected) = enumerate_disconnected_usb_hid() else {
        return -1;
    };
    if !current_disconnected
        .lines()
        .any(|candidate| candidate.eq_ignore_ascii_case(&id))
    {
        return 0;
    }
    let wide: Vec<u16> = id.encode_utf16().chain(std::iter::once(0)).collect();
    let mut devinst = 0u32;
    let located = CM_Locate_DevNodeW(
        &mut devinst,
        PCWSTR(wide.as_ptr()),
        CM_LOCATE_DEVNODE_PHANTOM,
    );
    if located.0 != 0 {
        return located.0 as i32;
    }
    let mut status = CM_DEVNODE_STATUS_FLAGS::default();
    let mut problem = CM_PROB::default();
    let status_result = CM_Get_DevNode_Status(&mut status, &mut problem, devinst, 0);
    if status_result.0 != 0 {
        return status_result.0 as i32;
    }
    if !status.contains(DN_DEVICE_DISCONNECTED) {
        return 0;
    }
    let removed = CM_Uninstall_DevNode(devinst, 0);
    if removed.0 == 0 {
        1
    } else {
        removed.0 as i32
    }
}
