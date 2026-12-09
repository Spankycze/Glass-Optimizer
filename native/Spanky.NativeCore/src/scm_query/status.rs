use super::*;

use crate::pnp_devices::read_pnp_health_counts;
use crate::scm_status::{read_scm_status_counts, read_scm_status_snapshot_utf8};
use crate::{modernizer_services, write_text};

unsafe fn query_scm_statuses_utf8(
    list: *const u16,
    units: i32,
    count: i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use windows::Win32::System::Services::{
        CloseServiceHandle, QueryServiceStatus, SERVICE_QUERY_STATUS, SERVICE_STATUS,
    };

    const SERVICE_ABSENT: i32 = 1060;
    const SERVICE_NOT_FOUND: i32 = 203;
    const MAX_SERVICES: i32 = 256;
    const MAX_NAME_UNITS: usize = 256;
    const MAX_LIST_UNITS: usize = 1024 * 1024;

    if list.is_null() || units < 0 || !(0..=MAX_SERVICES).contains(&count) {
        return -1;
    }
    let units = units as usize;
    if units > MAX_LIST_UNITS {
        return -1;
    }
    // SAFETY: the caller exposes `units` readable UTF-16 units for this call.
    let wide = unsafe { std::slice::from_raw_parts(list, units) };
    let mut offset = 0usize;
    let mut text = String::with_capacity(units.saturating_mul(2));
    for _ in 0..count {
        let Some(name_units) = wide
            .get(offset..)
            .and_then(|remaining| remaining.iter().position(|unit| *unit == 0))
        else {
            return -1;
        };
        if name_units == 0 || name_units > MAX_NAME_UNITS {
            return -1;
        }
        let name_ptr = wide[offset..].as_ptr();
        let name = match String::from_utf16(&wide[offset..offset + name_units]) {
            Ok(name) => name,
            Err(_) => return -1,
        };
        offset += name_units + 1;

        // SAFETY: `name_ptr` is NUL-terminated UTF-16 and `scm_open_service`
        // returns an owned handle which is closed after the status query.
        let state = match unsafe { scm_open_service(name_ptr, SERVICE_QUERY_STATUS) } {
            Ok(service) => {
                let mut status = SERVICE_STATUS::default();
                // SAFETY: `service` is live and `status` is writable for this call.
                let result = unsafe { QueryServiceStatus(service, &mut status) };
                // SAFETY: `service` is the owned handle returned above.
                let _ = unsafe { CloseServiceHandle(service) };
                let Ok(()) = result else {
                    return -1;
                };
                status.dwCurrentState.0
            }
            Err(code) if code == SERVICE_ABSENT || code == SERVICE_NOT_FOUND => 0,
            Err(_) => return -1,
        };
        if state > 7 {
            return -1;
        }
        text.push_str(&name);
        text.push('\t');
        text.push_str(&state.to_string());
        text.push('\n');
    }
    if offset != units {
        return -1;
    }
    write_text(&text, buffer, capacity)
}

/// Queries only the named services through one cached SCM connection.
///
/// `list` holds `count` NUL-terminated UTF-16 names packed into `units` units.
/// The UTF-8 payload contains one `name\tstate\n` row per requested service;
/// state `0` means the service is absent and `1..7` match
/// `ServiceControllerStatus`. `-1` means no complete verdict, while another
/// negative value is the exact required buffer size including its terminator.
///
/// # Safety
/// `list` must expose `units` readable UTF-16 units forming `count`
/// NUL-terminated names. `buffer` must be null for a size query or point to
/// `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_query_service_statuses_utf8(
    list: *const u16,
    units: i32,
    count: i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    std::panic::catch_unwind(|| {
        // SAFETY: the caller satisfies the pointer and buffer contract above.
        unsafe { query_scm_statuses_utf8(list, units, count, buffer, capacity) }
    })
    .unwrap_or(-1)
}

/// Returns the modernizer's service verdicts as five tab-separated integers:
/// `lltdioManual`, `armouryPresent`, `armouryDisabled`, `vendorPresent`, `vendorTuned`.
/// A negative result other than a sizing answer means the managed reader must run.
///
/// # Safety
/// `buffer` must be null when `capacity` is zero, or writable for `capacity` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_modernizer_service_state_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let result = std::panic::catch_unwind(modernizer_services::state_text);
    match result {
        Ok(Some(text)) => write_text(&text, buffer, capacity),
        _ => -1,
    }
}

#[no_mangle]
/// # Safety
/// `buffer` must be null when `capacity` is zero, or writable for `capacity` bytes.
pub unsafe extern "C" fn spanky_get_service_status_snapshot_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    read_scm_status_snapshot_utf8(buffer, capacity, 0x00000030)
}

#[no_mangle]
/// # Safety
/// `buffer` must be null when `capacity` is zero, or writable for `capacity` bytes.
pub unsafe extern "C" fn spanky_get_driver_status_snapshot_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    read_scm_status_snapshot_utf8(buffer, capacity, 0x0000000B)
}

/// Returns nine tab-separated inventory counts: services observed/stopped,
/// drivers observed/stopped, then PnP observed/present/disabled/absent/problems.
/// A negative result other than a sizing answer means the managed reader must run.
///
/// # Safety
/// `buffer` must be null when `capacity` is zero, or writable for `capacity` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_inventory_health_counts_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let result = std::panic::catch_unwind(|| {
        let services = unsafe { read_scm_status_counts(0x00000030)? };
        let drivers = unsafe { read_scm_status_counts(0x0000000B)? };
        let pnp = unsafe { read_pnp_health_counts()? };
        Some(format!(
            "{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\n",
            services.0, services.1, drivers.0, drivers.1, pnp.0, pnp.1, pnp.2, pnp.3, pnp.4
        ))
    });
    match result {
        Ok(Some(text)) => unsafe { write_text(&text, buffer, capacity) },
        _ => -1,
    }
}
