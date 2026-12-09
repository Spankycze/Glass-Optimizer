//! Serialises the whole process snapshot into the shared buffer.

use super::AdaptiveProcessSnapshotPolicy;
use super::finish_process_snapshot;
use crate::process_snapshot::row::ProcessCounterRow;
use crate::process_snapshot::row::TOP_WORKING_SET_COUNT;
use crate::process_snapshot::row::TopWorkingSetProcess;
use crate::process_snapshot::row::append_process_counter_row;
use crate::process_snapshot::row::process_image_stem;
use crate::process_snapshot::system::SystemProcessCounters;
use crate::process_snapshot::system::SystemProcessSnapshot;
use crate::process_snapshot::system::query_system_process_counters;
use crate::process_snapshot::system::query_system_process_snapshot;
use windows::Win32::Foundation::CloseHandle;
use windows::Win32::System::Diagnostics::ToolHelp::CreateToolhelp32Snapshot;
use windows::Win32::System::Diagnostics::ToolHelp::PROCESSENTRY32W;
use windows::Win32::System::Diagnostics::ToolHelp::Process32FirstW;
use windows::Win32::System::Diagnostics::ToolHelp::Process32NextW;
use windows::Win32::System::Diagnostics::ToolHelp::TH32CS_SNAPPROCESS;
use windows::Win32::System::Diagnostics::ToolHelp::TH32CS_SNAPTHREAD;
use windows::Win32::System::Diagnostics::ToolHelp::THREADENTRY32;
use windows::Win32::System::Diagnostics::ToolHelp::Thread32First;
use windows::Win32::System::Diagnostics::ToolHelp::Thread32Next;
use windows::Win32::System::ProcessStatus::GetProcessMemoryInfo;
use windows::Win32::System::ProcessStatus::PROCESS_MEMORY_COUNTERS;
use windows::Win32::System::Threading::GetProcessTimes;
use windows::Win32::System::Threading::OpenProcess;
use windows::Win32::System::Threading::PROCESS_QUERY_LIMITED_INFORMATION;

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
pub(super) fn uses_system_rows(mode: i32) -> bool {
    matches!(mode, 3 | 6 | 7 | 8)
}

/// Starts the CPU history pass the mode needs, answering `false` when a handle
/// it requires is missing.
pub(super) fn prepare_snapshot_history(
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
unsafe fn write_system_rows(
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
unsafe fn write_toolhelp_snapshot(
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

/// What one process entry contributed, and which of those reads succeeded.
#[derive(Default)]
pub(super) struct EntryCounters {
    pub(super) working_set: u64,
    pub(super) cpu_ticks: u64,
    pub(super) private_bytes: u64,
    pub(super) creation_time: Option<u64>,
    pub(super) memory_read: bool,
    pub(super) cpu_read: bool,
    pub(super) private_read: bool,
}

/// Per-entry thread counts, or why they are missing.
pub(super) enum ThreadCounts {
    /// This mode reads thread counts from the system-wide counters instead.
    NotRequested,
    Counts(std::collections::HashMap<u32, u32>),
    Failed,
}

/// Counts the threads of every process, which only the modes that report them
/// ask for, and only when the system-wide counters already answered.
unsafe fn collect_thread_counts(mode: i32, has_system_counters: bool) -> ThreadCounts {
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

pub(super) fn thread_count_for(threads: &ThreadCounts, mode: i32, pid: u32) -> u32 {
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
unsafe fn write_toolhelp_entry(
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
pub(super) fn entry_is_usable(mode: i32, counters: &EntryCounters) -> bool {
    match mode {
        2 | 4 => counters.memory_read,
        5 => counters.private_read && counters.cpu_read,
        _ => true,
    }
}

/// Collects what the mode needs from the system counters and, when they leave
/// a gap, from one process handle.
///
/// # Safety
/// `pid` must name a live process; the handle is opened, used and closed here.
unsafe fn read_entry_counters(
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

pub(super) fn needs_process_handle(mode: i32, memory_read: bool) -> bool {
    (mode != 2 && mode != 4) || !memory_read
}

unsafe fn memory_counters(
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

unsafe fn read_memory_counters(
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

unsafe fn read_private_counters(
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

pub(super) fn filetime_ticks(time: windows::Win32::Foundation::FILETIME) -> u64 {
    (u64::from(time.dwHighDateTime) << 32) | u64::from(time.dwLowDateTime)
}

unsafe fn read_time_counters(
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
unsafe fn append_entry_row(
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

/// The working-set leaders mode 4 reports, with their names held by index.
pub(super) struct TopWorkingSetCollection {
    entries: Vec<TopWorkingSetProcess>,
    names: Vec<u16>,
    next_index: usize,
}

impl TopWorkingSetCollection {
    pub(super) fn new(used: bool) -> Self {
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

    pub(super) fn keep(&mut self, pid: u32, name_units: &[u16], working_set: u64) {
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

    pub(super) fn append_rows(&self, output: &mut String) {
        use std::fmt::Write;

        for entry in &self.entries {
            let name = String::from_utf16_lossy(
                &self.names[entry.name_start..entry.name_start + entry.name_length],
            );
            let _ = writeln!(output, "{}\t{}\t{}\t0", name, entry.pid, entry.working_set);
        }
    }
}
