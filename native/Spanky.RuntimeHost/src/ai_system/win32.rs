use std::io;
use std::time::{Duration, Instant};

use crate::ai_system_win32::wide;
use crate::cancel::{CancellationToken, WaitOutcome};

use super::util::ensure_active;
use super::SERVICE_STOP_TIMEOUT;

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub(super) struct ServiceStatus {
    pub(super) service_type: u32,
    pub(super) current_state: u32,
    pub(super) controls_accepted: u32,
    pub(super) win32_exit_code: u32,
    pub(super) service_specific_exit_code: u32,
    pub(super) check_point: u32,
    pub(super) wait_hint: u32,
}

pub(super) const SC_MANAGER_CONNECT: u32 = 0x0001;

pub(super) const SERVICE_QUERY_STATUS: u32 = 0x0004;

pub(super) const SERVICE_START: u32 = 0x0010;

pub(super) const SERVICE_STOP: u32 = 0x0020;

pub(super) const SERVICE_ACCEPT_STOP: u32 = 0x0001;

pub(super) const SERVICE_CONTROL_STOP: u32 = 0x0001;

pub(super) const SERVICE_STOPPED: u32 = 1;

pub(super) const SERVICE_RUNNING: u32 = 4;

pub(super) struct ServiceHandle(isize);

impl Drop for ServiceHandle {
    fn drop(&mut self) {
        // SAFETY: Handle pochází z OpenServiceW a je uvolněn právě jednou.
        if self.0 != 0 {
            unsafe { CloseServiceHandle(self.0) };
        }
    }
}

#[link(name = "advapi32")]
unsafe extern "system" {
    pub(super) fn OpenSCManagerW(machine: *const u16, database: *const u16, access: u32) -> isize;
    pub(super) fn OpenServiceW(manager: isize, name: *const u16, access: u32) -> isize;
    pub(super) fn CloseServiceHandle(handle: isize) -> i32;
    pub(super) fn QueryServiceStatus(handle: isize, status: *mut ServiceStatus) -> i32;
    pub(super) fn ControlService(handle: isize, control: u32, status: *mut ServiceStatus) -> i32;
    pub(super) fn StartServiceW(handle: isize, count: u32, arguments: *const *const u16) -> i32;
}

pub(super) struct ScManager(isize);

impl Drop for ScManager {
    fn drop(&mut self) {
        // SAFETY: Handle pochází z OpenSCManagerW a je uvolněn právě jednou.
        if self.0 != 0 {
            unsafe { CloseServiceHandle(self.0) };
        }
    }
}

pub(super) fn open_service(name: &str) -> io::Result<(ScManager, ServiceHandle)> {
    let manager = unsafe { OpenSCManagerW(std::ptr::null(), std::ptr::null(), SC_MANAGER_CONNECT) };
    if manager == 0 {
        return Err(io::Error::last_os_error());
    }
    let manager = ScManager(manager);
    let name = wide(name);
    let handle = unsafe {
        OpenServiceW(
            manager.0,
            name.as_ptr(),
            SERVICE_QUERY_STATUS | SERVICE_START | SERVICE_STOP,
        )
    };
    if handle == 0 {
        return Err(io::Error::last_os_error());
    }
    Ok((manager, ServiceHandle(handle)))
}

pub(super) fn query_service_status(name: &str) -> io::Result<ServiceStatus> {
    let (_manager, service) = open_service(name)?;
    query_status_handle(&service)
}

pub(super) fn query_status_handle(service: &ServiceHandle) -> io::Result<ServiceStatus> {
    let mut status = ServiceStatus::default();
    let ok = unsafe { QueryServiceStatus(service.0, &mut status) };
    if ok == 0 {
        return Err(io::Error::last_os_error());
    }
    Ok(status)
}

pub(super) fn stop_service(name: &str, token: &CancellationToken) -> io::Result<()> {
    ensure_active(token)?;
    let (_manager, service) = open_service(name)?;
    ensure_active(token)?;
    let mut status = ServiceStatus::default();
    let ok = unsafe { ControlService(service.0, SERVICE_CONTROL_STOP, &mut status) };
    if ok == 0 {
        return Err(io::Error::last_os_error());
    }
    wait_for_service_state(&service, SERVICE_STOPPED, token, SERVICE_STOP_TIMEOUT)
}

pub(super) fn start_service(name: &str, token: &CancellationToken) -> io::Result<()> {
    ensure_active(token)?;
    let (_manager, service) = open_service(name)?;
    ensure_active(token)?;
    let ok = unsafe { StartServiceW(service.0, 0, std::ptr::null()) };
    if ok == 0 {
        return Err(io::Error::last_os_error());
    }
    wait_for_service_state(&service, SERVICE_RUNNING, token, SERVICE_STOP_TIMEOUT)
}

pub(super) fn wait_for_service_state(
    service: &ServiceHandle,
    wanted: u32,
    token: &CancellationToken,
    timeout: Duration,
) -> io::Result<()> {
    let deadline = Instant::now() + timeout;
    loop {
        ensure_active(token)?;
        if query_status_handle(service)?.current_state == wanted {
            return Ok(());
        }
        if Instant::now() >= deadline {
            return Err(io::Error::new(
                io::ErrorKind::TimedOut,
                "služba nepotvrdila požadovaný stav v limitu",
            ));
        }
        if token.sleep(Duration::from_millis(100)) == WaitOutcome::Cancelled {
            return Err(io::Error::new(
                io::ErrorKind::Interrupted,
                "čekání na službu bylo zrušeno",
            ));
        }
    }
}
