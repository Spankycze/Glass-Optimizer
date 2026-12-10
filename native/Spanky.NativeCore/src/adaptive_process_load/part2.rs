use super::*;
use super::part1::*;

pub(super) fn reduce(
    snapshot: &str,
    elapsed_seconds: f64,
    logical_processors: i32,
    foreground_pid: i32,
) -> Result<Reduction, ()> {
    if snapshot.is_empty() {
        return Err(());
    }
    let mut accumulator =
        AdaptiveProcessLoadAccumulator::new(elapsed_seconds, logical_processors, foreground_pid)?;
    for raw_line in snapshot.split('\n') {
        let line = raw_line.strip_suffix('\r').unwrap_or(raw_line);
        if line.is_empty() {
            continue;
        }
        accumulator.push(parse_row(line).ok_or(())?)?;
    }
    Ok(accumulator.into_reduction())
}

pub(super) fn append_u32(output: &mut Vec<u8>, value: u32) {
    output.extend_from_slice(&value.to_le_bytes());
}

pub(super) fn append_i32(output: &mut Vec<u8>, value: i32) {
    output.extend_from_slice(&value.to_le_bytes());
}

pub(super) fn append_i64(output: &mut Vec<u8>, value: i64) {
    output.extend_from_slice(&value.to_le_bytes());
}

pub(super) fn append_f64(output: &mut Vec<u8>, value: f64) {
    output.extend_from_slice(&value.to_le_bytes());
}

pub(super) fn append_string(output: &mut Vec<u8>, value: &str) -> Result<(), ()> {
    let length = u32::try_from(value.len()).map_err(|_| ())?;
    append_u32(output, length);
    output.extend_from_slice(value.as_bytes());
    Ok(())
}

pub(super) fn write_summary(
    result: &Reduction,
    elapsed_seconds: f64,
    logical_processors: i32,
) -> Result<Vec<u8>, ()> {
    let total_percent = (result.total_cpu_seconds / elapsed_seconds * 100.0
        / logical_processors as f64)
        .clamp(0.0, 100.0);
    let top_percent = (result.top_cpu_seconds / elapsed_seconds * 100.0
        / logical_processors as f64)
        .clamp(0.0, 100.0);
    let mut output = Vec::with_capacity(
        512 + result.retained.len() + result.foreground_process.len() + result.top_process.len(),
    );
    output.extend_from_slice(&SUMMARY_MAGIC);
    let flags = (u32::from(result.foreground_found) * FLAG_FOREGROUND_FOUND)
        | (u32::from(result.foreground_comparable) * FLAG_FOREGROUND_COMPARABLE)
        | (u32::from(result.game_active) * FLAG_GAME_ACTIVE)
        | (u32::from(result.representative_coverage) * FLAG_REPRESENTATIVE_COVERAGE);
    append_u32(&mut output, flags);
    append_i32(
        &mut output,
        i32::try_from(result.process_count).map_err(|_| ())?,
    );
    append_i32(&mut output, result.thread_count);
    append_i32(
        &mut output,
        i32::try_from(result.comparable_count).map_err(|_| ())?,
    );
    append_i32(
        &mut output,
        i32::try_from(result.invalid_deltas).map_err(|_| ())?,
    );
    append_i32(
        &mut output,
        i32::try_from(result.reused_names).map_err(|_| ())?,
    );
    append_i32(
        &mut output,
        i32::try_from(result.native_names).map_err(|_| ())?,
    );
    append_f64(&mut output, total_percent);
    append_string(&mut output, &result.foreground_process)?;
    append_string(&mut output, &result.top_process)?;
    append_f64(&mut output, top_percent);
    append_i32(
        &mut output,
        i32::try_from(result.duplicate_working_set_candidates).map_err(|_| ())?,
    );
    append_u32(
        &mut output,
        u32::try_from(result.retained.len()).map_err(|_| ())?,
    );
    output.extend_from_slice(&result.retained);
    for target in &result.targets {
        let cpu_percent = if target.instances == 1 && target.comparable {
            percent(target.cpu_seconds, elapsed_seconds, logical_processors)
        } else {
            None
        };
        let pid = if target.instances == 1 { target.pid } else { 0 };
        let flags = (u32::from(target.comparable) * FLAG_CPU_COMPARABLE)
            | (u32::from(target.working_set_readable) * FLAG_WORKING_SET_READABLE)
            | (u32::from(cpu_percent.is_some()) * FLAG_CPU_PRESENT);
        append_i32(
            &mut output,
            i32::try_from(target.instances).map_err(|_| ())?,
        );
        append_i32(&mut output, pid);
        append_u32(&mut output, flags);
        append_i64(&mut output, target.working_set);
        append_f64(&mut output, cpu_percent.unwrap_or(0.0));
    }
    Ok(output)
}

/// Reduces a mode-8 adaptive process snapshot without materializing managed rows.
/// A null buffer/zero capacity returns the required size as a negative value.
/// # Safety
/// `snapshot` must point to `snapshot_len` readable UTF-8 bytes. `buffer` must be
/// null or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_reduce_adaptive_process_load_binary(
    snapshot: *const u8,
    snapshot_len: usize,
    elapsed_seconds: f64,
    logical_processors: i32,
    foreground_pid: i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let run = || {
        if snapshot_len == 0
            || snapshot_len > 16 * 1024 * 1024
            || snapshot.is_null()
            || buffer.is_null() && capacity != 0
        {
            return Err(());
        }
        // SAFETY: the caller guarantees `snapshot_len` readable bytes.
        let bytes = unsafe { std::slice::from_raw_parts(snapshot, snapshot_len) };
        let snapshot = std::str::from_utf8(bytes).map_err(|_| ())?;
        let result = reduce(
            snapshot,
            elapsed_seconds,
            logical_processors,
            foreground_pid,
        )?;
        let output = write_summary(&result, elapsed_seconds, logical_processors)?;
        let bytes = output.as_slice();
        if bytes.len() > isize::MAX as usize {
            return Err(());
        }
        if buffer.is_null() {
            return Ok(-(bytes.len() as isize));
        }
        if capacity < bytes.len() {
            return Ok(-(bytes.len() as isize));
        }
        // SAFETY: the caller guarantees `capacity` writable bytes and the
        // validated output length fits within that allocation.
        unsafe { std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len()) };
        Ok(bytes.len() as isize)
    };
    match catch_unwind(run) {
        Ok(Ok(length)) => length,
        _ => -1,
    }
}
