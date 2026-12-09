//! The batched runtime read: `Enabled`, `State`, `NextRunTime` and `LastRunTime`
//! for one page of `/TN` names over a single scheduler connection.

use windows::core::BSTR;
use windows::Win32::System::TaskScheduler::{ITaskFolder, TASK_STATE_RUNNING};

use super::connection::connect;
use super::names::{split_name, split_names, RUNTIME_MAX_NAMES, RUNTIME_MAX_NAME_UNITS};
use super::RUNTIME_ROW_BYTES;

/// Writes one row. The caller reads the fields back at the same offsets.
pub(super) unsafe fn write_row(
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
            // Rows carry HRESULTs, unlike the call-level Win32 argument code.
            write_row(out, index, 0x8007_0057_u32 as i32, 0, 0.0, 0.0);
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
