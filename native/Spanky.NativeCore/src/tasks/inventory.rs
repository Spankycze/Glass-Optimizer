//! The read-only inventory walk: one `IEnumVARIANT` batch per collection and one
//! tab-separated row per task, recursing into every subfolder.

use std::fmt::Write as _;

use windows::core::{Interface, BSTR};
use windows::Win32::System::Ole::IEnumVARIANT;
use windows::Win32::System::TaskScheduler::{IRegisteredTask, ITaskFolder};
use windows::Win32::System::Variant::{VariantClear, VARIANT, VT_DISPATCH, VT_UNKNOWN};

use super::connection::{cancelled, connect, variant_empty};
use super::definition::startup_command;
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
