use super::*;
use windows::Win32::System::Services::{
    CloseServiceHandle, EnumDependentServicesW, ENUM_SERVICE_STATUSW, SERVICE_ACTIVE,
    SERVICE_ENUMERATE_DEPENDENTS,
};

const ABI_ERROR: isize = -1;
const MAX_SNAPSHOT_BYTES: usize = 4 * 1024 * 1024;
const MAX_NAME_UNITS: usize = 256;

pub(crate) unsafe fn read_service_dependents_status_utf8(
    service_name: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    if service_name.is_null() || (buffer.is_null() && capacity != 0) {
        return ABI_ERROR;
    }
    if !service_name_is_usable(service_name) {
        return ABI_ERROR;
    }
    let Ok(service) = scm_open_service(service_name, SERVICE_ENUMERATE_DEPENDENTS) else {
        return ABI_ERROR;
    };
    let snapshot = dependents_snapshot(service);
    let _ = CloseServiceHandle(service);
    let Some(output) = snapshot else {
        return ABI_ERROR;
    };
    write_snapshot(&output, buffer, capacity)
}

/// Reads the caller's NUL-terminated name and refuses anything the TSV ABI could
/// not carry back: no name, one past the length limit, invalid UTF-16, or a
/// control character that would break the row.
///
/// # Safety
/// `service_name` must point to a readable, NUL-terminated UTF-16 string.
unsafe fn service_name_is_usable(service_name: *const u16) -> bool {
    let mut length = 0usize;
    while length <= MAX_NAME_UNITS && *service_name.add(length) != 0 {
        length += 1;
    }
    if length == 0 || length > MAX_NAME_UNITS {
        return false;
    }
    let Ok(name) = String::from_utf16(std::slice::from_raw_parts(service_name, length)) else {
        return false;
    };
    !name.contains(['\0', '\t', '\r', '\n'])
}

/// Enumerates the active dependents and formats `name\tstate\n` rows, refusing
/// the whole snapshot when any row cannot be trusted.
///
/// # Safety
/// `service` must be an open handle with `SERVICE_ENUMERATE_DEPENDENTS` access.
unsafe fn dependents_snapshot(
    service: windows::Win32::System::Services::SC_HANDLE,
) -> Option<String> {
    let mut needed = 0u32;
    let mut returned = 0u32;
    let probe =
        EnumDependentServicesW(service, SERVICE_ACTIVE, None, 0, &mut needed, &mut returned);
    if probe.is_ok() {
        // An empty answer is a complete one; anything else is a contradiction.
        return (needed == 0 && returned == 0).then(String::new);
    }
    if needed == 0 || needed as usize > MAX_SNAPSHOT_BYTES {
        return None;
    }
    let mut bytes = vec![0u8; needed as usize];
    let mut actual = 0u32;
    if EnumDependentServicesW(
        service,
        SERVICE_ACTIVE,
        Some(bytes.as_mut_ptr().cast::<ENUM_SERVICE_STATUSW>()),
        bytes.len() as u32,
        &mut actual,
        &mut returned,
    )
    .is_err()
    {
        return None;
    }
    dependent_rows(&bytes, returned, actual)
}

/// Formats the rows the second enumeration wrote into `bytes`, refusing the
/// snapshot when the array or a name points outside the buffer or a row repeats.
fn dependent_rows(bytes: &[u8], returned: u32, actual: u32) -> Option<String> {
    let item_size = std::mem::size_of::<ENUM_SERVICE_STATUSW>();
    let array_bytes = (returned as usize).checked_mul(item_size)?;
    if array_bytes > bytes.len() || (actual != 0 && actual as usize > bytes.len()) {
        return None;
    }
    let base = bytes.as_ptr() as usize;
    let end = base.checked_add(bytes.len())?;
    let mut output = String::new();
    let mut seen = std::collections::HashSet::new();
    for index in 0..returned as usize {
        // SAFETY: `dependent_row` re-checks the item and its name against the
        // same buffer bounds before reading either.
        let row = unsafe { dependent_row(bytes, index * item_size, base, end) }?;
        if !seen.insert(row.name.to_ascii_lowercase()) {
            return None;
        }
        output.push_str(&row.name);
        output.push('\t');
        output.push_str(&row.state.to_string());
        output.push('\n');
    }
    Some(output)
}

/// One dependent service record: the name the TSV carries and its state code.
struct DependentRow {
    name: String,
    state: u32,
}

/// One `ENUM_SERVICE_STATUSW` entry read unaligned out of the caller's buffer.
///
/// # Safety
/// `bytes` must be the buffer `base`/`end` describe, filled by the enumeration.
unsafe fn dependent_row(
    bytes: &[u8],
    offset: usize,
    base: usize,
    end: usize,
) -> Option<DependentRow> {
    let item = std::ptr::read_unaligned(bytes.as_ptr().add(offset).cast::<ENUM_SERVICE_STATUSW>());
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
    let name = String::from_utf16(std::slice::from_raw_parts(item.lpServiceName.0, length)).ok()?;
    let state = item.ServiceStatus.dwCurrentState.0;
    if name.contains(['\t', '\r', '\n']) || !(1..=7).contains(&state) {
        return None;
    }
    Some(DependentRow { name, state })
}

/// Answers the size query, the exact required capacity, or the written bytes.
///
/// # Safety
/// `buffer` must be null for a size query or point to `capacity` writable bytes.
unsafe fn write_snapshot(output: &str, buffer: *mut u8, capacity: usize) -> isize {
    let required = output.len().saturating_add(1);
    if required == 0 || required > MAX_SNAPSHOT_BYTES || required > isize::MAX as usize {
        return ABI_ERROR;
    }
    // Positive values are required capacity, including the trailing NUL. A
    // negative value is always an error; this makes required capacity 1 for
    // an empty successful result unambiguous from every failure.
    if buffer.is_null() && capacity == 0 {
        return required as isize;
    }
    if buffer.is_null() {
        return ABI_ERROR;
    }
    // A buffer that turned out too small reports the exact capacity instead of
    // the plain error, so a caller that guessed a size can retry and keep the
    // native verdict rather than falling back.
    if capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(output.as_ptr(), buffer, output.len());
    *buffer.add(output.len()) = 0;
    output.len() as isize
}

#[no_mangle]
/// Returns active dependent service records as `service_name\tstate\n`.
/// The size query (`buffer == null`, `capacity == 0`) returns the positive
/// required capacity, including the trailing NUL; successful writes return
/// the byte count excluding the NUL. Empty results therefore return `1` from
/// the size query and `0` from the write. Every negative result is an error,
/// including invalid input, incomplete enumeration, or a service-status
/// failure. This function only opens SCM/service handles for read access.
///
/// # Safety
/// `service_name` must point to a readable, NUL-terminated UTF-16 string of at
/// most 256 code units. `buffer` must be null when `capacity` is zero, or point
/// to writable storage of at least `capacity` bytes for the duration of the call.
pub unsafe extern "C" fn spanky_get_service_dependents_status_utf8(
    service_name: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    read_service_dependents_status_utf8(service_name, buffer, capacity)
}

#[cfg(test)]
mod tests;
