use super::*;

/// Collects what the mode needs from the system counters and, when they leave
/// a gap, from one process handle.
///
/// # Safety
/// `pid` must name a live process; the handle is opened, used and closed here.
pub(super) unsafe fn read_entry_counters(
    mode: i32,
    pid: u32,
    system_counters: Option<&std::collections::HashMap<u32, SystemProcessCounters>>,
    counters: &mut EntryCounters,
) {
    if mode == 0 {
        return;
    }
    if let Some(value) = system_counters.and_then(|counters| counters.get(&pid)) {
        counters.working_set = value.working_set;
        counters.memory_read = true;
    }
    // Activity consumes only the working set. Its system-wide snapshot already
    // supplies that value, so avoid opening a process handle solely to collect
    // unused CPU ticks.
    if !needs_process_handle(mode, counters.memory_read) {
        return;
    }
    let Ok(handle) = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid) else {
        return;
    };
    if !counters.memory_read {
        read_memory_counters(handle, counters);
    }
    if mode == 5 && !counters.private_read {
        read_private_counters(handle, counters);
    }
    if mode != 2 && mode != 4 {
        read_time_counters(handle, counters);
    }
    let _ = CloseHandle(handle);
}

pub(in super::super) fn needs_process_handle(mode: i32, memory_read: bool) -> bool {
    (mode != 2 && mode != 4) || !memory_read
}

pub(super) unsafe fn memory_counters(
    handle: windows::Win32::Foundation::HANDLE,
) -> Option<PROCESS_MEMORY_COUNTERS> {
    let mut counters = PROCESS_MEMORY_COUNTERS {
        cb: std::mem::size_of::<PROCESS_MEMORY_COUNTERS>() as u32,
        ..Default::default()
    };
    GetProcessMemoryInfo(
        handle,
        &mut counters,
        std::mem::size_of::<PROCESS_MEMORY_COUNTERS>() as u32,
    )
    .ok()?;
    Some(counters)
}

pub(super) unsafe fn read_memory_counters(
    handle: windows::Win32::Foundation::HANDLE,
    counters: &mut EntryCounters,
) {
    let Some(memory) = memory_counters(handle) else {
        return;
    };
    counters.memory_read = true;
    counters.working_set = memory.WorkingSetSize as u64;
    counters.private_bytes = memory.PagefileUsage as u64;
    counters.private_read = true;
}

pub(super) unsafe fn read_private_counters(
    handle: windows::Win32::Foundation::HANDLE,
    counters: &mut EntryCounters,
) {
    let Some(memory) = memory_counters(handle) else {
        return;
    };
    counters.private_read = true;
    counters.private_bytes = memory.PagefileUsage as u64;
    if counters.memory_read {
        return;
    }
    counters.working_set = memory.WorkingSetSize as u64;
    counters.memory_read = true;
}

pub(in super::super) fn filetime_ticks(time: windows::Win32::Foundation::FILETIME) -> u64 {
    (u64::from(time.dwHighDateTime) << 32) | u64::from(time.dwLowDateTime)
}

pub(super) unsafe fn read_time_counters(
    handle: windows::Win32::Foundation::HANDLE,
    counters: &mut EntryCounters,
) {
    let mut creation = windows::Win32::Foundation::FILETIME::default();
    let mut exit = windows::Win32::Foundation::FILETIME::default();
    let mut kernel = windows::Win32::Foundation::FILETIME::default();
    let mut user = windows::Win32::Foundation::FILETIME::default();
    if GetProcessTimes(handle, &mut creation, &mut exit, &mut kernel, &mut user).is_err() {
        return;
    }
    counters.cpu_read = true;
    counters.creation_time = Some(filetime_ticks(creation));
    counters.cpu_ticks = filetime_ticks(kernel).saturating_add(filetime_ticks(user));
}

/// Writes one row for a usable entry; `false` aborts the whole snapshot.
#[allow(clippy::too_many_arguments)]
pub(super) unsafe fn append_entry_row(
    mode: i32,
    pid: u32,
    name: &str,
    counters: &EntryCounters,
    thread_count: u32,
    output: &mut String,
    history: &mut Option<&mut crate::process_cpu_history::ProcessCpuHistory>,
    adaptive: Option<AdaptiveProcessSnapshotPolicy>,
    load_summary: &mut Option<&mut crate::adaptive_process_load::AdaptiveProcessLoadAccumulator>,
) -> bool {
    use std::fmt::Write;

    if matches!(mode, 3 | 6 | 7 | 8) {
        return append_process_counter_row(
            output,
            mode,
            ProcessCounterRow {
                pid,
                name,
                working_set: counters.working_set,
                cpu_ticks: counters.cpu_ticks,
                thread_count,
                memory_read: counters.memory_read,
                cpu_read: counters.cpu_read,
                creation_time: counters.creation_time,
            },
            history,
            adaptive,
            load_summary.as_deref_mut(),
        );
    }
    if mode == 5 {
        let _ = writeln!(
            output,
            "{}\t{}\t{}\t{}\t{}\t{}",
            name, pid, counters.private_bytes, counters.cpu_ticks, counters.working_set, 3u32
        );
        return true;
    }
    let _ = writeln!(
        output,
        "{}\t{}\t{}\t{}",
        name, pid, counters.working_set, counters.cpu_ticks
    );
    true
}

impl TopWorkingSetCollection {
    pub(in super::super) fn new(used: bool) -> Self {
        let mut entries = Vec::new();
        let mut names = Vec::new();
        if used {
            entries.reserve(TOP_WORKING_SET_COUNT);
            names.reserve(1024);
        }
        Self {
            entries,
            names,
            next_index: 0,
        }
    }

    pub(in super::super) fn keep(&mut self, pid: u32, name_units: &[u16], working_set: u64) {
        let index = self.next_index;
        self.next_index += 1;
        let insert_at = self.entries.partition_point(|entry| {
            entry.working_set > working_set
                || (entry.working_set == working_set && entry.index < index)
        });
        if self.entries.len() >= TOP_WORKING_SET_COUNT && insert_at >= TOP_WORKING_SET_COUNT {
            return;
        }
        if self.entries.len() == TOP_WORKING_SET_COUNT {
            self.entries.pop();
        }
        let name_start = self.names.len();
        self.names.extend_from_slice(name_units);
        self.entries.insert(
            insert_at,
            TopWorkingSetProcess {
                name_start,
                name_length: name_units.len(),
                pid,
                working_set,
                index,
            },
        );
    }

    pub(in super::super) fn append_rows(&self, output: &mut String) {
        use std::fmt::Write;

        for entry in &self.entries {
            let name = String::from_utf16_lossy(
                &self.names[entry.name_start..entry.name_start + entry.name_length],
            );
            let _ = writeln!(output, "{}\t{}\t{}\t0", name, entry.pid, entry.working_set);
        }
    }
}
