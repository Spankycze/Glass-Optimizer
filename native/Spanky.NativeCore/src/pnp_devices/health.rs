//! Counts the PnP device view and lists it with presence and problem state.

use std::collections::HashSet;

use windows::core::PCWSTR;
use windows::Win32::Devices::DeviceAndDriverInstallation::{
    CM_Get_DevNode_Status, SetupDiDestroyDeviceInfoList, SetupDiEnumDeviceInfo,
    SetupDiGetClassDevsW, SetupDiGetDeviceInstanceIdW, CM_DEVNODE_STATUS_FLAGS, CM_PROB,
    DIGCF_ALLCLASSES, DIGCF_PRESENT, SP_DEVINFO_DATA,
};
use windows::Win32::Foundation::ERROR_NO_MORE_ITEMS;

use crate::clean_field;

/// Enumerates the complete SetupAPI PnP view, including disconnected device
/// nodes, and marks presence from a second DIGCF_PRESENT enumeration. This is
/// read-only coverage data; it is deliberately separate from device mutation.
pub(super) unsafe fn enumerate_pnp_coverage() -> String {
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
