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

/// Reads one SetupAPI property into the caller's scratch buffer. An enumeration
/// asks for several properties per device, and a fresh buffer for each one made
/// allocation, not the syscalls, the dominant cost.
unsafe fn property_into(
    set: HDEVINFO,
    data: &SP_DEVINFO_DATA,
    property: SETUP_DI_REGISTRY_PROPERTY,
    buffer: &mut Vec<u16>,
) -> String {
    if buffer.is_empty() {
        buffer.resize(2048, 0);
    }
    // Keep the byte buffer aligned for UTF-16 returned by SetupAPI.
    let mut required = 0u32;
    let bytes = std::slice::from_raw_parts_mut(
        buffer.as_mut_ptr().cast::<u8>(),
        std::mem::size_of_val(buffer.as_slice()),
    );
    if SetupDiGetDeviceRegistryPropertyW(
        set,
        data,
        property,
        None,
        Some(bytes),
        Some(&mut required),
    )
    .is_err()
    {
        return String::new();
    }
    let units = (required as usize / 2).min(buffer.len());
    let slice = &buffer[..units];
    let end = slice.iter().position(|&x| x == 0).unwrap_or(slice.len());
    clean_field(String::from_utf16_lossy(&slice[..end]))
}

#[derive(Clone, Copy, PartialEq, Eq)]
enum PresentDeviceFilter {
    All,
    UsbHidCandidates,
}

// .NET OrdinalIgnoreCase has no non-ASCII-to-ASCII folds for these letters.
fn ascii_prefix_may_match(text: &str, prefix: &str) -> bool {
    text.get(..prefix.len())
        .is_some_and(|value| value.eq_ignore_ascii_case(prefix))
}

fn ascii_contains_may_match(text: &str, needle: &str) -> bool {
    text.as_bytes()
        .windows(needle.len())
        .any(|value| value.eq_ignore_ascii_case(needle.as_bytes()))
}

fn is_usb_hid_candidate(instance: &str, class: &str, name: &str) -> bool {
    ascii_prefix_may_match(instance, "USB\\")
        || ascii_prefix_may_match(instance, "HID\\")
        || class.eq_ignore_ascii_case("USB")
        || class.eq_ignore_ascii_case("HIDClass")
        || class.eq_ignore_ascii_case("Keyboard")
        || class.eq_ignore_ascii_case("Mouse")
        || ascii_contains_may_match(name, "USB")
        || ascii_contains_may_match(name, "HID")
}

unsafe fn enumerate_devices(filter: PresentDeviceFilter) -> Option<String> {
    use std::fmt::Write;
    let Ok(set) =
        SetupDiGetClassDevsW(None, PCWSTR::null(), None, DIGCF_PRESENT | DIGCF_ALLCLASSES)
    else {
        return None;
    };
    let mut output = String::with_capacity(32 * 1024);
    let mut id = vec![0u16; 1024];
    let mut scratch = Vec::new();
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
            let end = id.iter().position(|&x| x == 0).unwrap_or(id.len());
            let instance = clean_field(String::from_utf16_lossy(&id[..end]));
            let class_name = property_into(set, &data, SPDRP_CLASS, &mut scratch);
            let mut friendly = property_into(set, &data, SPDRP_FRIENDLYNAME, &mut scratch);
            if friendly.is_empty() {
                friendly = property_into(set, &data, SPDRP_DEVICEDESC, &mut scratch);
            }
            if filter == PresentDeviceFilter::UsbHidCandidates
                && !is_usb_hid_candidate(&instance, &class_name, &friendly)
            {
                index += 1;
                continue;
            }
            let manufacturer = property_into(set, &data, SPDRP_MFG, &mut scratch);
            let mut native_status = CM_DEVNODE_STATUS_FLAGS(0);
            let mut native_problem = CM_PROB(0);
            let problem_code = if CM_Get_DevNode_Status(
                &mut native_status,
                &mut native_problem,
                data.DevInst,
                0,
            )
            .0 == 0
            {
                native_problem.0 as i32
            } else {
                -1
            };
            let _ = writeln!(
                output,
                "{instance}\t{class_name}\t{friendly}\t{}\t{problem_code}",
                if manufacturer.is_empty() {
                    "Unknown"
                } else {
                    &manufacturer
                }
            );
        }
        index += 1;
    }
    let _ = SetupDiDestroyDeviceInfoList(set);
    Some(output)
}

/// Reads one driver-key string. The values are short, so one call with the
/// caller's scratch buffer answers them; only an oversized value pays for the
/// sizing round trip.
unsafe fn driver_registry_string(key: HKEY, name: PCWSTR, scratch: &mut Vec<u8>) -> String {
    if scratch.is_empty() {
        scratch.resize(1024, 0);
    }
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = scratch.len() as u32;
    if RegQueryValueExW(
        key,
        name,
        None,
        Some(&mut kind),
        Some(scratch.as_mut_ptr()),
        Some(&mut bytes),
    ) != ERROR_SUCCESS
    {
        let mut needed = 0u32;
        if RegQueryValueExW(key, name, None, Some(&mut kind), None, Some(&mut needed))
            != ERROR_SUCCESS
            || !(2..=64 * 1024).contains(&needed)
            || !needed.is_multiple_of(2)
        {
            return String::new();
        }
        scratch.resize(needed as usize, 0);
        bytes = needed;
        if RegQueryValueExW(
            key,
            name,
            None,
            Some(&mut kind),
            Some(scratch.as_mut_ptr()),
            Some(&mut bytes),
        ) != ERROR_SUCCESS
        {
            return String::new();
        }
    }
    if kind != REG_SZ && kind != REG_EXPAND_SZ {
        return String::new();
    }
    // A value written by a provider without the terminating NUL stays readable;
    // an odd count would split a UTF-16 unit.
    let taken = (bytes as usize).min(scratch.len());
    if taken < 2 || !taken.is_multiple_of(2) {
        return String::new();
    }
    let units: Vec<u16> = scratch[..taken]
        .as_chunks::<2>()
        .0
        .iter()
        .map(|&pair| u16::from_le_bytes(pair))
        .take_while(|&unit| unit != 0)
        .collect();
    clean_field(String::from_utf16_lossy(&units))
}

unsafe fn driver_registry_filetime(key: HKEY) -> u64 {
    let name = windows::core::w!("DriverDateData");
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = 8u32;
    let mut data = [0u8; 8];
    if RegQueryValueExW(
        key,
        name,
        None,
        Some(&mut kind),
        Some(data.as_mut_ptr()),
        Some(&mut bytes),
    ) != ERROR_SUCCESS
        || kind != REG_BINARY
        || bytes != 8
    {
        return 0;
    }
    u64::from_le_bytes(data)
}

/// Resolves a SetupAPI class name such as `Display` to its class GUID.
unsafe fn class_guid(name: &str) -> Option<windows::core::GUID> {
    const NAME_LIMIT: usize = 64;
    let mut wide = [0u16; NAME_LIMIT];
    let mut end = 0usize;
    for (index, unit) in name.encode_utf16().take(NAME_LIMIT - 1).enumerate() {
        wide[index] = unit;
        end = index + 1;
    }
    if end == 0 {
        return None;
    }
    wide[end] = 0;
    let mut list = [windows::core::GUID::zeroed(); 1];
    let mut required = 0u32;
    if SetupDiClassGuidsFromNameW(PCWSTR(wide.as_ptr()), &mut list, &mut required).is_err() {
        return None;
    }
    // An unknown class name succeeds with no entries and leaves the zero GUID
    // behind; that is a bad class, not a class with no devices.
    if required == 0 || list[0] == windows::core::GUID::zeroed() {
        return None;
    }
    Some(list[0])
}

unsafe fn enumerate_driver_inventory(cancel: *const i32) -> Option<String> {
    driver_inventory(None, cancel)
}

/// Enumerates present PnP devices and their read-only SetupAPI driver-key
/// metadata. Records are: id, class, name, manufacturer, provider, version,
/// filetime, INF, signed flag, problem code and UI group. `Some(class)` restricts
/// the walk to that class, which is the difference between reading one GPU name
/// and rebuilding the whole inventory; an unresolvable class is no verdict rather
/// than an empty inventory.
///
/// `cancel` is checked once per device. A cancelled walk reports no verdict: a
/// prefix of the device list would otherwise reach the caller as the complete
/// inventory.
unsafe fn driver_inventory(class: Option<&str>, cancel: *const i32) -> Option<String> {
    use std::fmt::Write;
    let guid = match class {
        None => None,
        Some(name) => Some(class_guid(name)?),
    };
    let flags = if guid.is_none() {
        DIGCF_PRESENT | DIGCF_ALLCLASSES
    } else {
        DIGCF_PRESENT
    };
    let Ok(set) = SetupDiGetClassDevsW(
        guid.as_ref()
            .map(|value| value as *const windows::core::GUID),
        PCWSTR::null(),
        None,
        flags,
    ) else {
        return None;
    };
    let mut output = String::with_capacity(if guid.is_some() { 4 * 1024 } else { 128 * 1024 });
    let mut id = vec![0u16; 1024];
    let mut text_scratch = Vec::new();
    let mut value_scratch = Vec::new();
    let mut index = 0u32;
    loop {
        if !cancel.is_null() && unsafe { std::ptr::read_volatile(cancel) } != 0 {
            let _ = SetupDiDestroyDeviceInfoList(set);
            return None;
        }
        let mut data = SP_DEVINFO_DATA {
            cbSize: std::mem::size_of::<SP_DEVINFO_DATA>() as u32,
            ..Default::default()
        };
        if SetupDiEnumDeviceInfo(set, index, &mut data).is_err() {
            break;
        }
        if SetupDiGetDeviceInstanceIdW(set, &data, Some(&mut id), None).is_ok() {
            let end = id.iter().position(|x| *x == 0).unwrap_or(id.len());
            let id = clean_field(String::from_utf16_lossy(&id[..end]));
            let class_name = property_into(set, &data, SPDRP_CLASS, &mut text_scratch);
            let mut name = property_into(set, &data, SPDRP_FRIENDLYNAME, &mut text_scratch);
            if name.is_empty() {
                name = property_into(set, &data, SPDRP_DEVICEDESC, &mut text_scratch);
            }
            let manufacturer = property_into(set, &data, SPDRP_MFG, &mut text_scratch);
            let mut problem = CM_PROB(0);
            let mut status = CM_DEVNODE_STATUS_FLAGS(0);
            let error = if CM_Get_DevNode_Status(&mut status, &mut problem, data.DevInst, 0).0 == 0
            {
                problem.0 as i32
            } else {
                -1
            };
            let mut provider = String::new();
            let mut version = String::new();
            let mut inf = String::new();
            let mut date = 0u64;
            let mut signed = false;
            if let Ok(key) = SetupDiOpenDevRegKey(set, &data, 1, 0, 2, KEY_READ.0) {
                provider = driver_registry_string(
                    key,
                    windows::core::w!("ProviderName"),
                    &mut value_scratch,
                );
                version = driver_registry_string(
                    key,
                    windows::core::w!("DriverVersion"),
                    &mut value_scratch,
                );
                inf = driver_registry_string(key, windows::core::w!("InfPath"), &mut value_scratch);
                signed = !driver_registry_string(
                    key,
                    windows::core::w!("SignerName"),
                    &mut value_scratch,
                )
                .is_empty();
                date = driver_registry_filetime(key);
                let _ = RegCloseKey(key);
            }
            let _ = writeln!(
                output,
                "{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}",
                id,
                class_name,
                name,
                if manufacturer.is_empty() {
                    "Unknown"
                } else {
                    &manufacturer
                },
                provider,
                version,
                date,
                inf,
                if signed { 1 } else { 0 },
                error,
                grouping::driver_category(
                    &class_name,
                    if name.is_empty() {
                        id.as_str()
                    } else {
                        name.as_str()
                    },
                )
            );
        }
        index += 1;
    }
    let _ = SetupDiDestroyDeviceInfoList(set);
    Some(output)
}

/// Enumerates the complete SetupAPI PnP view, including disconnected device
/// nodes, and marks presence from a second DIGCF_PRESENT enumeration. This is
/// read-only coverage data; it is deliberately separate from device mutation.
unsafe fn enumerate_pnp_coverage() -> String {
    let Ok(present_set) =
        SetupDiGetClassDevsW(None, PCWSTR::null(), None, DIGCF_PRESENT | DIGCF_ALLCLASSES)
    else {
        return String::new();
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
            present_ids.insert(String::from_utf16_lossy(&id[..end]));
        }
        index += 1;
    }
    let _ = SetupDiDestroyDeviceInfoList(present_set);

    let Ok(all_set) = SetupDiGetClassDevsW(None, PCWSTR::null(), None, DIGCF_ALLCLASSES) else {
        return String::new();
    };
    let mut output = String::with_capacity(64 * 1024);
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
            let present = present_ids.contains(&instance);
            let mut status = CM_DEVNODE_STATUS_FLAGS(0);
            let mut problem = CM_PROB(0);
            let problem_code =
                if CM_Get_DevNode_Status(&mut status, &mut problem, data.DevInst, 0).0 == 0 {
                    problem.0 as i32
                } else {
                    -1
                };
            output.push_str(&instance);
            output.push('\t');
            output.push_str(if present { "1" } else { "0" });
            output.push('\t');
            output.push_str(&problem_code.to_string());
            output.push('\n');
        }
        all_index += 1;
    }
    let _ = SetupDiDestroyDeviceInfoList(all_set);
    output
}

pub(crate) unsafe fn read_pnp_health_counts() -> Option<(u32, u32, u32, u32, u32)> {
    let present_set =
        SetupDiGetClassDevsW(None, PCWSTR::null(), None, DIGCF_PRESENT | DIGCF_ALLCLASSES).ok()?;
    let present_ids = (|| {
        let mut ids = HashSet::with_capacity(256);
        let mut id = vec![0u16; 1024];
        let mut index = 0u32;
        loop {
            let mut data = SP_DEVINFO_DATA {
                cbSize: std::mem::size_of::<SP_DEVINFO_DATA>() as u32,
                ..Default::default()
            };
            match SetupDiEnumDeviceInfo(present_set, index, &mut data) {
                Ok(()) => {}
                Err(error) if error.code() == ERROR_NO_MORE_ITEMS.to_hresult() => break,
                Err(_) => return None,
            }
            if SetupDiGetDeviceInstanceIdW(present_set, &data, Some(&mut id), None).is_err() {
                return None;
            }
            let end = id.iter().position(|&x| x == 0)?;
            if end == 0 || end == id.len() {
                return None;
            }
            let instance = String::from_utf16_lossy(&id[..end]);
            if instance.contains(['\t', '\r', '\n']) || !ids.insert(instance) {
                return None;
            }
            index += 1;
        }
        Some(ids)
    })();
    let _ = SetupDiDestroyDeviceInfoList(present_set);
    let present_ids = present_ids?;

    let all_set = SetupDiGetClassDevsW(None, PCWSTR::null(), None, DIGCF_ALLCLASSES).ok()?;
    let counts = (|| {
        let mut observed = 0u32;
        let mut present = 0u32;
        let mut disabled = 0u32;
        let mut absent = 0u32;
        let mut problems = 0u32;
        let mut id = vec![0u16; 1024];
        let mut index = 0u32;
        loop {
            let mut data = SP_DEVINFO_DATA {
                cbSize: std::mem::size_of::<SP_DEVINFO_DATA>() as u32,
                ..Default::default()
            };
            match SetupDiEnumDeviceInfo(all_set, index, &mut data) {
                Ok(()) => {}
                Err(error) if error.code() == ERROR_NO_MORE_ITEMS.to_hresult() => break,
                Err(_) => return None,
            }
            if SetupDiGetDeviceInstanceIdW(all_set, &data, Some(&mut id), None).is_err() {
                return None;
            }
            let end = id.iter().position(|&x| x == 0)?;
            if end == 0 || end == id.len() {
                return None;
            }
            let instance = String::from_utf16_lossy(&id[..end]);
            if instance.contains(['\t', '\r', '\n']) {
                return None;
            }
            let is_present = present_ids.contains(&instance);
            let mut status = CM_DEVNODE_STATUS_FLAGS(0);
            let mut problem = CM_PROB(0);
            let problem_code =
                if CM_Get_DevNode_Status(&mut status, &mut problem, data.DevInst, 0).0 == 0 {
                    problem.0 as i32
                } else {
                    -1
                };
            observed = observed.checked_add(1)?;
            if is_present {
                present = present.checked_add(1)?;
                if problem_code != 0 && problem_code != 22 {
                    problems = problems.checked_add(1)?;
                }
            } else {
                absent = absent.checked_add(1)?;
            }
            if problem_code == 22 {
                disabled = disabled.checked_add(1)?;
            }
            index += 1;
        }
        Some((observed, present, disabled, absent, problems))
    })();
    let _ = SetupDiDestroyDeviceInfoList(all_set);
    counts
}

/// Enumerates disconnected USB/HID device instance IDs from SetupAPI.
/// This is read-only inventory data; device removal remains a separate path.
unsafe fn enumerate_disconnected_usb_hid() -> Option<String> {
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
unsafe fn disconnected_devices(class: Option<&str>) -> Option<String> {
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


/// Writes a NUL-terminated UTF-8 device list.
///
/// # Safety
/// When `buffer` is non-null and `capacity` is nonzero, it must point to
/// at least `capacity` writable bytes. The memory must remain valid for the
/// duration of the call. Null or zero capacity is treated as a size query.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_present_devices_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(text) = enumerate_devices(PresentDeviceFilter::All) else {
        return -1;
    };
    let bytes = text.as_bytes();
    let required = bytes.len() + 1;
    if buffer.is_null() || capacity == 0 {
        return required as isize;
    }
    if capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Writes a conservative USB/HID candidate superset as NUL-terminated UTF-8.
/// The managed caller still applies the complete OrdinalIgnoreCase rule.
///
/// # Safety
/// When `buffer` is non-null and `capacity` is nonzero, it must point to
/// at least `capacity` writable bytes. The memory must remain valid for the
/// duration of the call. Null or zero capacity is treated as a size query.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_usb_hid_device_candidates_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(text) = enumerate_devices(PresentDeviceFilter::UsbHidCandidates) else {
        return -1;
    };
    let bytes = text.as_bytes();
    let required = bytes.len().saturating_add(1);
    if required > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity == 0 {
        return required as isize;
    }
    if capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Writes the number of USB/HID instances carrying power settings and the
/// number with at least one enabled setting. Returns `1` for a complete
/// snapshot, `0` for no verdict, and leaves outputs untouched on failure.
///
/// # Safety
/// Both pointers must be aligned and writable for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_usb_hid_power_counts(
    total: *mut u32,
    enabled: *mut u32,
) -> i32 {
    if total.is_null() || enabled.is_null() || !total.is_aligned() || !enabled.is_aligned() {
        return 0;
    }
    let Some((total_value, enabled_value)) = usb_power::counts() else {
        return 0;
    };
    *total = total_value;
    *enabled = enabled_value;
    1
}

/// Writes disconnected USB/HID instance IDs as UTF-8, one per line.
///
/// # Safety
/// When `buffer` is non-null and `capacity` is nonzero, it must point to at
/// least `capacity` writable bytes for the duration of this call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_disconnected_usb_hid_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(text) = enumerate_disconnected_usb_hid() else {
        return -1;
    };
    let bytes = text.as_bytes();
    let required = bytes.len().saturating_add(1);
    if required > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity == 0 {
        return required as isize;
    }
    if capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}


/// Writes disconnected PnP instance paths as UTF-8, one path per line. An empty
/// or null `class` walks every SetupAPI class; otherwise the class name (such
/// as `USB`) selects the devices, which is what `pnputil /enum-devices
/// /disconnected [/class X]` reports.
///
/// A negative return value reports the required capacity; `-1` means no
/// verdict, so a caller must keep the result unknown rather than empty.
///
/// # Safety
/// `class` must be null or a NUL-terminated UTF-16 string of at most 63 units.
/// When `buffer` is non-null and `capacity` is nonzero, it must point to at
/// least `capacity` writable bytes for the duration of this call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_disconnected_devices_utf8(
    class: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    // A marshalled null arrives as an empty string, so an empty class means the
    // unfiltered walk instead of a rejected argument.
    let class = if class.is_null() {
        String::new()
    } else {
        let mut length = 0usize;
        while length <= 63 && *class.add(length) != 0 {
            length += 1;
        }
        if length > 63 {
            return -1;
        }
        String::from_utf16_lossy(std::slice::from_raw_parts(class, length))
    };
    let Some(text) = disconnected_devices(if class.is_empty() {
        None
    } else {
        Some(class.as_str())
    }) else {
        return -1;
    };
    let bytes = text.as_bytes();
    let required = bytes.len().saturating_add(1);
    if required > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity == 0 {
        return required as isize;
    }
    if capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

#[no_mangle]
/// Writes the present read-only driver inventory as UTF-8 tab-delimited rows.
/// A negative return value reports the required capacity.
///
/// `cancel` is an optional pointer to an `i32` flag, checked once per device. A
/// walk stopped by it answers `-1` — no verdict — because a prefix of the device
/// list must never be published as the complete inventory.
///
/// # Safety
/// `buffer` must be null for a size query or point to `capacity` writable bytes,
/// and `cancel` must be null or point to a readable `i32` for the call duration.
pub unsafe extern "C" fn spanky_get_driver_inventory_utf8(
    cancel: *const i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(text) = enumerate_driver_inventory(cancel) else {
        return -1;
    };
    let bytes = text.as_bytes();
    let required = bytes.len().saturating_add(1);
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() {
        return -(required as isize);
    }
    if capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

#[no_mangle]
/// Writes the same read-only driver inventory rows as
/// `spanky_get_driver_inventory_utf8`, limited to one SetupAPI device class
/// (`Display`, `DiskDrive`, …). An empty or null class enumerates every present
/// device. `-1` means no verdict: a class too long to be a class name, an
/// unknown class, or a failed enumeration. A negative size answer reports the
/// exact capacity required.
///
/// # Safety
/// `class` must be null or a UTF-16 string of at most 63 units. `buffer` must be
/// null for a size query or point to `capacity` writable bytes.
pub unsafe extern "C" fn spanky_get_device_inventory_utf8(
    class: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    // A marshalled null arrives as an empty string, so an empty class means the
    // unfiltered walk instead of being rejected as a malformed argument.
    let class = if class.is_null() {
        String::new()
    } else {
        let mut length = 0usize;
        while length <= 63 && *class.add(length) != 0 {
            length += 1;
        }
        if length > 63 {
            return -1;
        }
        String::from_utf16_lossy(std::slice::from_raw_parts(class, length))
    };
    let text = match driver_inventory(
        if class.is_empty() {
            None
        } else {
            Some(class.as_str())
        },
        std::ptr::null(),
    ) {
        Some(text) => text,
        None => return -1,
    };
    let bytes = text.as_bytes();
    let required = bytes.len().saturating_add(1);
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity == 0 {
        return required as isize;
    }
    if capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}


/// Writes a UTF-8 PnP coverage list: instance-id, present flag and problem
/// code per line. A negative return value reports the required capacity.
///
/// # Safety
/// When `buffer` is non-null and `capacity` is nonzero, it must point to at
/// least `capacity` writable bytes for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_pnp_coverage_utf8(buffer: *mut u8, capacity: usize) -> isize {
    let text = enumerate_pnp_coverage();
    let bytes = text.as_bytes();
    let required = bytes.len() + 1;
    if buffer.is_null() || capacity == 0 {
        return required as isize;
    }
    if capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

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

fn is_allowed_intel_bluetooth_id(id: &str) -> bool {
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
