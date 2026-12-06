use std::ffi::c_void;
use std::ptr::null_mut;

use windows::core::PCWSTR;
use windows::Win32::Devices::DeviceAndDriverInstallation::{
    SetupDiDestroyDeviceInfoList, SetupDiEnumDeviceInterfaces, SetupDiGetClassDevsW,
    SetupDiGetDeviceInterfaceDetailW, DIGCF_DEVICEINTERFACE, DIGCF_PRESENT,
    SP_DEVICE_INTERFACE_DATA, SP_DEVICE_INTERFACE_DETAIL_DATA_W,
};
use windows::Win32::Devices::HumanInterfaceDevice::{
    HidD_FreePreparsedData, HidD_GetAttributes, HidD_GetHidGuid, HidD_GetPreparsedData,
    HidP_GetCaps, HIDD_ATTRIBUTES, HIDP_CAPS, PHIDP_PREPARSED_DATA,
};
use windows::Win32::Foundation::{CloseHandle, ERROR_NO_MORE_ITEMS, HANDLE};
use windows::Win32::Storage::FileSystem::{
    CreateFileW, FILE_ATTRIBUTE_NORMAL, FILE_SHARE_READ, FILE_SHARE_WRITE, OPEN_EXISTING,
};

use crate::disk_probe::interface_detail_path;
use crate::emit_cim_rows;

/// Discovery read for a HID interface class: enumerates the present device
/// interfaces, opens each with access 0 (metadata only, no report traffic) and
/// keeps the first path whose vendor/product pair and report sizes match.
/// `None` means the enumeration itself could not be trusted, while an empty
/// string means the scan finished and found nothing.
unsafe fn hid_controller_path(vendor_id: u16, product_id: u16) -> Option<String> {
    let class = HidD_GetHidGuid();
    let Ok(set) = SetupDiGetClassDevsW(
        Some(&class),
        PCWSTR::null(),
        None,
        DIGCF_PRESENT | DIGCF_DEVICEINTERFACE,
    ) else {
        return None;
    };
    let mut found = String::new();
    let mut member = 0u32;
    while member < 8192 && found.is_empty() {
        let mut interface = SP_DEVICE_INTERFACE_DATA {
            cbSize: std::mem::size_of::<SP_DEVICE_INTERFACE_DATA>() as u32,
            ..Default::default()
        };
        if let Err(error) = SetupDiEnumDeviceInterfaces(set, None, &class, member, &mut interface) {
            if error.code() == ERROR_NO_MORE_ITEMS.to_hresult() {
                break;
            }
            member += 1;
            continue;
        }
        member += 1;
        let mut required = 0u32;
        let _ =
            SetupDiGetDeviceInterfaceDetailW(set, &interface, None, 0, Some(&mut required), None);
        if !(8..=64 * 1024).contains(&required) {
            continue;
        }
        let words = (required as usize).div_ceil(4);
        let mut detail_words = vec![0u32; words];
        detail_words[0] = 8;
        if SetupDiGetDeviceInterfaceDetailW(
            set,
            &interface,
            Some(
                detail_words
                    .as_mut_ptr()
                    .cast::<SP_DEVICE_INTERFACE_DETAIL_DATA_W>(),
            ),
            required,
            Some(&mut required),
            None,
        )
        .is_err()
        {
            continue;
        }
        let detail = std::slice::from_raw_parts(
            detail_words.as_ptr().cast::<u8>(),
            (required as usize).min(detail_words.len() * 4),
        );
        let Some(path) = interface_detail_path(detail) else {
            continue;
        };
        let wide_path: Vec<u16> = path.encode_utf16().chain(std::iter::once(0)).collect();
        let Ok(handle) = CreateFileW(
            PCWSTR(wide_path.as_ptr()),
            0,
            FILE_SHARE_READ | FILE_SHARE_WRITE,
            None,
            OPEN_EXISTING,
            FILE_ATTRIBUTE_NORMAL,
            None,
        ) else {
            continue;
        };
        let matched = hid_interface_matches(handle, vendor_id, product_id);
        let _ = CloseHandle(handle);
        if matched {
            found = path;
        }
    }
    let _ = SetupDiDestroyDeviceInfoList(set);
    Some(found)
}

unsafe fn hid_interface_matches(handle: HANDLE, vendor_id: u16, product_id: u16) -> bool {
    let mut attributes = HIDD_ATTRIBUTES {
        Size: std::mem::size_of::<HIDD_ATTRIBUTES>() as u32,
        ..Default::default()
    };
    if !HidD_GetAttributes(handle, &mut attributes)
        || attributes.VendorID != vendor_id
        || attributes.ProductID != product_id
    {
        return false;
    }
    let mut preparsed = PHIDP_PREPARSED_DATA(null_mut::<c_void>() as isize);
    if !HidD_GetPreparsedData(handle, &mut preparsed) {
        return false;
    }
    let mut caps = HIDP_CAPS::default();
    let sized = HidP_GetCaps(preparsed, &mut caps).is_ok()
        && caps.FeatureReportByteLength > 0
        && caps.InputReportByteLength > 0
        && caps.OutputReportByteLength > 0;
    HidD_FreePreparsedData(preparsed);
    sized
}

/// Discovery read for one HID vendor/product pair as a UTF-8 device path.
/// `-1` means the enumeration could not be trusted, an empty answer means it
/// finished and found no matching interface.
///
/// # Safety
/// `buffer` must be null when `capacity` is zero, or point to writable storage
/// of at least `capacity` bytes for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_find_hid_controller_path_utf8(
    vendor_id: u16,
    product_id: u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    match hid_controller_path(vendor_id, product_id) {
        Some(path) => emit_cim_rows(path, buffer, capacity),
        None => -1,
    }
}
