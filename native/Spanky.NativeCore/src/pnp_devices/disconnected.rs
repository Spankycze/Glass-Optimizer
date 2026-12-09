use super::inventory::*;
use super::*;

/// Enumerates disconnected USB/HID device instance IDs from SetupAPI.
/// This is read-only inventory data; device removal remains a separate path.
pub(crate) unsafe fn enumerate_disconnected_usb_hid() -> Option<String> {
    let present_ids = present_device_ids()?;
    // The all-classes walk below reads into the same buffer.
    let mut id = vec![0u16; 1024];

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
            let instance = instance_id_text(&id);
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
pub(crate) unsafe fn disconnected_devices(class: Option<&str>) -> Option<String> {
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
