//! Task Scheduler inventory and the task mutations, through typed COM interfaces.
//!
//! The managed walk drove every property through `dynamic`, so each `Path`,
//! `Enabled` and `Xml` read paid a DLR binder lookup plus an
//! `IDispatch::GetIDsOfNames` round-trip before the COM call itself. The typed
//! interfaces here call the vtable slot directly, every collection is drained
//! through `IEnumVARIANT` in chunks instead of one `Item` dispatch per entry,
//! and the task XML is scanned inside the BSTR the scheduler already allocated,
//! so a full task definition never becomes a managed string.
//!
//! The inventory path writes nothing: only `Connect`, `GetFolder`, `GetTasks`,
//! `GetFolders`, enumeration, `Path`, `Enabled`, `State`, `NextRunTime`,
//! `LastRunTime` and `Xml` are called. The entry
//! points below reach the same scheduler through the interfaces `schtasks.exe`
//! uses, so registering, removing, enabling and reading back a task no longer
//! needs a process, and a refused call carries an HRESULT instead of an exit code.

use std::fmt::Write as _;

use windows::core::{Interface, BSTR};
use windows::Win32::Foundation::{VARIANT_BOOL, VARIANT_FALSE, VARIANT_TRUE};
use windows::Win32::System::Com::{CLSIDFromProgID, CoCreateInstance, CLSCTX_INPROC_SERVER};
use windows::Win32::System::Ole::IEnumVARIANT;
use windows::Win32::System::TaskScheduler::{
    IRegisteredTask, ITaskFolder, ITaskService, TASK_LOGON_NONE, TASK_STATE_RUNNING,
};
use windows::Win32::System::Variant::{VariantClear, VARIANT, VT_DISPATCH, VT_UNKNOWN};

use crate::cim_read::ComApartment;
use crate::reg_values::cell;

/// Empty variant, which is what `Connect()` with no arguments passes for the
/// server, user, domain and password.
fn variant_empty() -> VARIANT {
    unsafe { core::mem::zeroed() }
}

fn cancelled(cancel: *const i32) -> bool {
    !cancel.is_null() && unsafe { std::ptr::read_volatile(cancel) } != 0
}

/// Recovers an entry interface from a variant the enumerator filled. The local
/// scheduler hands out `VT_UNKNOWN`; `VT_DISPATCH` is accepted too so a server
/// that enumerates dispatch entries still yields a verdict.
fn cast_slot<T: Interface>(slot: &VARIANT) -> Option<T> {
    unsafe {
        match slot.Anonymous.Anonymous.vt {
            VT_UNKNOWN => slot
                .Anonymous
                .Anonymous
                .Anonymous
                .punkVal
                .as_ref()?
                .cast()
                .ok(),
            VT_DISPATCH => slot
                .Anonymous
                .Anonymous
                .Anonymous
                .pdispVal
                .as_ref()?
                .cast()
                .ok(),
            _ => None,
        }
    }
}

/// Drives one collection through its enumerator.
///
/// Every variant the enumerator filled is released before returning, including
/// slots left unprocessed after a failure: `VARIANT` has no destructor, so a
/// skipped slot would leak one reference per task on every poll.
fn enumerate<F>(enumerator: IEnumVARIANT, cancel: *const i32, mut on_slot: F) -> Option<()>
where
    F: FnMut(&VARIANT) -> Option<()>,
{
    let mut chunk: Vec<VARIANT> = (0..ENUM_CHUNK).map(|_| variant_empty()).collect();
    loop {
        if cancelled(cancel) {
            return None;
        }
        let mut fetched = 0u32;
        let status = unsafe { enumerator.Next(&mut chunk, &mut fetched) };
        let mut failed = status.is_err();
        for slot in chunk.iter_mut().take(fetched as usize) {
            if !failed && !cancelled(cancel) {
                failed = on_slot(slot).is_none();
            }
            unsafe {
                let _ = VariantClear(slot);
            }
        }
        if failed {
            return None;
        }
        // A short batch is the enumerator's end-of-sequence signal.
        if (fetched as usize) < ENUM_CHUNK {
            return Some(());
        }
    }
}

/// `TASK_CREATE_OR_UPDATE`: replace the definition when the name exists and
/// create it otherwise, which is what `schtasks /Create /F` does.
const TASK_CREATE_OR_UPDATE: i32 = 0x0000_0006;

/// HRESULT the scheduler answers for a task or folder that is not registered.
/// A caller that only tolerates absence needs to distinguish it from a refused
/// read, because `schtasks` reported both as a non-zero exit.
pub const SCHED_E_NOT_FOUND: i32 = 0x8007_0490u32 as i32;

/// HRESULT from the scheduler headers for a task that was never registered.
const SCHED_E_TASK_NOT_FOUND: i32 = 0x8004_1325u32 as i32;

/// Win32 `ERROR_FILE_NOT_FOUND` as an HRESULT. Measured on this machine: this is
/// what `ITaskFolder::GetTask` and `ITaskFolder::DeleteTask` actually answer for
/// a name the scheduler never registered, and `ITaskService::GetFolder` answers
/// it for a folder that does not exist. The task store is a directory of XML
/// documents, so the missing object surfaces as a missing file rather than as
/// the header constant, which the shipped library never matched.
const WIN32_FILE_NOT_FOUND: i32 = 0x8007_0002u32 as i32;

/// Win32 `ERROR_PATH_NOT_FOUND` as an HRESULT: the folder half of a `/TN` name is
/// not registered, so no task can live under it. The managed reader has counted
/// this as absence all along, so the native reader has to as well or the two
/// disagree about the same row.
const WIN32_PATH_NOT_FOUND: i32 = 0x8007_0003u32 as i32;

/// `SCHED_E_UNKNOWN_OBJECT` from the scheduler headers: the object behind the
/// name cannot be resolved. Already an accepted absence on the managed side.
const SCHED_E_UNKNOWN_OBJECT: i32 = 0x8004_130Fu32 as i32;

/// Tells "this name is not registered" from "the scheduler refused to answer".
///
/// A folder that does not exist can hold no task, so its `GetFolder` failure is
/// absence as much as a failed `GetTask` is. Access denied, an unreachable
/// service and every other failure stay outside this set so a caller keeps its
/// own path instead of concluding that a task it cannot see is missing.
///
/// This is the READ superset: it answers "may this row be left out of the
/// inventory". The managed side keeps it in
/// `src/SpankyhoOptimizer/Services/TaskSchedulerComService.cs`
/// (`IsMissingTaskError`), which the batched runtime reader compares these raw
/// scheduler HRESULTs against; a code listed on only one side silently drops the
/// whole batch to the live COM reader. The two codes this file added in this batch
/// (`ERROR_PATH_NOT_FOUND`, `SCHED_E_UNKNOWN_OBJECT`) were already accepted absences
/// on the managed read path, and `SCHED_E_NOT_FOUND`/`SCHED_E_TASK_NOT_FOUND` were
/// already in this function before it, so the released export behavior does not
/// change.
///
/// Destructive managed decisions do NOT read this set: they use the narrower
/// `IsProvablyAbsentTaskError` trio, because a scheduler that answers the generic
/// `ERROR_NOT_FOUND` may be answering about an unreached folder or a stale collection
/// entry rather than about the task.
fn is_absence(code: i32) -> bool {
    code == WIN32_FILE_NOT_FOUND
        || code == WIN32_PATH_NOT_FOUND
        || code == SCHED_E_NOT_FOUND
        || code == SCHED_E_TASK_NOT_FOUND
        || code == SCHED_E_UNKNOWN_OBJECT
}

/// Connects to the local Task Scheduler, keeping the COM apartment alive for the
/// returned service.
///
/// Resolved from the ProgID rather than a compiled-in CLSID: that is exactly what
/// the managed reader did through `Type.GetTypeFromProgID`, and the scheduler
/// class is registered under that ProgID rather than the header constant, which is
/// not present in this machine's registry at all.
fn connect() -> Option<(ComApartment, ITaskService)> {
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

mod enable;
mod inventory;
mod runtime;
mod select;
mod xml;

#[cfg(test)]
mod tests;

use inventory::ENUM_CHUNK;

pub use enable::set_enabled_checked;
pub use inventory::read_inventory;
pub use runtime::runtime_rows;
pub use select::{delete, register_from_xml, set_enabled, state};
pub use xml::{xml, xml_batch, XmlOutcome};
