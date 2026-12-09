//! Read-only FFI writers: present devices, driver inventory, disconnected paths and coverage.

use crate::{usb_power, write_text_size_query};

use super::disconnected::{disconnected_devices, enumerate_disconnected_usb_hid};
use super::health::enumerate_pnp_coverage;
use super::inventory::{driver_inventory, enumerate_driver_inventory};
use super::present::{enumerate_devices, PresentDeviceFilter};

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
    write_text_size_query(&text, buffer, capacity)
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
    write_text_size_query(&text, buffer, capacity)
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
    write_text_size_query(&text, buffer, capacity)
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
