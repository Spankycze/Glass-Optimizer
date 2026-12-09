use crate::event_log;

pub(crate) fn service_error_code(error: windows::core::Error) -> i32 {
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
pub(crate) unsafe fn scm_open_service(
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
