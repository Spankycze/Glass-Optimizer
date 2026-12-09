//! The single-name entry points: register, delete, state and enable one task
//! addressed by a `/TN`-style name.

use windows::core::BSTR;
use windows::Win32::Foundation::{VARIANT_FALSE, VARIANT_TRUE};
use windows::Win32::System::TaskScheduler::TASK_LOGON_NONE;

use super::absence::is_absence;
use super::connection::{connect, variant_empty, with_folder};
use super::names::split_name;

/// `TASK_CREATE_OR_UPDATE`: replace the definition when the name exists and
/// create it otherwise, which is what `schtasks /Create /F` does.
const TASK_CREATE_OR_UPDATE: i32 = 0x0000_0006;

/// Registers or replaces one task from an XML definition. An unusable argument
/// yields `87`; a missing parent folder yields the scheduler error, so the
/// caller's `schtasks` fallback still runs.
pub unsafe fn register_from_xml(name: *const u16, xml: *const u16) -> i32 {
    let Some(name) = crate::read_bounded_utf16(name, 260) else {
        return 87;
    };
    let Some(xml) = crate::read_bounded_utf16(xml, 4 * 1024 * 1024) else {
        return 87;
    };
    let Some((folder_path, leaf)) = split_name(&name) else {
        return 87;
    };
    with_folder(folder_path, |folder| {
        // `ITaskFolder::RegisterTask` is the XML entry point of the interface; the
        // definition carries its own principal, so no user, password or security
        // descriptor is supplied, exactly as `/Create /F /XML` behaves.
        unsafe {
            folder.RegisterTask(
                &BSTR::from(leaf),
                &BSTR::from(xml),
                TASK_CREATE_OR_UPDATE,
                &variant_empty(),
                &variant_empty(),
                TASK_LOGON_NONE,
                &variant_empty(),
            )
        }
    })
}

/// Removes one task. For compatibility, `0` also covers the whole read-absence
/// set from [`is_absence`], including generic not-found statuses that do not
/// prove the task is absent. Callers requiring confirmed removal must read back
/// through the narrower XML absence verdict; zero alone is not that proof.
pub unsafe fn delete(name: *const u16) -> i32 {
    let Some(name) = crate::read_bounded_utf16(name, 260) else {
        return 87;
    };
    let Some((folder_path, leaf)) = split_name(&name) else {
        return 87;
    };
    let status = with_folder(folder_path, |folder| unsafe {
        folder.DeleteTask(&BSTR::from(leaf), 0)
    });
    if is_absence(status) {
        0
    } else {
        status
    }
}

/// Reads one task as `bit0` registered and `bit1` enabled. `None` means no
/// verdict. Zero uses the wide inventory-read absence set, not proof suitable
/// for authorizing an overwrite or confirming removal. Such callers must use
/// an XML read with the narrow provable-absence classification instead.
pub unsafe fn state(name: *const u16) -> Option<i32> {
    let name = crate::read_bounded_utf16(name, 260)?;
    let (folder_path, leaf) = split_name(&name)?;
    let (_apartment, service) = connect()?;
    let folder = match unsafe { service.GetFolder(&BSTR::from(folder_path)) } {
        Ok(folder) => folder,
        // A folder the scheduler does not have cannot hold the task, and
        // `is_absence` only accepts the not-found codes, so this stays a
        // verdict about registration rather than a guess about access.
        Err(error) if is_absence(error.code().0) => return Some(0),
        Err(_) => return None,
    };
    match unsafe { folder.GetTask(&BSTR::from(leaf)) } {
        Ok(task) => Some(1 | (i32::from(unsafe { task.Enabled() }.ok()?.0 != 0) << 1)),
        Err(error) if is_absence(error.code().0) => Some(0),
        Err(_) => None,
    }
}

/// Enables or disables one task, which is what `schtasks /Change /TN <name>
/// /Enable` and `/Disable` do: `IRegisteredTask::SetEnabled` is the same vtable
/// slot, so no definition is rewritten and the principal, triggers and actions
/// keep the bytes the scheduler already stored.
///
/// Unlike [`delete`], a name the scheduler never registered is reported as
/// `SCHED_E_NOT_FOUND` rather than folded into success: the callers back this
/// write with a state read, and an absent task is not the state they asked for.
/// The write is still idempotent - enabling an enabled task answers `0`.
pub unsafe fn set_enabled(name: *const u16, enabled: bool) -> i32 {
    let Some(name) = crate::read_bounded_utf16(name, 260) else {
        return 87;
    };
    let Some((folder_path, leaf)) = split_name(&name) else {
        return 87;
    };
    with_folder(folder_path, |folder| unsafe {
        let task = folder.GetTask(&BSTR::from(leaf))?;
        task.SetEnabled(if enabled { VARIANT_TRUE } else { VARIANT_FALSE })
    })
}
