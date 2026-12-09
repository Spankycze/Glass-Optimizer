//! The scheduler connection every entry point shares: the COM apartment, the
//! `Schedule.Service` instance and one action against an addressed folder.

use windows::core::BSTR;
use windows::Win32::System::Com::{CLSIDFromProgID, CoCreateInstance, CLSCTX_INPROC_SERVER};
use windows::Win32::System::TaskScheduler::{ITaskFolder, ITaskService};
use windows::Win32::System::Variant::VARIANT;

use crate::cim_read::ComApartment;

/// Empty variant, which is what `Connect()` with no arguments passes for the
/// server, user, domain and password.
pub(super) fn variant_empty() -> VARIANT {
    unsafe { core::mem::zeroed() }
}

pub(super) fn cancelled(cancel: *const i32) -> bool {
    !cancel.is_null() && unsafe { std::ptr::read_volatile(cancel) } != 0
}

/// Connects to the local Task Scheduler, keeping the COM apartment alive for the
/// returned service.
///
/// Resolved from the ProgID rather than a compiled-in CLSID: that is exactly what
/// the managed reader did through `Type.GetTypeFromProgID`, and the scheduler
/// class is registered under that ProgID rather than the header constant, which is
/// not present in this machine's registry at all.
pub(super) fn connect() -> Option<(ComApartment, ITaskService)> {
    let _apartment = ComApartment::initialize()?;
    let progid: Vec<u16> = "Schedule.Service"
        .encode_utf16()
        .chain(std::iter::once(0))
        .collect();
    let clsid = unsafe { CLSIDFromProgID(windows::core::PCWSTR(progid.as_ptr())) }.ok()?;
    let service: ITaskService =
        unsafe { CoCreateInstance(&clsid, None, CLSCTX_INPROC_SERVER) }.ok()?;
    let (server, user, domain, password) = (
        variant_empty(),
        variant_empty(),
        variant_empty(),
        variant_empty(),
    );
    unsafe { service.Connect(&server, &user, &domain, &password) }.ok()?;
    Some((_apartment, service))
}

/// Runs one action against a folder addressed by a `/TN`-style path. The
/// apartment outlives the action because every returned interface belongs to it.
pub(super) fn with_folder<T>(
    folder_path: &str,
    action: impl FnOnce(&ITaskFolder) -> windows::core::Result<T>,
) -> i32 {
    let Some((_apartment, service)) = connect() else {
        return 87;
    };
    let folder = match unsafe { service.GetFolder(&BSTR::from(folder_path)) } {
        Ok(folder) => folder,
        Err(error) => return error.code().0,
    };
    match action(&folder) {
        Ok(_) => 0,
        Err(error) => error.code().0,
    }
}
