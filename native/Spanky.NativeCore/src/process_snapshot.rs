mod named;
mod row;
mod system;
#[cfg(test)]
mod tests;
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

#[derive(Clone, Copy)]
pub(crate) struct AdaptiveProcessSnapshotPolicy {
    pub(crate) comparable_window: bool,
    pub(crate) refresh_names: bool,
    pub(crate) foreground_pid: u32,
}

fn finish_process_snapshot(
    buffer: *mut u8,
    capacity: usize,
    include_counters: i32,
    output: String,
    history: Option<&mut crate::process_cpu_history::ProcessCpuHistory>,
    load_summary: Option<&mut crate::adaptive_process_load::AdaptiveProcessLoadAccumulator>,
) -> isize {
    if matches!(include_counters, 7 | 8) {
        if let Some(history) = history {
            if !history.finish_prepare() {
                return -1;
            }
        }
    }
    let summary;
    let bytes = if let Some(accumulator) = load_summary {
        if accumulator.is_empty() {
            return -1;
        }
        summary = match accumulator.write_summary() {
            Ok(bytes) => bytes,
            Err(()) => return -1,
        };
        summary.as_slice()
    } else {
        output.as_bytes()
    };
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() {
        return -(bytes.len() as isize);
    }
    if capacity < bytes.len() {
        return -(bytes.len() as isize);
    }
    // SAFETY: the caller supplied a writable buffer with the reported capacity.
    unsafe {
        std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    }
    bytes.len() as isize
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
