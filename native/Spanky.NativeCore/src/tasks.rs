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
use windows::Win32::Foundation::{VARIANT_FALSE, VARIANT_TRUE};
use windows::Win32::System::Com::{CLSIDFromProgID, CoCreateInstance, CLSCTX_INPROC_SERVER};
use windows::Win32::System::Ole::IEnumVARIANT;
use windows::Win32::System::TaskScheduler::{
    IRegisteredTask, ITaskFolder, ITaskService, TASK_LOGON_NONE, TASK_STATE_RUNNING,
};
use windows::Win32::System::Variant::{VariantClear, VARIANT, VT_DISPATCH, VT_UNKNOWN};

use crate::cim_read::ComApartment;
use crate::reg_values::cell;

/// `TASK_HIDDEN`, matching the flag the managed walk passed to `GetTasks`.
const TASK_HIDDEN: i32 = 1;

/// Largest number of encoded rows. A key that cannot finish must not return a
/// truncated inventory, because a partial task list would look complete.
const MAX_TASKS: usize = 8192;

/// Folder nesting the stack walk tolerates before it refuses a verdict.
const MAX_DEPTH: usize = 64;

/// Byte ceiling for the encoded rows.
const MAX_OUTPUT_BYTES: usize = 2 * 1024 * 1024;

/// Entries taken per `IEnumVARIANT::Next` call. Measured over 188 tasks: 64 is
/// as fast as a batch covering the whole tree and faster than 16.
const ENUM_CHUNK: usize = 64;

const OPEN_COMMAND: [u16; 9] = [
    b'<' as u16,
    b'C' as u16,
    b'o' as u16,
    b'm' as u16,
    b'm' as u16,
    b'a' as u16,
    b'n' as u16,
    b'd' as u16,
    b'>' as u16,
];

const CLOSE_COMMAND: [u16; 10] = [
    b'<' as u16,
    b'/' as u16,
    b'C' as u16,
    b'o' as u16,
    b'm' as u16,
    b'm' as u16,
    b'a' as u16,
    b'n' as u16,
    b'd' as u16,
    b'>' as u16,
];

const BOOT_TRIGGER: [u16; 12] = [
    b'<' as u16,
    b'B' as u16,
    b'o' as u16,
    b'o' as u16,
    b't' as u16,
    b'T' as u16,
    b'r' as u16,
    b'i' as u16,
    b'g' as u16,
    b'g' as u16,
    b'e' as u16,
    b'r' as u16,
];

const LOGON_TRIGGER: [u16; 13] = [
    b'<' as u16,
    b'L' as u16,
    b'o' as u16,
    b'g' as u16,
    b'o' as u16,
    b'n' as u16,
    b'T' as u16,
    b'r' as u16,
    b'i' as u16,
    b'g' as u16,
    b'g' as u16,
    b'e' as u16,
    b'r' as u16,
];

/// ASCII case folding over a UTF-16 unit, matching `OrdinalIgnoreCase`: only
/// A-Z folds, so characters such as `@` and `` ` `` stay distinct.
fn fold(unit: u16) -> u16 {
    if (0x41..=0x5A).contains(&unit) {
        unit + 0x20
    } else {
        unit
    }
}

/// Index of the first `marker` at or after `from`, mirroring `IndexOf` with
/// `OrdinalIgnoreCase`.
fn find_marker(text: &[u16], marker: &[u16], from: usize) -> Option<usize> {
    if marker.is_empty() || text.len() < marker.len() {
        return None;
    }
    let last = text.len() - marker.len();
    (from.min(last)..=last).find(|&start| {
        text[start..start + marker.len()]
            .iter()
            .zip(marker)
            .all(|(unit, byte)| fold(*unit) == fold(*byte))
    })
}

/// Case-insensitive `Contains` for an ASCII marker.
fn contains_marker(text: &[u16], marker: &[u16]) -> bool {
    find_marker(text, marker, 0).is_some()
}

/// Returns `true` when the definition declares a boot or logon trigger and the
/// raw (still HTML-encoded) `<Command>` body. The caller decodes and expands it
/// so the entity handling stays the single managed implementation.
fn startup_command(xml: &[u16]) -> (bool, Option<String>) {
    let startup = contains_marker(xml, &BOOT_TRIGGER) || contains_marker(xml, &LOGON_TRIGGER);
    if !startup {
        return (false, None);
    }
    let Some(open) = find_marker(xml, &OPEN_COMMAND, 0) else {
        return (true, None);
    };
    let start = open + OPEN_COMMAND.len();
    let Some(end) = find_marker(xml, &CLOSE_COMMAND, start) else {
        return (true, None);
    };
    // An empty or inverted body yields no executable, exactly as the managed
    // reader reported `null` for it.
    if end <= start {
        return (true, None);
    }
    (true, Some(String::from_utf16_lossy(&xml[start..end])))
}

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

/// Emits one task row. `None` means no verdict rather than a skipped task; only
/// an empty path yields no row and still counts as read.
fn emit_task(
    task: &IRegisteredTask,
    enrich: bool,
    rows: &mut String,
    encoded: &mut usize,
) -> Option<()> {
    // The path is what the caller keys on, so an unreadable one is not a
    // skipped row but a missing verdict.
    let path = unsafe { task.Path() }.ok()?;
    let enabled = unsafe { task.Enabled() }.ok()?;
    let text: &[u16] = &path;
    if text.is_empty() {
        // The managed reader skipped such entries rather than inventing a
        // path for them, so an empty path carries no row.
        return Some(());
    }
    let (startup, command) = if enrich {
        match unsafe { task.Xml() } {
            Ok(xml) => startup_command(&xml),
            Err(_) => return None,
        }
    } else {
        (false, None)
    };
    let _ = writeln!(
        rows,
        "{}\t{}\t{}\t{}",
        cell(Some(String::from_utf16_lossy(text))),
        i32::from(enabled.0 != 0),
        i32::from(startup),
        cell(command),
    );
    *encoded += 1;
    if *encoded > MAX_TASKS || rows.len() > MAX_OUTPUT_BYTES {
        return None;
    }
    Some(())
}

/// Encodes every task in one folder as `path\tenabled\tstartup\tcommand` rows
/// and recurses into its subfolders.
///
/// A task that cannot be read or an exhausted limit aborts the whole inventory
/// rather than publishing a shorter list, because the caller treats the list as
/// the complete set of scheduled tasks.
fn walk_folder(
    folder: &ITaskFolder,
    enrich: bool,
    depth: usize,
    rows: &mut String,
    encoded: &mut usize,
    cancel: *const i32,
) -> Option<()> {
    if depth > MAX_DEPTH {
        return None;
    }
    let tasks = unsafe { folder.GetTasks(TASK_HIDDEN) }.ok()?;
    let enumerator: IEnumVARIANT = unsafe { tasks._NewEnum() }.ok()?.cast().ok()?;
    enumerate(enumerator, cancel, |slot| {
        let task = cast_slot::<IRegisteredTask>(slot)?;
        emit_task(&task, enrich, rows, encoded)
    })?;

    let children = unsafe { folder.GetFolders(0) }.ok()?;
    let child_enumerator: IEnumVARIANT = unsafe { children._NewEnum() }.ok()?.cast().ok()?;
    enumerate(child_enumerator, cancel, |slot| {
        let child = cast_slot::<ITaskFolder>(slot)?;
        walk_folder(&child, enrich, depth + 1, rows, encoded, cancel)
    })
}

/// Reads the whole task tree of the local machine as tab-separated rows.
///
/// `None` means no verdict: COM could not be initialized, the scheduler could
/// not be reached, a task or folder could not be read, cancellation was
/// requested, or a bound was exceeded. `cancel` is an optional pointer to an
/// `i32` flag polled per entry and per batch.
pub fn read_inventory(enrich: bool, cancel: *const i32) -> Option<String> {
    let (_apartment, service) = connect()?;
    let root = unsafe { service.GetFolder(&BSTR::from("\\")) }.ok()?;

    let mut rows = String::new();
    let mut encoded = 0usize;
    walk_folder(&root, enrich, 1, &mut rows, &mut encoded, cancel)?;
    Some(rows)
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

/// Splits a `schtasks /TN` name into the folder to open and the leaf to act on.
/// `Task` and `\Task` both address the root folder, `\ASUS\Agent` addresses the
/// leaf `Agent` inside `\ASUS`.
fn split_name(name: &str) -> Option<(&str, &str)> {
    let trimmed = name.trim();
    if trimmed.is_empty() {
        return None;
    }
    match trimmed.rfind('\\') {
        Some(position) if position + 1 < trimmed.len() => {
            let folder = &trimmed[..position];
            Some((
                if folder.is_empty() { "\\" } else { folder },
                &trimmed[position + 1..],
            ))
        }
        _ => Some(("\\", trimmed.trim_start_matches('\\'))),
    }
}

/// Runs one action against a folder addressed by a `/TN`-style path. The
/// apartment outlives the action because every returned interface belongs to it.
fn with_folder<T>(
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

/// Removes one task. `0` also covers "already gone", which the callers treat as
/// success the same way `schtasks /Delete /F` does: a name the scheduler never
/// registered and a name under a folder it does not have both answer a not-found
/// code, and neither leaves anything for the caller to clean up.
///
/// The fold uses [`is_absence`], the read superset. Two of its codes
/// (`ERROR_PATH_NOT_FOUND`, `SCHED_E_UNKNOWN_OBJECT`) joined that set in this batch
/// and therefore newly answer `0` here instead of a raw refusal; both belong to the
/// narrower trio the managed delete path (`IsProvablyAbsentTaskError`) has always
/// accepted as provable absence, so no managed caller is authorized by a code it
/// would not have removed for. `SCHED_E_NOT_FOUND` and `SCHED_E_TASK_NOT_FOUND` were
/// already folded here before this batch and stay folded: this is the released export
/// behavior, and changing it would alter what a published export answers.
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

/// Reads one task as `bit0` registered and `bit1` enabled. The scheduler answers
/// a name it never registered with a not-found code, which is the absence the
/// caller needs to tell apart from a refused read; `None` is only the latter.
///
/// "Not registered" here is [`is_absence`] again, the read superset: `SCHED_E_NOT_FOUND`
/// and `SCHED_E_TASK_NOT_FOUND` already answered `0` before this batch and stay, and the
/// two codes the batch added answer `0` now instead of the "no verdict" the caller used
/// to get. No managed caller authorizes a removal or an overwrite from this bit: the
/// readers either fall through to the COM path when it answers unregistered
/// (`TaskSchedulerComService.GetEnabled`) or fail closed, and the destructive decisions
/// are made on the XML verdict through `IsProvablyAbsentTaskError` instead.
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

/// Bytes of one row the batched runtime read writes: `i32` status, `u32` flags
/// and the two `DATE` values, each eight bytes wide.
pub const RUNTIME_ROW_BYTES: usize = 24;

/// The longest task path a caller may address, matching the bound every other
/// entry point in this module uses for a `/TN` name.
const RUNTIME_MAX_NAME_UNITS: usize = 260;
/// A batch bigger than this is an argument error rather than a slow read: the
/// consumers pass one page of candidates, not the whole store.
const RUNTIME_MAX_NAMES: i32 = 4096;

/// Splits the concatenated UTF-16 name buffer into exactly `count` names. A
/// buffer that runs out, carries an empty or oversized name, or holds more names
/// than announced yields `None`: a truncated batch must never be answered with
/// rows that look like verdicts.
fn split_names(units: &[u16], count: usize) -> Option<Vec<String>> {
    let mut names = Vec::with_capacity(count);
    let mut start = 0usize;
    for (position, unit) in units.iter().enumerate() {
        if *unit != 0 {
            continue;
        }
        let piece = &units[start..position];
        if piece.is_empty() || piece.len() > RUNTIME_MAX_NAME_UNITS {
            return None;
        }
        names.push(String::from_utf16(piece).ok()?);
        start = position + 1;
        if names.len() == count {
            // Anything after the announced last name means the caller and this
            // reader disagree about the batch size.
            return if units[start..].iter().any(|unit| *unit != 0) {
                None
            } else {
                Some(names)
            };
        }
    }
    None
}

/// Writes one row. The caller reads the fields back at the same offsets.
unsafe fn write_row(
    out: *mut u8,
    index: usize,
    status: i32,
    flags: u32,
    next_date: f64,
    last_date: f64,
) {
    let base = out.add(index * RUNTIME_ROW_BYTES);
    std::ptr::write_unaligned(base.cast::<i32>(), status);
    std::ptr::write_unaligned(base.add(4).cast::<u32>(), flags);
    std::ptr::write_unaligned(base.add(8).cast::<f64>(), next_date);
    std::ptr::write_unaligned(base.add(16).cast::<f64>(), last_date);
}

/// Reads `Enabled`, `State`, `NextRunTime` and `LastRunTime` for a batch of
/// `/TN`-style names over one scheduler connection, caching each folder the
/// first time it is addressed. A task that refuses is a row carrying its raw
/// HRESULT, never a failed call: the caller owns the absent-versus-refused
/// decision, because duplicating that predicate here would let the two copies
/// drift apart while a destructive rollback depended on them agreeing.
///
/// Returns `0` when every row was written, `87` for unusable arguments and `-1`
/// when the scheduler itself was unreachable, which leaves the caller its
/// managed COM reader.
///
/// # Safety
/// `list` must expose `units` readable UTF-16 units forming exactly `count`
/// NUL-terminated names, and `out` must be writable for `capacity` bytes.
pub unsafe fn runtime_rows(
    list: *const u16,
    units: i32,
    count: i32,
    out: *mut u8,
    capacity: i32,
) -> i32 {
    if list.is_null() || out.is_null() || count <= 0 || units <= 0 {
        return 87;
    }
    let needed = count as usize * RUNTIME_ROW_BYTES;
    if count > RUNTIME_MAX_NAMES
        || units as usize > RUNTIME_MAX_NAMES as usize * (RUNTIME_MAX_NAME_UNITS + 1)
        || capacity < 0
        || needed > capacity as usize
    {
        return 87;
    }
    let batch = count as usize;
    let Some(names) = split_names(std::slice::from_raw_parts(list, units as usize), batch) else {
        return 87;
    };
    let Some((_apartment, service)) = connect() else {
        return -1;
    };
    // Only the folders actually addressed are opened, and an opening that failed
    // keeps its error so every name inside it reports the same HRESULT.
    let mut folders: Vec<(String, windows::core::Result<ITaskFolder>)> = Vec::new();
    for (index, name) in names.iter().enumerate() {
        let Some((folder_path, leaf)) = split_name(name) else {
            write_row(out, index, 87, 0, 0.0, 0.0);
            continue;
        };
        if !folders.iter().any(|(cached, _)| cached == folder_path) {
            let opened = unsafe { service.GetFolder(&BSTR::from(folder_path)) };
            folders.push((folder_path.to_string(), opened));
        }
        let folder = match &folders.iter().find(|(cached, _)| cached == folder_path) {
            Some((_, Ok(folder))) => folder.clone(),
            Some((_, Err(error))) => {
                write_row(out, index, error.code().0, 0, 0.0, 0.0);
                continue;
            }
            None => {
                write_row(out, index, -1, 0, 0.0, 0.0);
                continue;
            }
        };
        let task = match unsafe { folder.GetTask(&BSTR::from(leaf)) } {
            Ok(task) => task,
            Err(error) => {
                write_row(out, index, error.code().0, 0, 0.0, 0.0);
                continue;
            }
        };
        let enabled = match unsafe { task.Enabled() } {
            Ok(value) => value.0 != 0,
            Err(error) => {
                write_row(out, index, error.code().0, 0, 0.0, 0.0);
                continue;
            }
        };
        let running = match unsafe { task.State() } {
            Ok(state) => state == TASK_STATE_RUNNING,
            Err(error) => {
                write_row(out, index, error.code().0, 0, 0.0, 0.0);
                continue;
            }
        };
        let next_date = match unsafe { task.NextRunTime() } {
            Ok(value) => value,
            Err(error) => {
                write_row(out, index, error.code().0, 0, 0.0, 0.0);
                continue;
            }
        };
        let last_date = match unsafe { task.LastRunTime() } {
            Ok(value) => value,
            Err(error) => {
                write_row(out, index, error.code().0, 0, 0.0, 0.0);
                continue;
            }
        };
        let flags = u32::from(enabled) | (u32::from(running) << 1);
        write_row(out, index, 0, flags, next_date, last_date);
    }
    0
}

/// Largest task definition the export will hand over. A definition this long
/// cannot come from the scheduler, so refusing it is safer than truncating.
const MAX_XML_BYTES: usize = 1024 * 1024;

/// Header of one batched XML row: the status `i32` and the payload length `i32`.
const XML_ROW_HEADER: usize = 8;

/// Ceiling for one whole batch, so a caller can never be asked to reserve an
/// unbounded buffer because somebody registered a huge definition.
const MAX_XML_BATCH_BYTES: usize = 16 * 1024 * 1024;

/// Row status meaning "this reader cannot answer for this name". It is not a
/// scheduler HRESULT, and the caller must fall back to its own COM read for that
/// one name rather than read it as absence or as a refusal.
pub const XML_ROW_NO_VERDICT: i32 = 0x4000_0001;

/// Outcome of one task-XML read. `NoVerdict` is reserved for a failure that says
/// nothing about the task itself (no scheduler, an unusable name, an empty
/// definition), so the caller keeps its managed behaviour instead of mistaking
/// a hole in this read for a missing or corrupted task.
pub enum XmlOutcome {
    /// The scheduler returned a UTF-16 definition, copied verbatim.
    Found(Vec<u8>),
    /// A folder, task or property call carried this scheduler HRESULT.
    Hresult(i32),
    /// This reader cannot answer.
    NoVerdict,
}

/// Reads one task definition through the typed `IRegisteredTask::Xml` slot.
///
/// The guard and restore paths compared this XML before any destructive action,
/// so the string must be exactly what the managed `dynamic` read produced; the
/// definition travels as UTF-16 little-endian for that reason, which also keeps
/// non-ASCII arguments and lone surrogates intact.
pub unsafe fn xml(name: *const u16) -> XmlOutcome {
    let Some(name) = crate::read_bounded_utf16(name, RUNTIME_MAX_NAME_UNITS) else {
        return XmlOutcome::NoVerdict;
    };
    let Some((folder_path, leaf)) = split_name(&name) else {
        return XmlOutcome::NoVerdict;
    };
    let Some((_apartment, service)) = connect() else {
        return XmlOutcome::NoVerdict;
    };
    let folder = match unsafe { service.GetFolder(&BSTR::from(folder_path)) } {
        Ok(folder) => folder,
        Err(error) => return XmlOutcome::Hresult(error.code().0),
    };
    let task = match unsafe { folder.GetTask(&BSTR::from(leaf)) } {
        Ok(task) => task,
        Err(error) => return XmlOutcome::Hresult(error.code().0),
    };
    let definition = match unsafe { task.Xml() } {
        Ok(definition) => definition,
        Err(error) => return XmlOutcome::Hresult(error.code().0),
    };
    let wide: &[u16] = &definition;
    if wide.is_empty() || wide.len() * 2 > MAX_XML_BYTES {
        return XmlOutcome::NoVerdict;
    }
    XmlOutcome::Found(
        wide.iter()
            .flat_map(|unit| unit.to_le_bytes())
            .collect::<Vec<u8>>(),
    )
}

/// Opens each folder once and reads every definition through the same typed
/// `IRegisteredTask::Xml` slot [`xml`] uses, in the order the names arrived.
/// `None` means the scheduler itself could not be reached.
///
/// The guard reads a Logon and a Boot definition back to back, and the preflight
/// re-checks both before every destructive step, so each pair used to pay two
/// `CoCreateInstance` plus `Connect` round-trips. One connection answers both.
unsafe fn xml_rows(names: &[String]) -> Option<Vec<(i32, Vec<u8>)>> {
    let (_apartment, service) = connect()?;
    let mut folders: Vec<(String, windows::core::Result<ITaskFolder>)> = Vec::new();
    let mut rows: Vec<(i32, Vec<u8>)> = Vec::with_capacity(names.len());
    for name in names {
        let Some((folder_path, leaf)) = split_name(name) else {
            rows.push((XML_ROW_NO_VERDICT, Vec::new()));
            continue;
        };
        if !folders.iter().any(|(cached, _)| cached == folder_path) {
            let opened = unsafe { service.GetFolder(&BSTR::from(folder_path)) };
            folders.push((folder_path.to_string(), opened));
        }
        let folder = match folders.iter().find(|(cached, _)| cached == folder_path) {
            Some((_, Ok(folder))) => folder.clone(),
            Some((_, Err(error))) => {
                rows.push((error.code().0, Vec::new()));
                continue;
            }
            None => {
                rows.push((XML_ROW_NO_VERDICT, Vec::new()));
                continue;
            }
        };
        let task = match unsafe { folder.GetTask(&BSTR::from(leaf)) } {
            Ok(task) => task,
            Err(error) => {
                rows.push((error.code().0, Vec::new()));
                continue;
            }
        };
        let definition = match unsafe { task.Xml() } {
            Ok(definition) => definition,
            Err(error) => {
                rows.push((error.code().0, Vec::new()));
                continue;
            }
        };
        // The single-name reader refuses an empty or absurd definition instead
        // of reporting it as a read, so the batch must refuse it the same way or
        // the two paths would disagree on the same task.
        let wide: &[u16] = &definition;
        if wide.is_empty() || wide.len() * 2 > MAX_XML_BYTES {
            rows.push((XML_ROW_NO_VERDICT, Vec::new()));
            continue;
        }
        rows.push((
            0,
            wide.iter()
                .flat_map(|unit| unit.to_le_bytes())
                .collect::<Vec<u8>>(),
        ));
    }
    Some(rows)
}

/// Reads a batch of task definitions over one scheduler connection.
///
/// Each row is `i32` status, `i32` payload length and that many UTF-16
/// little-endian bytes. A status of `0` carries the definition, any scheduler
/// HRESULT carries no payload, and [`XML_ROW_NO_VERDICT`] marks the names this
/// reader will not judge so the caller reads them its own way.
///
/// Returns `0` when every row fitted, `-(needed)` when the caller must retry with
/// `needed` bytes, `87` for unusable arguments and `-1` when the scheduler was
/// unreachable or the batch exceeded the ceiling.
///
/// # Safety
/// `list` must expose `units` readable UTF-16 units forming exactly `count`
/// NUL-terminated names, and `out` must be writable for `capacity` bytes.
pub unsafe fn xml_batch(
    list: *const u16,
    units: i32,
    count: i32,
    out: *mut u8,
    capacity: i32,
) -> i32 {
    if list.is_null()
        || out.is_null()
        || count <= 0
        || units <= 0
        || capacity < 0
        || count > RUNTIME_MAX_NAMES
        || units as usize > RUNTIME_MAX_NAMES as usize * (RUNTIME_MAX_NAME_UNITS + 1)
    {
        return 87;
    }
    let Some(names) = split_names(
        std::slice::from_raw_parts(list, units as usize),
        count as usize,
    ) else {
        return 87;
    };
    let Some(rows) = xml_rows(&names) else {
        return -1;
    };
    let needed: usize = rows
        .iter()
        .map(|(status, payload)| XML_ROW_HEADER + if *status == 0 { payload.len() } else { 0 })
        .sum();
    if needed > MAX_XML_BATCH_BYTES {
        return -1;
    }
    if needed > capacity as usize {
        return -(needed as i32);
    }
    let mut at = 0usize;
    for (status, payload) in rows {
        let len = if status == 0 { payload.len() } else { 0 };
        std::ptr::write_unaligned(out.add(at).cast::<i32>(), status);
        std::ptr::write_unaligned(out.add(at + 4).cast::<i32>(), len as i32);
        if len != 0 {
            std::ptr::copy_nonoverlapping(payload.as_ptr(), out.add(at + XML_ROW_HEADER), len);
        }
        at += XML_ROW_HEADER + len;
    }
    0
}

/// Bytes of one checked-enable row: a `u32` input index, a `u32` verdict and the
/// `i32` scheduler HRESULT that produced it.
pub const ENABLE_ROW_BYTES: usize = 12;

/// The task took the state and the read-back confirmed it.
const ENABLE_APPLIED: u32 = 0;
/// The task already held the requested state, so no write was issued.
const ENABLE_ALREADY: u32 = 1;
/// No task of that name exists in that folder.
const ENABLE_MISSING: u32 = 2;
/// The scheduler refused a read or a write and carried the HRESULT below.
const ENABLE_REFUSED: u32 = 3;
/// The write completed but the read-back disagreed, so the caller reports the
/// same unconfirmed state the managed loop raised for.
const ENABLE_UNCONFIRMED: u32 = 4;
/// Cancellation was requested before this item, and nothing after it ran.
const ENABLE_CANCELLED: u32 = 5;
/// The rollback could not even re-open a task it had already changed.
const ENABLE_ROLLBACK_FAILED: u32 = 6;

/// Largest batch this entry point accepts, matching the runtime-list ceiling.
const ENABLE_MAX_NAMES: usize = 4096;

/// Splits a task path the way the managed batch does: the folder is everything
/// before the last separator, the root when that separator is absent or leading,
/// and the leaf is everything after it. Nothing is trimmed, because a name the
/// scheduler must reject should reach the scheduler rather than a cleaned-up
/// variant of it.
fn split_managed_path(path: &str) -> (&str, &str) {
    match path.rfind('\\') {
        None => ("\\", path),
        Some(0) => ("\\", &path[1..]),
        Some(position) => (&path[..position], &path[position + 1..]),
    }
}

/// Writes one checked-enable row at `row`, addressing the input item by `index`.
unsafe fn write_enable_row(out: *mut u8, row: usize, index: usize, verdict: u32, code: i32) {
    let base = out.add(row * ENABLE_ROW_BYTES);
    std::ptr::write_unaligned(base.cast::<u32>(), index as u32);
    std::ptr::write_unaligned(base.add(4).cast::<u32>(), verdict);
    std::ptr::write_unaligned(base.add(8).cast::<i32>(), code);
}

/// Reverses a write this call confirmed, through the handle it wrote on. Mirrors
/// the managed predicate exactly: a state equal to the request is never reversed,
/// a task that no longer holds the requested state belongs to somebody else, and
/// a reversal that fails is swallowed because the operation error already
/// reported is the authoritative one.
unsafe fn restore_confirmed_write(task: &IRegisteredTask, original: bool, requested: bool) {
    if original == requested {
        return;
    }
    let current = match task.Enabled() {
        Ok(value) => value.0 != 0,
        Err(_) => return,
    };
    if current != requested {
        return;
    }
    let _ = task.SetEnabled(if original {
        VARIANT_TRUE
    } else {
        VARIANT_FALSE
    });
}

/// Applies `Enabled` to a batch of tasks through one scheduler connection,
/// answering every item as the managed loop behaves.
///
/// Per item the managed sequence is reproduced on the same handle: read
/// `Enabled`, short-circuit when it already equals the request so an idempotent
/// call writes nothing, `SetEnabled`, then read back. A write that never
/// completed is never reversed, and a completed write whose read-back disagreed
/// gets [`restore_confirmed_write`] applied before it is reported, so the caller
/// raises or records the error the managed path would have produced.
///
/// After the first failure the remaining items are skipped and each change this
/// call applied is reversed through a freshly opened task object, in reverse
/// order, exactly as the managed rollback loop does. Only a task that cannot be
/// re-opened produces a row of its own: a reversal that throws is swallowed by
/// the managed predicate and never reaches the error list. A cancelled batch
/// reverses nothing, which is also what unwinding the managed loop past its
/// rollback block does.
///
/// Returns the number of rows written, `87` for unusable arguments and `-1` when
/// the scheduler itself was unreachable, which leaves the caller its managed COM
/// path to reproduce the resulting exception.
///
/// # Safety
/// `list` exposes `units` readable UTF-16 units, `wanted` `count` readable flags,
/// `cancel` is null or one readable `i32` and `out` is writable for `capacity`
/// bytes.
pub unsafe fn set_enabled_checked(
    list: *const u16,
    units: usize,
    count: usize,
    wanted: *const i32,
    cancel: *const i32,
    out: *mut u8,
    capacity: usize,
) -> i32 {
    if list.is_null()
        || wanted.is_null()
        || out.is_null()
        || count == 0
        || count > ENABLE_MAX_NAMES
        || capacity < count * ENABLE_ROW_BYTES * 2
    {
        return 87;
    }
    let Some(names) = split_names(std::slice::from_raw_parts(list, units), count) else {
        return 87;
    };
    let requests = std::slice::from_raw_parts(wanted, count);
    let Some((_apartment, service)) = connect() else {
        return -1;
    };
    let mut folders: Vec<(String, windows::core::Result<ITaskFolder>)> = Vec::new();
    let mut applied: Vec<(usize, bool, bool)> = Vec::new();
    let mut rows = 0usize;
    let mut stop_for_failure = false;
    for (index, name) in names.iter().enumerate() {
        if cancelled(cancel) {
            write_enable_row(out, rows, index, ENABLE_CANCELLED, 0);
            rows += 1;
            break;
        }
        let (folder_path, leaf) = split_managed_path(name);
        if !folders.iter().any(|(cached, _)| cached == folder_path) {
            let opened = service.GetFolder(&BSTR::from(folder_path));
            folders.push((folder_path.to_string(), opened));
        }
        let Some((_, opened)) = folders.iter().find(|(cached, _)| cached == folder_path) else {
            return 87;
        };
        let folder = match opened {
            Ok(folder) => folder.clone(),
            Err(error) => {
                write_enable_row(out, rows, index, ENABLE_REFUSED, error.code().0);
                rows += 1;
                stop_for_failure = true;
                break;
            }
        };
        let task = match folder.GetTask(&BSTR::from(leaf)) {
            Ok(task) => task,
            Err(error) => {
                write_enable_row(out, rows, index, ENABLE_MISSING, error.code().0);
                rows += 1;
                stop_for_failure = true;
                break;
            }
        };
        let original = match task.Enabled() {
            Ok(value) => value.0 != 0,
            Err(error) => {
                write_enable_row(out, rows, index, ENABLE_REFUSED, error.code().0);
                rows += 1;
                stop_for_failure = true;
                break;
            }
        };
        let requested = requests[index] != 0;
        if original == requested {
            write_enable_row(out, rows, index, ENABLE_ALREADY, 0);
            rows += 1;
            continue;
        }
        if let Err(error) = task.SetEnabled(if requested {
            VARIANT_TRUE
        } else {
            VARIANT_FALSE
        }) {
            // No confirmed own write, so the earlier snapshot may already belong
            // to another actor and nothing may be reversed.
            write_enable_row(out, rows, index, ENABLE_REFUSED, error.code().0);
            rows += 1;
            stop_for_failure = true;
            break;
        }
        match task.Enabled() {
            Ok(value) if (value.0 != 0) == requested => {
                write_enable_row(out, rows, index, ENABLE_APPLIED, 0);
                rows += 1;
                applied.push((index, original, requested));
            }
            Ok(_) => {
                restore_confirmed_write(&task, original, requested);
                write_enable_row(out, rows, index, ENABLE_UNCONFIRMED, 0);
                rows += 1;
                stop_for_failure = true;
                break;
            }
            Err(error) => {
                restore_confirmed_write(&task, original, requested);
                write_enable_row(out, rows, index, ENABLE_REFUSED, error.code().0);
                rows += 1;
                stop_for_failure = true;
                break;
            }
        }
    }
    if stop_for_failure {
        for &(index, original, requested) in applied.iter().rev() {
            let (folder_path, leaf) = split_managed_path(&names[index]);
            let Some((_, Ok(folder))) = folders.iter().find(|(cached, _)| cached == folder_path)
            else {
                continue;
            };
            let task = match folder.GetTask(&BSTR::from(leaf)) {
                Ok(task) => task,
                Err(error) => {
                    write_enable_row(out, rows, index, ENABLE_ROLLBACK_FAILED, error.code().0);
                    rows += 1;
                    continue;
                }
            };
            restore_confirmed_write(&task, original, requested);
        }
    }
    rows as i32
}
