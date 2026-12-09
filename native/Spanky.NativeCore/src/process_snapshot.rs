//! Process table snapshots: the byte-buffer ABI, the shared name helpers and the
//! Toolhelp, SYSTEM_PROCESS_INFORMATION and name-matching passes behind them.

mod named;
mod row;
mod system;
mod write;

pub(crate) use write::write_process_snapshot;

/// Returns the current process table as UTF-8 records.
///
/// Each record is `PROCESS_NAME\tPID\tWORKING_SET_BYTES\tCPU_100NS_TICKS\n`.
/// A null buffer with zero capacity returns the required size as a negative value.
/// `include_counters` controls whether the per-process counters are queried; the
/// fields remain present and are zero when it is false. Mode 5 additionally
/// emits private bytes and omits entries whose CPU or private counter is unreadable.
/// Mode 6 has mode 3's record shape but skips the system-wide thread enumeration,
/// so its thread-count field is always zero. Mode 7 adds previous CPU ticks through
/// an explicit history handle. Mode 8 additionally resolves adaptive name reuse in
/// the same pass and marks it in status bit 2.
///
/// # Safety
/// `buffer` must be null for a size query, or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_process_snapshot_utf8(
    buffer: *mut u8,
    capacity: usize,
    include_counters: i32,
) -> isize {
    unsafe { write_process_snapshot(buffer, capacity, include_counters, None, None, None) }
}

fn process_image_stem(units: &[u16]) -> &[u16] {
    let stem_end = units
        .iter()
        .rposition(|&unit| unit == u16::from(b'.'))
        .filter(|&index| index > 0)
        .unwrap_or(units.len());
    &units[..stem_end]
}

#[derive(Clone, Copy)]
pub(crate) struct AdaptiveProcessSnapshotPolicy {
    pub(crate) comparable_window: bool,
    pub(crate) refresh_names: bool,
    pub(crate) foreground_pid: u32,
}

pub(crate) fn push_utf16_lossy(dst: &mut String, units: &[u16]) {
    if units.iter().all(|&u| u < 0x80) {
        dst.reserve(units.len());
        for &u in units {
            dst.push(u as u8 as char);
        }
        return;
    }
    for decoded in char::decode_utf16(units.iter().copied()) {
        dst.push(decoded.unwrap_or(char::REPLACEMENT_CHARACTER));
    }
}

#[cfg(test)]
mod tests;
