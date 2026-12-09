//! Reads the present PnP devices together with their read-only driver-key metadata.

use windows::core::PCWSTR;
use windows::Win32::Devices::DeviceAndDriverInstallation::{
    CM_Get_DevNode_Status, SetupDiDestroyDeviceInfoList, SetupDiEnumDeviceInfo,
    SetupDiGetClassDevsW, SetupDiGetDeviceInstanceIdW, SetupDiOpenDevRegKey,
    CM_DEVNODE_STATUS_FLAGS, CM_PROB, DIGCF_ALLCLASSES, DIGCF_PRESENT, SPDRP_CLASS,
    SPDRP_DEVICEDESC, SPDRP_FRIENDLYNAME, SPDRP_MFG, SP_DEVINFO_DATA,
};
use windows::Win32::Foundation::ERROR_SUCCESS;
use windows::Win32::System::Registry::{
    RegCloseKey, RegQueryValueExW, HKEY, KEY_READ, REG_BINARY, REG_EXPAND_SZ, REG_SZ,
    REG_VALUE_TYPE,
};

use super::{class_guid, property_into};
use crate::{clean_field, grouping};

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

pub(super) unsafe fn enumerate_driver_inventory(cancel: *const i32) -> Option<String> {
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
pub(super) unsafe fn driver_inventory(class: Option<&str>, cancel: *const i32) -> Option<String> {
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
