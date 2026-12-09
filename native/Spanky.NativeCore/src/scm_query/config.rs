use super::*;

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
