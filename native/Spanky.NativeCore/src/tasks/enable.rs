//! The checked enable batch: `Enabled` read, write and read-back per task, with
//! the confirmed writes reversed when a later item fails.

use windows::core::BSTR;
use windows::Win32::Foundation::{VARIANT_FALSE, VARIANT_TRUE};
use windows::Win32::System::TaskScheduler::{IRegisteredTask, ITaskFolder};

use super::connection::{cancelled, connect};
use super::names::{split_managed_path, split_names};
use super::ENABLE_ROW_BYTES;

/// The task took the state and the read-back confirmed it.
pub(super) const ENABLE_APPLIED: u32 = 0;
/// The task already held the requested state, so no write was issued.
pub(super) const ENABLE_ALREADY: u32 = 1;
/// No task of that name exists in that folder.
pub(super) const ENABLE_MISSING: u32 = 2;
/// The scheduler refused a read or a write and carried the HRESULT below.
pub(super) const ENABLE_REFUSED: u32 = 3;
/// The write completed but the read-back disagreed, so the caller reports the
/// same unconfirmed state the managed loop raised for.
pub(super) const ENABLE_UNCONFIRMED: u32 = 4;
/// Cancellation was requested before this item, and nothing after it ran.
pub(super) const ENABLE_CANCELLED: u32 = 5;
/// The rollback could not even re-open a task it had already changed.
pub(super) const ENABLE_ROLLBACK_FAILED: u32 = 6;

/// Largest batch this entry point accepts, matching the runtime-list ceiling.
const ENABLE_MAX_NAMES: usize = 4096;

/// Writes one checked-enable row at `row`, addressing the input item by `index`.
pub(super) unsafe fn write_enable_row(
    out: *mut u8,
    row: usize,
    index: usize,
    verdict: u32,
    code: i32,
) {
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
