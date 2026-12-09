use std::collections::HashSet;
use std::fmt::Write as _;

use windows::core::PCWSTR;
use windows::Win32::System::Services::{
    CloseServiceHandle, EnumServicesStatusExW, OpenSCManagerW, ENUM_SERVICE_STATUS_PROCESSW,
    ENUM_SERVICE_TYPE, SC_ENUM_PROCESS_INFO, SC_HANDLE, SC_MANAGER_ENUMERATE_SERVICE,
    SERVICE_STATE_ALL,
};

const MAX_ENUM_BYTES: u32 = 16 * 1024 * 1024;
const MAX_NAME_UNITS: usize = 256;

pub(crate) unsafe fn read_scm_status_counts(service_type: u32) -> Option<(u32, u32)> {
    let manager = open_service_manager()?;
    let result = enumerated_service_bytes(manager, service_type)
        .and_then(|enumeration| enumerated_rows(&enumeration))
        .and_then(|rows| count_service_states(&rows));
    let _ = CloseServiceHandle(manager);
    result
}

pub(crate) unsafe fn read_scm_status_snapshot_utf8(
    buffer: *mut u8,
    capacity: usize,
    service_type: u32,
) -> isize {
    let Some(manager) = open_service_manager() else {
        return -1;
    };
    let result = enumerated_service_bytes(manager, service_type)
        .and_then(|enumeration| enumerated_rows(&enumeration))
        .map(|rows| snapshot_text(&rows));
    let _ = CloseServiceHandle(manager);
    let Some(output) = result else {
        return -1;
    };
    write_snapshot_text(&output, buffer, capacity)
}

/// Opens the local SCM for enumeration only.
fn open_service_manager() -> Option<SC_HANDLE> {
    unsafe { OpenSCManagerW(None, None, SC_MANAGER_ENUMERATE_SERVICE) }.ok()
}

/// One filled enumeration buffer, kept as `u64` storage so the provider's
/// records stay aligned.
struct ServiceEnumeration {
    storage: Vec<u64>,
    /// Bytes the provider said it needs; the records may not use more.
    used: usize,
    returned: u32,
    actual: u32,
}

/// Runs the two-call enumeration and hands back the buffer the provider filled.
///
/// # Safety
/// `manager` must be an open SCM handle with enumerate access.
unsafe fn enumerated_service_bytes(
    manager: SC_HANDLE,
    service_type: u32,
) -> Option<ServiceEnumeration> {
    let mut needed = 0u32;
    let mut returned = 0u32;
    let probe = EnumServicesStatusExW(
        manager,
        SC_ENUM_PROCESS_INFO,
        ENUM_SERVICE_TYPE(service_type),
        SERVICE_STATE_ALL,
        None,
        &mut needed,
        &mut returned,
        None,
        PCWSTR::null(),
    );
    if probe.is_ok() || needed == 0 || needed > MAX_ENUM_BYTES {
        return None;
    }
    let mut storage = vec![0u64; (needed as usize).div_ceil(8)];
    let mut actual = 0u32;
    let bytes = std::slice::from_raw_parts_mut(storage.as_mut_ptr().cast::<u8>(), needed as usize);
    if EnumServicesStatusExW(
        manager,
        SC_ENUM_PROCESS_INFO,
        ENUM_SERVICE_TYPE(service_type),
        SERVICE_STATE_ALL,
        Some(bytes),
        &mut actual,
        &mut returned,
        None,
        PCWSTR::null(),
    )
    .is_err()
    {
        return None;
    }
    Some(ServiceEnumeration {
        storage,
        used: needed as usize,
        returned,
        actual,
    })
}

/// One enumerated service record: the name the TSV carries and its state code.
struct ServiceRow {
    name: String,
    state: u32,
}

/// Every record of one enumeration, each validated against the buffer it points
/// into.
fn enumerated_rows(enumeration: &ServiceEnumeration) -> Option<Vec<ServiceRow>> {
    // SAFETY: the storage is `u64`-aligned and `used` never exceeds it.
    let bytes = unsafe {
        std::slice::from_raw_parts(enumeration.storage.as_ptr().cast::<u8>(), enumeration.used)
    };
    let item_size = std::mem::size_of::<ENUM_SERVICE_STATUS_PROCESSW>();
    let array_bytes = (enumeration.returned as usize).checked_mul(item_size)?;
    if array_bytes > bytes.len()
        || (enumeration.actual != 0 && enumeration.actual as usize > bytes.len())
    {
        return None;
    }
    let base = bytes.as_ptr() as usize;
    let end = base.checked_add(bytes.len())?;
    let mut rows = Vec::with_capacity(enumeration.returned as usize);
    for index in 0..enumeration.returned as usize {
        // SAFETY: `service_row` re-checks the item and its name against the same
        // buffer bounds before reading either.
        rows.push(unsafe { service_row(bytes, index * item_size, base, end) }?);
    }
    Some(rows)
}

/// One `ENUM_SERVICE_STATUS_PROCESSW` entry read unaligned out of the buffer,
/// with its name refused when it is empty, unterminated or would break the row.
///
/// # Safety
/// `bytes` must be the buffer `base`/`end` describe, filled by the enumeration.
unsafe fn service_row(bytes: &[u8], offset: usize, base: usize, end: usize) -> Option<ServiceRow> {
    let item = std::ptr::read_unaligned(
        bytes
            .as_ptr()
            .add(offset)
            .cast::<ENUM_SERVICE_STATUS_PROCESSW>(),
    );
    let name_ptr = item.lpServiceName.0 as usize;
    if name_ptr < base || name_ptr >= end || !(name_ptr - base).is_multiple_of(2) {
        return None;
    }
    let max_units = ((end - name_ptr) / 2).min(MAX_NAME_UNITS);
    let mut length = 0usize;
    while length < max_units && *item.lpServiceName.0.add(length) != 0 {
        length += 1;
    }
    if length == 0 || length == max_units {
        return None;
    }
    let name = String::from_utf16_lossy(std::slice::from_raw_parts(item.lpServiceName.0, length));
    if name.contains(['\t', '\r', '\n']) {
        return None;
    }
    Some(ServiceRow {
        name,
        state: item.ServiceStatusProcess.dwCurrentState.0,
    })
}

/// Counts every observed service and the stopped ones, refusing a duplicate name
/// or a state outside the `ServiceController` range.
fn count_service_states(rows: &[ServiceRow]) -> Option<(u32, u32)> {
    let mut seen = HashSet::new();
    let mut observed = 0u32;
    let mut stopped = 0u32;
    for row in rows {
        if !(1..=7).contains(&row.state) || !seen.insert(row.name.to_lowercase()) {
            return None;
        }
        observed = observed.checked_add(1)?;
        if row.state == 1 {
            stopped = stopped.checked_add(1)?;
        }
    }
    Some((observed, stopped))
}

/// The `name\tstate\n` rows in enumeration order.
fn snapshot_text(rows: &[ServiceRow]) -> String {
    let mut output = String::with_capacity(rows.len() * 32);
    for row in rows {
        let _ = writeln!(output, "{}\t{}", row.name, row.state);
    }
    output
}

/// Answers the snapshot write: a null or too-small buffer reports the exact
/// required capacity negated, and a written snapshot reports its byte count.
///
/// # Safety
/// `buffer` must be null or point to `capacity` writable bytes.
unsafe fn write_snapshot_text(output: &str, buffer: *mut u8, capacity: usize) -> isize {
    let required = output.len().saturating_add(1);
    if buffer.is_null() || capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(output.as_ptr(), buffer, output.len());
    *buffer.add(output.len()) = 0;
    output.len() as isize
}

#[cfg(test)]
mod tests;
