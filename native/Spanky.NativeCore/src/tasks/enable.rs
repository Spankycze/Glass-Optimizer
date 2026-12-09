use super::runtime::*;
use super::*;

/// Bytes of one checked-enable row: a `u32` input index, a `u32` verdict and the
/// `i32` scheduler HRESULT that produced it.
pub const ENABLE_ROW_BYTES: usize = 12;

/// The task took the state and the read-back confirmed it.
pub(crate) const ENABLE_APPLIED: u32 = 0;

/// The task already held the requested state, so no write was issued.
pub(crate) const ENABLE_ALREADY: u32 = 1;

/// No task of that name exists in that folder.
pub(crate) const ENABLE_MISSING: u32 = 2;

/// The scheduler refused a read or a write and carried the HRESULT below.
pub(crate) const ENABLE_REFUSED: u32 = 3;

/// The write completed but the read-back disagreed, so the caller reports the
/// same unconfirmed state the managed loop raised for.
pub(crate) const ENABLE_UNCONFIRMED: u32 = 4;

/// Cancellation was requested before this item, and nothing after it ran.
pub(crate) const ENABLE_CANCELLED: u32 = 5;

/// The rollback could not even re-open a task it had already changed.
pub(crate) const ENABLE_ROLLBACK_FAILED: u32 = 6;

/// Largest batch this entry point accepts, matching the runtime-list ceiling.
const ENABLE_MAX_NAMES: usize = 4096;

/// Splits a task path the way the managed batch does: the folder is everything
/// before the last separator, the root when that separator is absent or leading,
/// and the leaf is everything after it. Nothing is trimmed, because a name the
/// scheduler must reject should reach the scheduler rather than a cleaned-up
/// variant of it.
pub(crate) fn split_managed_path(path: &str) -> (&str, &str) {
    match path.rfind('\\') {
        None => ("\\", path),
        Some(0) => ("\\", &path[1..]),
        Some(position) => (&path[..position], &path[position + 1..]),
    }
}

/// Writes one checked-enable row at `row`, addressing the input item by `index`.
pub(crate) unsafe fn write_enable_row(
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
/// What one item's attempt concluded.
enum ItemStep {
    /// The row is written; carry on with the next item.
    Next,
    /// The row is written and the rest of the batch is skipped.
    Stop,
    /// The scheduler path this batch was just handed cannot be addressed.
    Unusable,
}

/// The batch's running state: the folder cache, the changes this call confirmed,
/// the rows written, and whether the rest of the batch is skipped.
struct EnableBatch<'a> {
    service: &'a ITaskService,
    folders: Vec<(String, windows::core::Result<ITaskFolder>)>,
    applied: Vec<(usize, bool, bool)>,
    rows: usize,
}

impl<'a> EnableBatch<'a> {
    fn new(service: &'a ITaskService) -> Self {
        Self {
            service,
            folders: Vec::new(),
            applied: Vec::new(),
            rows: 0,
        }
    }

    /// The folder at `path`, opened the first time this batch addresses it. The
    /// cache keeps a failure too, so one refusal is only paid once.
    unsafe fn folder_for(&mut self, path: &str) -> Option<windows::core::Result<ITaskFolder>> {
        if !self.folders.iter().any(|(cached, _)| cached == path) {
            let opened = self.service.GetFolder(&BSTR::from(path));
            self.folders.push((path.to_string(), opened));
        }
        self.folders
            .iter()
            .find(|(cached, _)| cached == path)
            .map(|(_, opened)| opened.clone())
    }

    unsafe fn row(&mut self, out: *mut u8, index: usize, verdict: u32, code: i32) {
        write_enable_row(out, self.rows, index, verdict, code);
        self.rows += 1;
    }

    /// Reverses every change this call confirmed, newest first, through a freshly
    /// opened task object — the order and the handle the managed rollback uses.
    /// A task that cannot be re-opened is the only reversal that gets a row.
    unsafe fn roll_back(&mut self, out: *mut u8, names: &[String]) {
        let applied = self.applied.clone();
        for &(index, original, requested) in applied.iter().rev() {
            let (folder_path, leaf) = split_managed_path(&names[index]);
            let Some(Ok(folder)) = self.folder_for(folder_path) else {
                continue;
            };
            let task = match folder.GetTask(&BSTR::from(leaf)) {
                Ok(task) => task,
                Err(error) => {
                    self.row(out, index, ENABLE_ROLLBACK_FAILED, error.code().0);
                    continue;
                }
            };
            restore_confirmed_write(&task, original, requested);
        }
    }
}

/// The `VARIANT_BOOL` one request means.
fn variant_for(requested: bool) -> VARIANT_BOOL {
    if requested {
        VARIANT_TRUE
    } else {
        VARIANT_FALSE
    }
}

/// True when the caller's buffers cannot describe a batch this call may write.
fn unusable_enable_arguments(
    list: *const u16,
    wanted: *const i32,
    out: *const u8,
    count: usize,
    capacity: usize,
) -> bool {
    list.is_null()
        || wanted.is_null()
        || out.is_null()
        || count == 0
        || count > ENABLE_MAX_NAMES
        || capacity < count * ENABLE_ROW_BYTES * 2
}

/// One item: read, short-circuit, write, read back — and report whether the batch
/// carries on. Every refusal writes the row that names it, because the caller owns
/// the managed error text.
unsafe fn enable_one(
    batch: &mut EnableBatch<'_>,
    out: *mut u8,
    index: usize,
    name: &str,
    requested: bool,
) -> ItemStep {
    let (folder_path, leaf) = split_managed_path(name);
    let Some(opened) = batch.folder_for(folder_path) else {
        return ItemStep::Unusable;
    };
    let folder = match opened {
        Ok(folder) => folder,
        Err(error) => {
            batch.row(out, index, ENABLE_REFUSED, error.code().0);
            return ItemStep::Stop;
        }
    };
    let task = match folder.GetTask(&BSTR::from(leaf)) {
        Ok(task) => task,
        Err(error) => {
            batch.row(out, index, ENABLE_MISSING, error.code().0);
            return ItemStep::Stop;
        }
    };
    let original = match task.Enabled() {
        Ok(value) => value.0 != 0,
        Err(error) => {
            batch.row(out, index, ENABLE_REFUSED, error.code().0);
            return ItemStep::Stop;
        }
    };
    if original == requested {
        // An idempotent call writes nothing, so the second pass costs no COM call.
        batch.row(out, index, ENABLE_ALREADY, 0);
        return ItemStep::Next;
    }
    if let Err(error) = task.SetEnabled(variant_for(requested)) {
        // No confirmed own write, so the earlier snapshot may already belong to
        // another actor and nothing may be reversed.
        batch.row(out, index, ENABLE_REFUSED, error.code().0);
        return ItemStep::Stop;
    }
    match task.Enabled() {
        Ok(value) if (value.0 != 0) == requested => {
            batch.row(out, index, ENABLE_APPLIED, 0);
            batch.applied.push((index, original, requested));
            ItemStep::Next
        }
        Ok(_) => {
            restore_confirmed_write(&task, original, requested);
            batch.row(out, index, ENABLE_UNCONFIRMED, 0);
            ItemStep::Stop
        }
        Err(error) => {
            restore_confirmed_write(&task, original, requested);
            batch.row(out, index, ENABLE_REFUSED, error.code().0);
            ItemStep::Stop
        }
    }
}

pub unsafe fn set_enabled_checked(
    list: *const u16,
    units: usize,
    count: usize,
    wanted: *const i32,
    cancel: *const i32,
    out: *mut u8,
    capacity: usize,
) -> i32 {
    if unusable_enable_arguments(list, wanted, out, count, capacity) {
        return 87;
    }
    let Some(names) = split_names(std::slice::from_raw_parts(list, units), count) else {
        return 87;
    };
    let requests = std::slice::from_raw_parts(wanted, count);
    let Some((_apartment, service)) = connect() else {
        return -1;
    };
    let mut batch = EnableBatch::new(&service);
    for (index, name) in names.iter().enumerate() {
        if cancelled(cancel) {
            // A cancelled batch reverses nothing, which is what unwinding the
            // managed loop past its rollback block does.
            batch.row(out, index, ENABLE_CANCELLED, 0);
            break;
        }
        match enable_one(&mut batch, out, index, name, requests[index] != 0) {
            ItemStep::Next => {}
            ItemStep::Stop => {
                batch.roll_back(out, &names);
                break;
            }
            ItemStep::Unusable => return 87,
        }
    }
    batch.rows as i32
}
