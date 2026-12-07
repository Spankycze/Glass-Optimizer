use windows::core::PCWSTR;
use windows::Win32::Foundation::ERROR_SUCCESS;
use windows::Win32::System::Registry::{
    RegCloseKey, RegQueryValueExW, HKEY, KEY_READ, REG_DWORD, REG_EXPAND_SZ, REG_SZ, REG_VALUE_TYPE,
};

use crate::pnp_devices::read_pnp_health_counts;
use crate::scm_status::{read_scm_status_counts, read_scm_status_snapshot_utf8};
use crate::{clean_field, event_log, modernizer_services, service_catalog, write_text};

fn service_error_code(error: windows::core::Error) -> i32 {
    event_log::win32_code(&error) as i32
}

/// A process-wide SCM connect handle, reused by the per-service reads.
///
/// Opening the manager costs more than the query that follows it, and a connect
/// handle carries no state that can go stale: every read still opens its own
/// service and asks the SCM live. A handle the SCM stops accepting is dropped so
/// the next call reconnects, and the mutating paths deliberately keep opening
/// their own handle instead of sharing this one.
struct ScmConnect(windows::Win32::System::Services::SC_HANDLE);

// A kernel object handle is valid for every thread of the process, which is all
// this cache asks of it.
unsafe impl Send for ScmConnect {}

static SCM_CONNECT: std::sync::Mutex<Option<ScmConnect>> = std::sync::Mutex::new(None);

fn scm_connect() -> Result<windows::Win32::System::Services::SC_HANDLE, i32> {
    use windows::Win32::System::Services::{OpenSCManagerW, SC_MANAGER_CONNECT};
    let mut held = SCM_CONNECT
        .lock()
        .unwrap_or_else(|poisoned| poisoned.into_inner());
    if let Some(cached) = held.as_ref() {
        return Ok(cached.0);
    }
    match unsafe { OpenSCManagerW(None, None, SC_MANAGER_CONNECT) } {
        Ok(handle) => {
            *held = Some(ScmConnect(handle));
            Ok(handle)
        }
        Err(error) => Err(service_error_code(error)),
    }
}

/// Drops a cached connect handle the SCM no longer recognises, so a service
/// database restart or a recycled handle cannot wedge every later read.
fn scm_connect_forget(stale: windows::Win32::System::Services::SC_HANDLE) {
    use windows::Win32::System::Services::CloseServiceHandle;
    let mut held = SCM_CONNECT
        .lock()
        .unwrap_or_else(|poisoned| poisoned.into_inner());
    if held.as_ref().is_some_and(|cached| cached.0 == stale) {
        let _ = unsafe { CloseServiceHandle(stale) };
        *held = None;
    }
}

// ERROR_INVALID_HANDLE: the only failure that says the cached manager, not the
// requested service, is unusable.
const SCM_HANDLE_REJECTED: i32 = 6;

/// Opens a service through the cached manager, reconnecting once if the handle
/// was recycled behind our back. Any other failure is the service's own and is
/// reported unchanged.
///
/// # Safety
/// `name` must point to a valid NUL-terminated UTF-16 service name.
unsafe fn scm_open_service(
    name: *const u16,
    access: u32,
) -> Result<windows::Win32::System::Services::SC_HANDLE, i32> {
    use windows::core::PCWSTR;
    for attempt in 0..2 {
        let manager = scm_connect()?;
        let code =
            match windows::Win32::System::Services::OpenServiceW(manager, PCWSTR(name), access) {
                Ok(service) => return Ok(service),
                Err(error) => service_error_code(error),
            };
        if attempt != 0 || code != SCM_HANDLE_REJECTED {
            return Err(code);
        }
        scm_connect_forget(manager);
    }
    Err(SCM_HANDLE_REJECTED)
}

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


unsafe fn scm_query_service_config(name: *const u16) -> Result<(u32, u32), i32> {
    use windows::Win32::System::Services::{
        CloseServiceHandle, QueryServiceConfigW, SERVICE_QUERY_CONFIG,
    };

    let service = scm_open_service(name, SERVICE_QUERY_CONFIG)?;
    let mut needed = 0u32;
    let first = QueryServiceConfigW(service, None, 0, &mut needed);
    let min_size = std::mem::size_of::<windows::Win32::System::Services::QUERY_SERVICE_CONFIGW>();
    let capacity = (needed as usize).max(min_size);
    let mut storage = vec![0usize; capacity.div_ceil(std::mem::size_of::<usize>())];
    let bytes = storage.len() * std::mem::size_of::<usize>();
    let result = if bytes <= u32::MAX as usize && (first.is_err() || needed as usize >= min_size) {
        QueryServiceConfigW(
            service,
            Some(
                storage
                    .as_mut_ptr()
                    .cast::<windows::Win32::System::Services::QUERY_SERVICE_CONFIGW>(),
            ),
            bytes as u32,
            &mut needed,
        )
    } else {
        Err(windows::core::Error::from_thread())
    };
    let config = result
        .map(|_| unsafe {
            let config = &*(storage
                .as_ptr()
                .cast::<windows::Win32::System::Services::QUERY_SERVICE_CONFIGW>());
            (config.dwServiceType.0, config.dwStartType.0)
        })
        .map_err(service_error_code);
    let _ = CloseServiceHandle(service);
    config
}

/// Queries the Windows Service Control Manager for a service start type.
///
/// # Safety
/// `name` must be a valid NUL-terminated UTF-16 service name; `start_type`
/// must point to writable aligned `u32` storage. If non-null, `error`
/// must point to writable aligned `i32` storage. The pointers must remain
/// valid throughout the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_query_service_start_type(
    name: *const u16,
    start_type: *mut u32,
    error: *mut i32,
) -> i32 {
    if name.is_null() || start_type.is_null() {
        if !error.is_null() {
            *error = 87;
        }
        return 0;
    }
    match scm_query_service_config(name) {
        Ok((_, value)) => {
            *start_type = value;
            if !error.is_null() {
                *error = 0;
            }
            1
        }
        Err(code) => {
            if !error.is_null() {
                *error = code;
            }
            0
        }
    }
}

/// Queries one live service or driver configuration without enumerating SCM.
///
/// # Safety
/// `name` must be a valid NUL-terminated UTF-16 service name. `service_type`
/// and `start_type` must point to writable aligned `u32` storage. If non-null,
/// `error` must point to writable aligned `i32` storage.
#[no_mangle]
pub unsafe extern "C" fn spanky_query_service_config(
    name: *const u16,
    service_type: *mut u32,
    start_type: *mut u32,
    error: *mut i32,
) -> i32 {
    if name.is_null() || service_type.is_null() || start_type.is_null() {
        if !error.is_null() {
            *error = 87;
        }
        return 0;
    }
    match scm_query_service_config(name) {
        Ok((kind, start)) => {
            *service_type = kind;
            *start_type = start;
            if !error.is_null() {
                *error = 0;
            }
            1
        }
        Err(code) => {
            if !error.is_null() {
                *error = code;
            }
            0
        }
    }
}

// The managed RegistryKey owns this handle; borrowing it preserves its view and access rights.
#[no_mangle]
unsafe extern "C" fn spanky_try_read_driver_registry_dword(
    key: HKEY,
    value_name: windows::core::PCWSTR,
    value: *mut i32,
) -> i32 {
    if key.is_invalid() || value_name.0.is_null() || value.is_null() {
        return 0;
    }
    let mut kind = REG_VALUE_TYPE::default();
    let mut data = 0i32;
    let mut size = std::mem::size_of::<i32>() as u32;
    let result = RegQueryValueExW(
        key,
        value_name,
        None,
        Some(&mut kind),
        Some((&mut data as *mut i32).cast()),
        Some(&mut size),
    );
    if result != ERROR_SUCCESS || kind != REG_DWORD || size != std::mem::size_of::<i32>() as u32 {
        return 0;
    }
    *value = data;
    1
}

#[no_mangle]
unsafe extern "C" fn spanky_try_read_service_registry_string(
    key: HKEY,
    value_name: windows::core::PCWSTR,
    output: *mut u16,
    capacity: u32,
) -> i32 {
    use windows::Win32::System::Registry::{RegQueryValueExW, REG_EXPAND_SZ, REG_SZ};
    if key.is_invalid() || value_name.0.is_null() || output.is_null() || capacity == 0 {
        return 0;
    }
    let mut kind = REG_VALUE_TYPE::default();
    let mut byte_len = 0u32;
    if RegQueryValueExW(
        key,
        value_name,
        None,
        Some(&mut kind),
        None,
        Some(&mut byte_len),
    ) != ERROR_SUCCESS
        || (kind != REG_SZ && kind != REG_EXPAND_SZ)
        || byte_len < 2
        || !byte_len.is_multiple_of(2)
        || byte_len > 64 * 1024
    {
        return 0;
    }
    let mut wide = vec![0u16; (byte_len as usize) / 2];
    if RegQueryValueExW(
        key,
        value_name,
        None,
        Some(&mut kind),
        Some(wide.as_mut_ptr().cast::<u8>()),
        Some(&mut byte_len),
    ) != ERROR_SUCCESS
        || (kind != REG_SZ && kind != REG_EXPAND_SZ)
    {
        return 0;
    }
    let units = ((byte_len as usize) / 2).min(wide.len());
    let wide = &wide[..units];
    let Some(end) = wide.iter().position(|value| *value == 0) else {
        return 0;
    };
    if end + 1 > capacity as usize {
        return 0;
    }
    std::ptr::copy_nonoverlapping(wide.as_ptr(), output, end + 1);
    1
}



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


/// Field bits accepted by `spanky_read_service_registry_utf8`.
const SERVICE_FIELD_IMAGE_PATH: u32 = 0x1;
const SERVICE_FIELD_TYPE: u32 = 0x2;
const SERVICE_FIELD_START: u32 = 0x4;
const SERVICE_FIELD_ENUM_COUNT: u32 = 0x8;
const SERVICE_FIELD_SERVICE_DLL: u32 = 0x10;
const SERVICE_FIELDS_ALLOWED: u32 = SERVICE_FIELD_IMAGE_PATH
    | SERVICE_FIELD_TYPE
    | SERVICE_FIELD_START
    | SERVICE_FIELD_ENUM_COUNT
    | SERVICE_FIELD_SERVICE_DLL;

/// Reads one string value, keeping "absent" and "present but empty" apart. The
/// driver-inventory helper collapses both to an empty string, which is fine for
/// a display column and wrong for a safety policy that treats a missing
/// `ImagePath` differently from a blank one.
unsafe fn reg_value_string(key: HKEY, name: PCWSTR, scratch: &mut Vec<u8>) -> Option<String> {
    if scratch.is_empty() {
        scratch.resize(1024, 0);
    }
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = scratch.len() as u32;
    let mut read = RegQueryValueExW(
        key,
        name,
        None,
        Some(&mut kind),
        Some(scratch.as_mut_ptr()),
        Some(&mut bytes),
    );
    if read != ERROR_SUCCESS {
        let mut needed = 0u32;
        if RegQueryValueExW(key, name, None, Some(&mut kind), None, Some(&mut needed))
            != ERROR_SUCCESS
            || needed > 64 * 1024
            || !needed.is_multiple_of(2)
        {
            return None;
        }
        scratch.resize(needed.max(2) as usize, 0);
        bytes = needed;
        read = RegQueryValueExW(
            key,
            name,
            None,
            Some(&mut kind),
            Some(scratch.as_mut_ptr()),
            Some(&mut bytes),
        );
        if read != ERROR_SUCCESS {
            return None;
        }
    }
    if kind != REG_SZ && kind != REG_EXPAND_SZ {
        return None;
    }
    let taken = (bytes as usize).min(scratch.len());
    if !taken.is_multiple_of(2) {
        return None;
    }
    // A zero-length REG_SZ is a present-but-empty value, not a missing one.
    if taken == 0 {
        return Some(String::new());
    }
    let units: Vec<u16> = scratch[..taken]
        .as_chunks::<2>()
        .0
        .iter()
        .map(|&pair| u16::from_le_bytes(pair))
        .take_while(|&unit| unit != 0)
        .collect();
    Some(clean_field(String::from_utf16_lossy(&units)))
}

unsafe fn reg_value_dword(key: HKEY, name: PCWSTR) -> Option<u32> {
    let mut kind = REG_VALUE_TYPE::default();
    let mut value = 0u32;
    let mut size = std::mem::size_of::<u32>() as u32;
    if RegQueryValueExW(
        key,
        name,
        None,
        Some(&mut kind),
        Some((&mut value as *mut u32).cast()),
        Some(&mut size),
    ) != ERROR_SUCCESS
        || kind != REG_DWORD
        || size != std::mem::size_of::<u32>() as u32
    {
        return None;
    }
    Some(value)
}

/// Encodes a string cell so absent, empty and a literal leading sigil stay
/// distinguishable on the wire: `-` absent, `~` present but empty, `^` escapes a
/// value that itself begins with a sigil.
fn service_string_cell(value: Option<String>) -> String {
    match value {
        None => "-".to_string(),
        Some(text) if text.is_empty() => "~".to_string(),
        Some(text) if text.starts_with(['-', '~', '^']) => format!("^{text}"),
        Some(text) => text,
    }
}

fn service_dword_cell(value: Option<u32>) -> String {
    match value {
        None => "-".to_string(),
        Some(number) => number.to_string(),
    }
}

/// Reads the requested configuration values of one service key as a single
/// six-column UTF-8 row: the echoed name, `ImagePath`, `Type`, `Start`,
/// `Enum\Count` and `Parameters\ServiceDll`. Only the fields named by `fields`
/// are queried, so a caller that wants `Start` pays one key open and one value
/// read instead of a managed `RegistryKey` chain. `-1` means no verdict and the
/// caller must fall back to managed reading.
///
/// # Safety
/// `service` must be null or a UTF-16 string of at most 255 units. `buffer` must
/// be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_service_registry_utf8(
    service: *const u16,
    fields: u32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use std::fmt::Write;
    use windows::Win32::System::Registry::{RegOpenKeyExW, HKEY_LOCAL_MACHINE};

    if service.is_null() || fields == 0 || fields & !SERVICE_FIELDS_ALLOWED != 0 {
        return -1;
    }
    // The name is concatenated into a registry path, so the separator and the
    // wildcard characters are refused before the open. A space is a legal part
    // of many real service key names, so only control characters are rejected.
    let mut units: Vec<u16> = Vec::with_capacity(64);
    let mut index = 0usize;
    loop {
        let unit = *service.add(index);
        if unit == 0 {
            break;
        }
        if index >= 255
            || unit < 0x20
            || unit == 0x7f
            || matches!(
                unit,
                0x5C | 0x2F | 0x3A | 0x2A | 0x3F | 0x22 | 0x3C | 0x3E | 0x7C
            )
        {
            return -1;
        }
        units.push(unit);
        index += 1;
    }
    if units.is_empty() || units.iter().all(|x| *x == 0x2E) || units.last().copied() == Some(0x20) {
        return -1;
    }
    let name = String::from_utf16_lossy(&units);
    let mut path = "SYSTEM\\CurrentControlSet\\Services\\".to_string();
    path.push_str(&name);
    let wide_path: Vec<u16> = path.encode_utf16().chain(std::iter::once(0)).collect();

    let mut key = HKEY::default();
    if RegOpenKeyExW(
        HKEY_LOCAL_MACHINE,
        PCWSTR(wide_path.as_ptr()),
        Some(0),
        KEY_READ,
        &mut key,
    )
    .is_err()
    {
        return -1;
    }

    let mut scratch = Vec::new();
    let mut image = None;
    let mut kind = None;
    let mut start = None;
    let mut enum_count = None;
    let mut dll = None;
    if fields & SERVICE_FIELD_IMAGE_PATH != 0 {
        image = reg_value_string(
            key,
            PCWSTR(windows::core::w!("ImagePath").as_ptr()),
            &mut scratch,
        );
    }
    if fields & SERVICE_FIELD_TYPE != 0 {
        kind = reg_value_dword(key, PCWSTR(windows::core::w!("Type").as_ptr()));
    }
    if fields & SERVICE_FIELD_START != 0 {
        start = reg_value_dword(key, PCWSTR(windows::core::w!("Start").as_ptr()));
    }
    if fields & SERVICE_FIELD_ENUM_COUNT != 0 {
        let wide_child: Vec<u16> = "Enum".encode_utf16().chain(std::iter::once(0)).collect();
        let mut sub = HKEY::default();
        if RegOpenKeyExW(
            key,
            PCWSTR(wide_child.as_ptr()),
            Some(0),
            KEY_READ,
            &mut sub,
        )
        .is_ok()
        {
            enum_count = reg_value_dword(sub, PCWSTR(windows::core::w!("Count").as_ptr()));
            let _ = RegCloseKey(sub);
        }
    }
    if fields & SERVICE_FIELD_SERVICE_DLL != 0 {
        let wide_child: Vec<u16> = "Parameters"
            .encode_utf16()
            .chain(std::iter::once(0))
            .collect();
        let mut sub = HKEY::default();
        if RegOpenKeyExW(
            key,
            PCWSTR(wide_child.as_ptr()),
            Some(0),
            KEY_READ,
            &mut sub,
        )
        .is_ok()
        {
            dll = reg_value_string(
                sub,
                PCWSTR(windows::core::w!("ServiceDll").as_ptr()),
                &mut scratch,
            );
            let _ = RegCloseKey(sub);
        }
    }
    let _ = RegCloseKey(key);

    let mut output = String::with_capacity(256);
    let _ = writeln!(
        output,
        "{name}\t{}\t{}\t{}\t{}\t{}",
        service_string_cell(image),
        service_dword_cell(kind),
        service_dword_cell(start),
        service_dword_cell(enum_count),
        service_string_cell(dll)
    );
    let bytes = output.as_bytes();
    let required = bytes.len().saturating_add(1);
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Returns service rows; null/zero capacity sizes and `-1` means inconclusive.
///
/// # Safety
/// A non-null, nonzero-capacity buffer must be writable for its stated length.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_service_catalog_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let text = match std::panic::catch_unwind(service_catalog::read_catalog) {
        Ok(Some(text)) => text,
        _ => return -1,
    };
    let bytes = text.as_bytes();
    let Some(required) = bytes.len().checked_add(1) else {
        return -1;
    };
    if required > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity == 0 {
        return required as isize;
    }
    if capacity < required {
        return -(required as isize);
    }
    // SAFETY: the caller guarantees `capacity` writable bytes at `buffer`, and
    // the branch above proves that `required`, including the terminator, fits.
    unsafe {
        std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
        *buffer.add(bytes.len()) = 0;
    }
    bytes.len() as isize
}

/// Returns raw `name\timagePath\n` rows for services whose registry `Start` is 2.
///
/// `-1` means no complete verdict; another negative value is the exact required
/// buffer size including its terminator. Image paths stay unexpanded so the
/// managed caller can apply the same filters and expansion as before.
///
/// # Safety
/// `buffer` must be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_auto_service_rows_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    std::panic::catch_unwind(|| {
        // SAFETY: the caller satisfies the pointer and buffer contract above.
        let Some(text) = service_catalog::read_auto_services() else {
            return -1;
        };
        unsafe { write_text(&text, buffer, capacity) }
    })
    .unwrap_or(-1)
}

/// Changes a Windows service start type (`0..=4`) using a dedicated SCM handle.
/// Returns `1` on success, `0` on Win32 error (writes `*out_error`), `-1` on invalid arguments.
///
/// # Safety
/// `name` must be a valid NUL-terminated UTF-16 service name and `out_error` null or writable.
#[no_mangle]
pub unsafe extern "C" fn spanky_change_service_start_type(
    name: *const u16,
    start_type: u32,
    out_error: *mut i32,
) -> i32 {
    use windows::Win32::System::Services::{
        ChangeServiceConfigW, CloseServiceHandle, OpenSCManagerW, OpenServiceW,
        ENUM_SERVICE_TYPE, SC_HANDLE, SC_MANAGER_CONNECT, SERVICE_CHANGE_CONFIG,
        SERVICE_ERROR, SERVICE_NO_CHANGE, SERVICE_START_TYPE,
    };

    const MAX_SERVICE_NAME_UNITS: usize = 256;
    const MAX_VALID_START_TYPE: u32 = 4; // SERVICE_DISABLED

    struct ScmHandleGuard(SC_HANDLE);
    impl Drop for ScmHandleGuard {
        fn drop(&mut self) {
            if !self.0.is_invalid() {
                // SAFETY: The guard exclusively owns this SCM/service handle.
                let _ = unsafe { CloseServiceHandle(self.0) };
            }
        }
    }

    std::panic::catch_unwind(|| {
        if !out_error.is_null() {
            *out_error = 0;
        }
        if start_type > MAX_VALID_START_TYPE {
            return -1;
        }
        let Some(units) = crate::read_bounded_utf16_units(name, MAX_SERVICE_NAME_UNITS) else {
            return -1;
        };
        if units.is_empty() {
            return -1;
        }
        let mut wide_name = Vec::with_capacity(units.len() + 1);
        wide_name.extend_from_slice(&units);
        wide_name.push(0);

        // Mutating paths intentionally open a dedicated SCM handle instead of
        // reusing the read-only cached connect handle.
        let scm = match OpenSCManagerW(None, None, SC_MANAGER_CONNECT) {
            Ok(handle) => ScmHandleGuard(handle),
            Err(error) => {
                if !out_error.is_null() {
                    *out_error = service_error_code(error);
                }
                return 0;
            }
        };
        let service = match OpenServiceW(scm.0, PCWSTR(wide_name.as_ptr()), SERVICE_CHANGE_CONFIG) {
            Ok(handle) => ScmHandleGuard(handle),
            Err(error) => {
                if !out_error.is_null() {
                    *out_error = service_error_code(error);
                }
                return 0;
            }
        };
        match ChangeServiceConfigW(
            service.0,
            ENUM_SERVICE_TYPE(SERVICE_NO_CHANGE),
            SERVICE_START_TYPE(start_type),
            SERVICE_ERROR(SERVICE_NO_CHANGE),
            None,
            None,
            None,
            None,
            None,
            None,
            None,
        ) {
            Ok(()) => 1,
            Err(error) => {
                if !out_error.is_null() {
                    *out_error = service_error_code(error);
                }
                0
            }
        }
    })
    .unwrap_or(-1)
}

#[cfg(test)]
mod change_start_type_tests {
    use super::spanky_change_service_start_type;

    #[test]
    fn rejects_invalid_arguments_and_reports_win32_error_for_missing_service() {
        let mut err = -1;
        assert_eq!(
            unsafe { spanky_change_service_start_type(std::ptr::null(), 3, &mut err) },
            -1
        );
        let empty = [0u16];
        assert_eq!(
            unsafe { spanky_change_service_start_type(empty.as_ptr(), 3, &mut err) },
            -1
        );
        let missing: Vec<u16> = "__SpankyNonExistentSvc42__"
            .encode_utf16()
            .chain(std::iter::once(0))
            .collect();
        assert_eq!(
            unsafe { spanky_change_service_start_type(missing.as_ptr(), 99, &mut err) },
            -1
        );
        let rc = unsafe { spanky_change_service_start_type(missing.as_ptr(), 3, &mut err) };
        assert_eq!(rc, 0);
        // ERROR_SERVICE_DOES_NOT_EXIST (1060) or ERROR_ACCESS_DENIED (5) when non-elevated.
        assert!(
            err == 1060 || err == 5,
            "expected Win32 error 1060 or 5, got {err}"
        );
    }
}
