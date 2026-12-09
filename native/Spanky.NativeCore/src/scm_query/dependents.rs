use super::*;

unsafe fn read_service_dependents_status_utf8(
    service_name: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    const ABI_ERROR: isize = -1;
    const MAX_SNAPSHOT_BYTES: usize = 4 * 1024 * 1024;

    use windows::Win32::System::Services::{
        CloseServiceHandle, EnumDependentServicesW, ENUM_SERVICE_STATUSW, SERVICE_ACTIVE,
        SERVICE_ENUMERATE_DEPENDENTS, SERVICE_STATUS,
    };

    if service_name.is_null() || (buffer.is_null() && capacity != 0) {
        return ABI_ERROR;
    }
    let mut name_len = 0usize;
    while name_len <= 256 && *service_name.add(name_len) != 0 {
        name_len += 1;
    }
    if name_len == 0 || name_len > 256 {
        return ABI_ERROR;
    }
    let Ok(name) = String::from_utf16(std::slice::from_raw_parts(service_name, name_len)) else {
        return ABI_ERROR;
    };
    if name.contains(['\0', '\t', '\r', '\n']) {
        return ABI_ERROR;
    }

    let service = match scm_open_service(service_name, SERVICE_ENUMERATE_DEPENDENTS) {
        Ok(handle) => handle,
        Err(_) => return ABI_ERROR,
    };

    let result = (|| {
        let mut output = String::new();
        let mut seen = std::collections::HashSet::new();
        {
            let state_filter = SERVICE_ACTIVE;
            let mut needed = 0u32;
            let mut returned = 0u32;
            let probe =
                EnumDependentServicesW(service, state_filter, None, 0, &mut needed, &mut returned);
            if probe.is_ok() {
                if needed != 0 || returned != 0 {
                    return None;
                }
                return Some(output);
            }
            if needed == 0 || needed as usize > MAX_SNAPSHOT_BYTES {
                return None;
            }
            let mut bytes = vec![0u8; needed as usize];
            let mut actual = 0u32;
            if EnumDependentServicesW(
                service,
                state_filter,
                Some(bytes.as_mut_ptr().cast::<ENUM_SERVICE_STATUSW>()),
                bytes.len() as u32,
                &mut actual,
                &mut returned,
            )
            .is_err()
            {
                return None;
            }
            let item_size = std::mem::size_of::<ENUM_SERVICE_STATUSW>();
            let array_bytes = (returned as usize).checked_mul(item_size)?;
            if array_bytes > bytes.len() || (actual != 0 && actual as usize > bytes.len()) {
                return None;
            }
            let base = bytes.as_ptr() as usize;
            let end = base.checked_add(bytes.len())?;
            for index in 0..returned as usize {
                let item = std::ptr::read_unaligned(
                    bytes
                        .as_ptr()
                        .add(index * item_size)
                        .cast::<ENUM_SERVICE_STATUSW>(),
                );
                let name_ptr = item.lpServiceName.0 as usize;
                if name_ptr < base || name_ptr >= end || !(name_ptr - base).is_multiple_of(2) {
                    return None;
                }
                let max_units = ((end - name_ptr) / 2).min(256);
                let mut len = 0usize;
                while len < max_units && *item.lpServiceName.0.add(len) != 0 {
                    len += 1;
                }
                if len == 0 || len == max_units {
                    return None;
                }
                let Ok(dependent_name) =
                    String::from_utf16(std::slice::from_raw_parts(item.lpServiceName.0, len))
                else {
                    return None;
                };
                let status: SERVICE_STATUS = item.ServiceStatus;
                let current_state = status.dwCurrentState.0;
                if dependent_name.contains(['\t', '\r', '\n'])
                    || !(1..=7).contains(&current_state)
                    || !seen.insert(dependent_name.to_ascii_lowercase())
                {
                    return None;
                }
                output.push_str(&dependent_name);
                output.push('\t');
                output.push_str(&current_state.to_string());
                output.push('\n');
            }
        }
        Some(output)
    })();

    let _ = CloseServiceHandle(service);
    let Some(output) = result else {
        return ABI_ERROR;
    };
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
