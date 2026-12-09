use super::*;

use windows::core::PCWSTR;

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
mod change_start_type_tests;
