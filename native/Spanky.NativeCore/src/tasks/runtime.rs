use super::select::*;
use super::*;

/// Bytes of one row the batched runtime read writes: `i32` status, `u32` flags
/// and the two `DATE` values, each eight bytes wide.
pub const RUNTIME_ROW_BYTES: usize = 24;

/// The longest task path a caller may address, matching the bound every other
/// entry point in this module uses for a `/TN` name.
pub(crate) const RUNTIME_MAX_NAME_UNITS: usize = 260;

/// A batch bigger than this is an argument error rather than a slow read: the
/// consumers pass one page of candidates, not the whole store.
pub(crate) const RUNTIME_MAX_NAMES: i32 = 4096;

/// Splits the concatenated UTF-16 name buffer into exactly `count` names. A
/// buffer that runs out, carries an empty or oversized name, or holds more names
/// than announced yields `None`: a truncated batch must never be answered with
/// rows that look like verdicts.
pub(crate) fn split_names(units: &[u16], count: usize) -> Option<Vec<String>> {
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
pub(crate) unsafe fn write_row(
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
    let Some(names) = split_names(
        std::slice::from_raw_parts(list, units as usize),
        count as usize,
    ) else {
        return 87;
    };
    let Some((_apartment, service)) = connect() else {
        return -1;
    };
    // Only the folders actually addressed are opened, and an opening that failed
    // keeps its error so every name inside it reports the same HRESULT.
    let mut folders: Vec<(String, windows::core::Result<ITaskFolder>)> = Vec::new();
    for (index, name) in names.iter().enumerate() {
        write_name_row(out, index, name, &service, &mut folders);
    }
    0
}

/// Writes the row for one name: the task's values, or the HRESULT of the first
/// call that refused it.
unsafe fn write_name_row(
    out: *mut u8,
    index: usize,
    name: &str,
    service: &ITaskService,
    folders: &mut Vec<(String, windows::core::Result<ITaskFolder>)>,
) {
    let Some((folder_path, leaf)) = split_name(name) else {
        // Rows carry HRESULTs, unlike the call-level Win32 argument code.
        write_row(out, index, 0x8007_0057_u32 as i32, 0, 0.0, 0.0);
        return;
    };
    let folder = match cached_folder(folders, service, folder_path) {
        Ok(folder) => folder,
        Err(error) => {
            write_error_row(out, index, error);
            return;
        }
    };
    match folder.GetTask(&BSTR::from(leaf)) {
        Ok(task) => write_task_row(out, index, &task),
        Err(error) => write_error_row(out, index, &error),
    }
}

/// The folder for `folder_path`, opened once per batch.
unsafe fn cached_folder<'a>(
    folders: &'a mut Vec<(String, windows::core::Result<ITaskFolder>)>,
    service: &ITaskService,
    folder_path: &str,
) -> &'a windows::core::Result<ITaskFolder> {
    if let Some(index) = folders.iter().position(|(cached, _)| cached == folder_path) {
        return &folders[index].1;
    }
    let opened = service.GetFolder(&BSTR::from(folder_path));
    folders.push((folder_path.to_string(), opened));
    &folders[folders.len() - 1].1
}

/// Writes the row for one task, or the HRESULT of the first call that refused it.
unsafe fn write_task_row(out: *mut u8, index: usize, task: &IRegisteredTask) {
    let values = (|| -> windows::core::Result<(bool, bool, f64, f64)> {
        let enabled = task.Enabled()?.0 != 0;
        let running = task.State()? == TASK_STATE_RUNNING;
        let next_date = task.NextRunTime()?;
        let last_date = task.LastRunTime()?;
        Ok((enabled, running, next_date, last_date))
    })();
    match values {
        Ok((enabled, running, next_date, last_date)) => {
            let flags = u32::from(enabled) | (u32::from(running) << 1);
            write_row(out, index, 0, flags, next_date, last_date);
        }
        Err(error) => write_error_row(out, index, &error),
    }
}

/// A refused task is a row carrying its raw HRESULT, never a failed call.
unsafe fn write_error_row(out: *mut u8, index: usize, error: &windows::core::Error) {
    write_row(out, index, error.code().0, 0, 0.0, 0.0);
}
