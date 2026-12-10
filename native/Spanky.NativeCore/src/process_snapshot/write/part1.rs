use super::*;
use super::part2::*;

pub(crate) unsafe fn write_process_snapshot(
    buffer: *mut u8,
    capacity: usize,
    include_counters: i32,
    mut history: Option<&mut crate::process_cpu_history::ProcessCpuHistory>,
    adaptive: Option<AdaptiveProcessSnapshotPolicy>,
    load_summary: Option<&mut crate::adaptive_process_load::AdaptiveProcessLoadAccumulator>,
) -> isize {
    if buffer.is_null() && capacity != 0 {
        return -1;
    }
    if load_summary.is_some() && include_counters != 8 {
        return -1;
    }
    if !prepare_snapshot_history(include_counters, &mut history, adaptive) {
        return -1;
    }
    if uses_system_rows(include_counters) {
        if let Some(snapshot) = query_system_process_snapshot() {
            return unsafe {
                write_system_rows(
                    buffer,
                    capacity,
                    include_counters,
                    &snapshot,
                    history,
                    adaptive,
                    load_summary,
                )
            };
        }
    }
    unsafe {
        write_toolhelp_snapshot(
            buffer,
            capacity,
            include_counters,
            history,
            adaptive,
            load_summary,
        )
    }
}

/// The modes that answer from one system-wide pass instead of the Toolhelp walk.
pub(in super::super) fn uses_system_rows(mode: i32) -> bool {
    matches!(mode, 3 | 6 | 7 | 8)
}

/// Starts the CPU history pass the mode needs, answering `false` when a handle
/// it requires is missing.
pub(in super::super) fn prepare_snapshot_history(
    mode: i32,
    history: &mut Option<&mut crate::process_cpu_history::ProcessCpuHistory>,
    adaptive: Option<AdaptiveProcessSnapshotPolicy>,
) -> bool {
    match mode {
        8 => {
            let Some(history) = history.as_deref_mut() else {
                return false;
            };
            if adaptive.is_none() {
                return false;
            }
            history.begin_prepare();
            true
        }
        7 => {
            let Some(history) = history.as_deref_mut() else {
                return false;
            };
            history.begin_prepare();
            true
        }
        _ => true,
    }
}

/// Writes the rows one system-wide pass produced.
pub(super) unsafe fn write_system_rows(
    buffer: *mut u8,
    capacity: usize,
    mode: i32,
    snapshot: &SystemProcessSnapshot,
    mut history: Option<&mut crate::process_cpu_history::ProcessCpuHistory>,
    adaptive: Option<AdaptiveProcessSnapshotPolicy>,
    mut load_summary: Option<&mut crate::adaptive_process_load::AdaptiveProcessLoadAccumulator>,
) -> isize {
    let mut output = if load_summary.is_none() {
        String::with_capacity(snapshot.rows.len().saturating_mul(48))
    } else {
        String::new()
    };
    for row in &snapshot.rows {
        let name = &snapshot.names[row.name_start..row.name_start + row.name_len];
        let appended = append_process_counter_row(
            &mut output,
            mode,
            ProcessCounterRow {
                pid: row.pid,
                name,
                working_set: row.working_set,
                cpu_ticks: row.cpu_ticks,
                thread_count: row.thread_count,
                memory_read: true,
                cpu_read: row.creation_time != 0,
                creation_time: (row.creation_time != 0).then_some(row.creation_time),
            },
            &mut history,
            adaptive,
            load_summary.as_deref_mut(),
        );
        if !appended {
            return -1;
        }
    }
    finish_process_snapshot(buffer, capacity, mode, output, history, load_summary)
}

/// Writes the rows the Toolhelp walk produces.
pub(super) unsafe fn write_toolhelp_snapshot(
    buffer: *mut u8,
    capacity: usize,
    mode: i32,
    mut history: Option<&mut crate::process_cpu_history::ProcessCpuHistory>,
    adaptive: Option<AdaptiveProcessSnapshotPolicy>,
    mut load_summary: Option<&mut crate::adaptive_process_load::AdaptiveProcessLoadAccumulator>,
) -> isize {
    let Ok(snapshot) = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0) else {
        return -1;
    };
    let system_counters = if matches!(mode, 2 | 4) {
        query_system_process_counters()
    } else {
        None
    };
    let threads = unsafe { collect_thread_counts(mode, system_counters.is_some()) };
    if let ThreadCounts::Failed = threads {
        let _ = CloseHandle(snapshot);
        return -1;
    }
    let mut output = String::new();
    let mut top = TopWorkingSetCollection::new(mode == 4);
    let mut entry = PROCESSENTRY32W {
        dwSize: std::mem::size_of::<PROCESSENTRY32W>() as u32,
        ..Default::default()
    };
    let mut has_entry = Process32FirstW(snapshot, &mut entry).is_ok();
    while has_entry {
        let written = write_toolhelp_entry(
            &entry,
            mode,
            system_counters.as_ref(),
            &threads,
            &mut top,
            &mut output,
            &mut history,
            adaptive,
            &mut load_summary,
        );
        if !written {
            let _ = CloseHandle(snapshot);
            return -1;
        }
        has_entry = Process32NextW(snapshot, &mut entry).is_ok();
    }
    if mode == 4 {
        top.append_rows(&mut output);
    }
    let _ = CloseHandle(snapshot);
    finish_process_snapshot(buffer, capacity, mode, output, history, load_summary)
}

/// Counts the threads of every process, which only the modes that report them
/// ask for, and only when the system-wide counters already answered.
pub(super) unsafe fn collect_thread_counts(mode: i32, has_system_counters: bool) -> ThreadCounts {
    if !matches!(mode, 3 | 8) || has_system_counters {
        return ThreadCounts::NotRequested;
    }
    let Ok(thread_snapshot) = CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD, 0) else {
        return ThreadCounts::Failed;
    };
    let mut counts = std::collections::HashMap::<u32, u32>::new();
    let mut thread = THREADENTRY32 {
        dwSize: std::mem::size_of::<THREADENTRY32>() as u32,
        ..Default::default()
    };
    let mut has_thread = Thread32First(thread_snapshot, &mut thread).is_ok();
    while has_thread {
        let count = counts.entry(thread.th32OwnerProcessID).or_default();
        *count = count.saturating_add(1);
        has_thread = Thread32Next(thread_snapshot, &mut thread).is_ok();
    }
    let _ = CloseHandle(thread_snapshot);
    ThreadCounts::Counts(counts)
}

pub(in super::super) fn thread_count_for(threads: &ThreadCounts, mode: i32, pid: u32) -> u32 {
    if !matches!(mode, 3 | 8) {
        return 0;
    }
    match threads {
        ThreadCounts::Counts(counts) => counts.get(&pid).copied().unwrap_or(0),
        _ => 0,
    }
}

/// Writes one table entry; `false` aborts the whole snapshot.
#[allow(clippy::too_many_arguments)]
pub(super) unsafe fn write_toolhelp_entry(
    entry: &PROCESSENTRY32W,
    mode: i32,
    system_counters: Option<&std::collections::HashMap<u32, SystemProcessCounters>>,
    threads: &ThreadCounts,
    top: &mut TopWorkingSetCollection,
    output: &mut String,
    history: &mut Option<&mut crate::process_cpu_history::ProcessCpuHistory>,
    adaptive: Option<AdaptiveProcessSnapshotPolicy>,
    load_summary: &mut Option<&mut crate::adaptive_process_load::AdaptiveProcessLoadAccumulator>,
) -> bool {
    let pid = entry.th32ProcessID;
    if pid == 0 {
        return true;
    }
    let end = entry
        .szExeFile
        .iter()
        .position(|&value| value == 0)
        .unwrap_or(entry.szExeFile.len());
    let name_units = process_image_stem(&entry.szExeFile[..end]);
    let mut counters = EntryCounters::default();
    unsafe { read_entry_counters(mode, pid, system_counters, &mut counters) };
    if !entry_is_usable(mode, &counters) {
        return true;
    }
    if mode == 4 {
        top.keep(pid, name_units, counters.working_set);
        return true;
    }
    let name = String::from_utf16_lossy(name_units);
    unsafe {
        append_entry_row(
            mode,
            pid,
            &name,
            &counters,
            thread_count_for(threads, mode, pid),
            output,
            history,
            adaptive,
            load_summary,
        )
    }
}

/// The reads a mode cannot answer a row without.
pub(in super::super) fn entry_is_usable(mode: i32, counters: &EntryCounters) -> bool {
    match mode {
        2 | 4 => counters.memory_read,
        5 => counters.private_read && counters.cpu_read,
        _ => true,
    }
}
