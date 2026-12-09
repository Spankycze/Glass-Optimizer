//! Reads the Windows PnP device view through SetupAPI and Configuration Manager.
//!
//! Split along its seams: the shared SetupAPI property reader and class-name
//! lookup stay here, the present-device reads live in `present`, the driver
//! inventory in `inventory`, the ghost/present comparison and phantom removal in
//! `disconnected`, the health counters and coverage list in `health`, the Intel
//! Bluetooth node switch in `bluetooth` and the read-only FFI writers in
//! `exports`. Every export and its ABI stays unchanged.

mod bluetooth;
mod disconnected;
mod exports;
mod health;
mod inventory;
mod present;

use windows::core::PCWSTR;
use windows::Win32::Devices::DeviceAndDriverInstallation::{
    SetupDiClassGuidsFromNameW, SetupDiGetDeviceRegistryPropertyW, HDEVINFO,
    SETUP_DI_REGISTRY_PROPERTY, SP_DEVINFO_DATA,
};

use crate::clean_field;

pub(crate) use health::read_pnp_health_counts;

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
