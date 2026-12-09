use super::AdaptiveProcessSnapshotPolicy;

pub(super) struct ProcessCounterRow<'a> {
    pub(super) pid: u32,
    pub(super) name: &'a str,
    pub(super) working_set: u64,
    pub(super) cpu_ticks: u64,
    pub(super) thread_count: u32,
    pub(super) memory_read: bool,
    pub(super) cpu_read: bool,
    pub(super) creation_time: Option<u64>,
}

#[allow(clippy::too_many_arguments)]
pub(super) fn append_process_counter_row(
    output: &mut String,
    include_counters: i32,
    row: ProcessCounterRow<'_>,
    history: &mut Option<&mut crate::process_cpu_history::ProcessCpuHistory>,
    adaptive: Option<AdaptiveProcessSnapshotPolicy>,
    load_summary: Option<&mut crate::adaptive_process_load::AdaptiveProcessLoadAccumulator>,
) -> bool {
    use std::fmt::Write;

    let status = (u32::from(row.memory_read)) | (u32::from(row.cpu_read) << 1);
    if include_counters == 8 {
        let (Some(policy), Some(hist)) = (adaptive, history.as_deref()) else {
            return false;
        };
        let cpu_known = row.cpu_read && row.cpu_ticks <= i64::MAX as u64;
        let (name_source, previous_ticks) = hist.adaptive_source(
            row.pid,
            policy.comparable_window,
            policy.refresh_names,
            policy.foreground_pid,
            cpu_known,
            row.cpu_ticks,
            row.creation_time,
        );
        let name_reused = matches!(
            name_source,
            crate::process_cpu_history::AdaptiveNameSource::Previous(_)
        );
        let effective_name = hist.adaptive_name(name_source, row.name);
        let status = status | (u32::from(name_reused) << 2);
        if let Some(accumulator) = load_summary {
            let (Ok(pid), Ok(working_set), Ok(thread_count)) = (
                i32::try_from(row.pid),
                i64::try_from(row.working_set),
                i32::try_from(row.thread_count),
            ) else {
                return false;
            };
            if accumulator
                .push(crate::adaptive_process_load::AdaptiveProcessLoadRow {
                    name: effective_name,
                    pid,
                    working_set,
                    cpu_ticks: row.cpu_ticks,
                    thread_count,
                    status,
                    previous_ticks,
                })
                .is_err()
            {
                return false;
            }
        } else {
            let _ = writeln!(
                output,
                "{}\t{}\t{}\t{}\t{}\t{}\t{}",
                effective_name,
                row.pid,
                row.working_set,
                row.cpu_ticks,
                row.thread_count,
                status,
                previous_ticks
            );
        }
        if let Some(history) = history.as_deref_mut() {
            if cpu_known {
                history.stage_adaptive_source(
                    row.pid,
                    row.name,
                    name_source,
                    row.cpu_ticks,
                    row.creation_time,
                );
            } else {
                history.stage_unreadable();
            }
        }
    } else if include_counters == 7 {
        let previous_ticks = if row.cpu_read {
            history
                .as_deref()
                .and_then(|history| {
                    history.previous_cpu_ticks(row.pid, row.name, row.creation_time)
                })
                .unwrap_or(-1)
        } else {
            -1
        };
        let _ = writeln!(
            output,
            "{}\t{}\t{}\t{}\t{}\t{}\t{}",
            row.name,
            row.pid,
            row.working_set,
            row.cpu_ticks,
            row.thread_count,
            status,
            previous_ticks
        );
        if let Some(history) = history.as_deref_mut() {
            if row.cpu_read {
                history.stage(row.pid, row.name, row.cpu_ticks, row.creation_time);
            } else {
                history.stage_unreadable();
            }
        }
    } else {
        let _ = writeln!(
            output,
            "{}\t{}\t{}\t{}\t{}\t{}",
            row.name, row.pid, row.working_set, row.cpu_ticks, row.thread_count, status
        );
    }
    true
}

pub(super) fn finish_process_snapshot(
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
