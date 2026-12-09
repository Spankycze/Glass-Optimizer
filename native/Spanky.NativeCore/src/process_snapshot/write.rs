use windows::Win32::Foundation::CloseHandle;
use windows::Win32::System::Diagnostics::ToolHelp::{
    CreateToolhelp32Snapshot, Process32FirstW, Process32NextW, Thread32First, Thread32Next,
    PROCESSENTRY32W, TH32CS_SNAPPROCESS, TH32CS_SNAPTHREAD, THREADENTRY32,
};
use windows::Win32::System::ProcessStatus::{GetProcessMemoryInfo, PROCESS_MEMORY_COUNTERS};
use windows::Win32::System::Threading::{
    GetProcessTimes, OpenProcess, PROCESS_QUERY_LIMITED_INFORMATION,
};

use super::row::{append_process_counter_row, finish_process_snapshot, ProcessCounterRow};
use super::system::{query_system_process_counters, query_system_process_snapshot};
use super::{process_image_stem, spanky_get_process_snapshot_utf8, AdaptiveProcessSnapshotPolicy};

const TOP_WORKING_SET_COUNT: usize = 30;

struct TopWorkingSetProcess {
    name_start: usize,
    name_length: usize,
    pid: u32,
    working_set: u64,
    index: usize,
}

pub(crate) unsafe fn write_process_snapshot(
    buffer: *mut u8,
    capacity: usize,
    include_counters: i32,
    mut history: Option<&mut crate::process_cpu_history::ProcessCpuHistory>,
    adaptive: Option<AdaptiveProcessSnapshotPolicy>,
    mut load_summary: Option<&mut crate::adaptive_process_load::AdaptiveProcessLoadAccumulator>,
) -> isize {
    use std::fmt::Write;
    if buffer.is_null() && capacity != 0 {
        return -1;
    }
    if load_summary.is_some() && include_counters != 8 {
        return -1;
    }
    if include_counters == 8 {
        let Some(history) = history.as_deref_mut() else {
            return -1;
        };
        if adaptive.is_none() {
            return -1;
        }
        history.begin_prepare();
    } else if include_counters == 7 {
        let Some(history) = history.as_deref_mut() else {
            return -1;
        };
        history.begin_prepare();
    }
    let system_rows = if matches!(include_counters, 3 | 6 | 7 | 8) {
        query_system_process_snapshot()
    } else {
        None
    };
    let mut output = match (&system_rows, &load_summary) {
        (Some(snapshot), None) => String::with_capacity(snapshot.rows.len().saturating_mul(48)),
        _ => String::new(),
    };
    if let Some(snapshot) = system_rows {
        for row in &snapshot.rows {
            let cpu_read = row.creation_time != 0;
            let name = &snapshot.names[row.name_start..row.name_start + row.name_len];
            if !append_process_counter_row(
                &mut output,
                include_counters,
                ProcessCounterRow {
                    pid: row.pid,
                    name,
                    working_set: row.working_set,
                    cpu_ticks: row.cpu_ticks,
                    thread_count: row.thread_count,
                    memory_read: true,
                    cpu_read,
                    creation_time: (row.creation_time != 0).then_some(row.creation_time),
                },
                &mut history,
                adaptive,
                load_summary.as_deref_mut(),
            ) {
                return -1;
            }
        }
        return finish_process_snapshot(
            buffer,
            capacity,
            include_counters,
            output,
            history,
            load_summary,
        );
    }
    let Ok(snapshot) = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0) else {
        return -1;
    };
    let system_counters = if matches!(include_counters, 2 | 4) {
        query_system_process_counters()
    } else {
        None
    };
    let thread_counts = if matches!(include_counters, 3 | 8) && system_counters.is_none() {
        let thread_snapshot = match CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD, 0) {
            Ok(snapshot) => snapshot,
            Err(_) => {
                let _ = CloseHandle(snapshot);
                return -1;
            }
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
        Some(counts)
    } else {
        None
    };
    let mut top_entries: Vec<TopWorkingSetProcess> = Vec::new();
    let mut top_names: Vec<u16> = Vec::new();
    let mut top_candidate_index = 0usize;
    if include_counters == 4 {
        top_entries.reserve(TOP_WORKING_SET_COUNT);
        top_names.reserve(1024);
    }
    let mut entry = PROCESSENTRY32W {
        dwSize: std::mem::size_of::<PROCESSENTRY32W>() as u32,
        ..Default::default()
    };
    let mut has_entry = Process32FirstW(snapshot, &mut entry).is_ok();
    while has_entry {
        let pid = entry.th32ProcessID;
        if pid != 0 {
            let end = entry
                .szExeFile
                .iter()
                .position(|&value| value == 0)
                .unwrap_or(entry.szExeFile.len());
            let name_units = process_image_stem(&entry.szExeFile[..end]);
            let owned_name = if include_counters == 4 {
                String::new()
            } else {
                String::from_utf16_lossy(name_units)
            };
            let name = owned_name.as_str();
            let (mut working_set, mut cpu_ticks, mut private_bytes, mut creation_time) =
                (0u64, 0u64, 0u64, None::<u64>);
            let (mut memory_read, mut cpu_read, mut private_read) = (false, false, false);
            if include_counters != 0 {
                memory_read = if let Some(counters) = system_counters.as_ref() {
                    counters
                        .get(&pid)
                        .map(|value| {
                            working_set = value.working_set;
                            true
                        })
                        .unwrap_or(false)
                } else {
                    false
                };
                // Activity consumes only the working set. Its system-wide
                // snapshot already supplies that value, so avoid opening a
                // process handle solely to collect unused CPU ticks.
                if (include_counters != 2 && include_counters != 4) || !memory_read {
                    if let Ok(handle) = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid) {
                        if !memory_read {
                            let mut counters = PROCESS_MEMORY_COUNTERS {
                                cb: std::mem::size_of::<PROCESS_MEMORY_COUNTERS>() as u32,
                                ..Default::default()
                            };
                            memory_read = GetProcessMemoryInfo(
                                handle,
                                &mut counters,
                                std::mem::size_of::<PROCESS_MEMORY_COUNTERS>() as u32,
                            )
                            .is_ok();
                            if memory_read {
                                working_set = counters.WorkingSetSize as u64;
                                private_bytes = counters.PagefileUsage as u64;
                                private_read = true;
                            }
                        }
                        if include_counters == 5 && !private_read {
                            let mut counters = PROCESS_MEMORY_COUNTERS {
                                cb: std::mem::size_of::<PROCESS_MEMORY_COUNTERS>() as u32,
                                ..Default::default()
                            };
                            private_read = GetProcessMemoryInfo(
                                handle,
                                &mut counters,
                                std::mem::size_of::<PROCESS_MEMORY_COUNTERS>() as u32,
                            )
                            .is_ok();
                            if private_read {
                                private_bytes = counters.PagefileUsage as u64;
                                if !memory_read {
                                    working_set = counters.WorkingSetSize as u64;
                                    memory_read = true;
                                }
                            }
                        }
                        if include_counters != 2 && include_counters != 4 {
                            let (mut creation, mut exit, mut kernel, mut user) = (
                                windows::Win32::Foundation::FILETIME::default(),
                                windows::Win32::Foundation::FILETIME::default(),
                                windows::Win32::Foundation::FILETIME::default(),
                                windows::Win32::Foundation::FILETIME::default(),
                            );
                            if GetProcessTimes(
                                handle,
                                &mut creation,
                                &mut exit,
                                &mut kernel,
                                &mut user,
                            )
                            .is_ok()
                            {
                                cpu_read = true;
                                let ticks = |time: windows::Win32::Foundation::FILETIME| {
                                    (u64::from(time.dwHighDateTime) << 32)
                                        | u64::from(time.dwLowDateTime)
                                };
                                creation_time = Some(ticks(creation));
                                cpu_ticks = ticks(kernel).saturating_add(ticks(user));
                            }
                        }
                        let _ = CloseHandle(handle);
                    }
                }
                if include_counters == 2 && !memory_read {
                    has_entry = Process32NextW(snapshot, &mut entry).is_ok();
                    continue;
                }
                if include_counters == 4 && !memory_read {
                    has_entry = Process32NextW(snapshot, &mut entry).is_ok();
                    continue;
                }
                if include_counters == 5 && (!private_read || !cpu_read) {
                    has_entry = Process32NextW(snapshot, &mut entry).is_ok();
                    continue;
                }
            }
            if include_counters == 4 {
                let index = top_candidate_index;
                top_candidate_index += 1;
                let insert_at = top_entries.partition_point(|entry| {
                    entry.working_set > working_set
                        || (entry.working_set == working_set && entry.index < index)
                });
                if top_entries.len() < TOP_WORKING_SET_COUNT || insert_at < TOP_WORKING_SET_COUNT {
                    if top_entries.len() == TOP_WORKING_SET_COUNT {
                        top_entries.pop();
                    }
                    let name_start = top_names.len();
                    top_names.extend_from_slice(name_units);
                    top_entries.insert(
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
            } else if matches!(include_counters, 3 | 6 | 7 | 8) {
                let thread_count = if matches!(include_counters, 3 | 8) {
                    thread_counts
                        .as_ref()
                        .and_then(|counts| counts.get(&pid))
                        .copied()
                        .unwrap_or(0)
                } else {
                    0
                };
                if !append_process_counter_row(
                    &mut output,
                    include_counters,
                    ProcessCounterRow {
                        pid,
                        name,
                        working_set,
                        cpu_ticks,
                        thread_count,
                        memory_read,
                        cpu_read,
                        creation_time,
                    },
                    &mut history,
                    adaptive,
                    load_summary.as_deref_mut(),
                ) {
                    let _ = CloseHandle(snapshot);
                    return -1;
                }
            } else if include_counters == 5 {
                let _ = writeln!(
                    output,
                    "{}\t{}\t{}\t{}\t{}\t{}",
                    name, pid, private_bytes, cpu_ticks, working_set, 3u32
                );
            } else {
                let _ = writeln!(output, "{}\t{}\t{}\t{}", name, pid, working_set, cpu_ticks);
            }
        }
        has_entry = Process32NextW(snapshot, &mut entry).is_ok();
    }
    if include_counters == 4 {
        for entry in top_entries {
            let name = String::from_utf16_lossy(
                &top_names[entry.name_start..entry.name_start + entry.name_length],
            );
            let _ = writeln!(output, "{}\t{}\t{}\t0", name, entry.pid, entry.working_set);
        }
    }
    let _ = CloseHandle(snapshot);
    finish_process_snapshot(
        buffer,
        capacity,
        include_counters,
        output,
        history,
        load_summary,
    )
}

/// Renders the process table straight into a buffer and remembers the last
/// accepted length. A size query is not a cheap metadata call here: rendering
/// the table is what discovers its length, so the null-buffer pass enumerates
/// every process, thread and working set only to throw the rows away.
pub(super) fn render_process_snapshot(mode: i32) -> Option<Vec<u8>> {
    const MAX_SNAPSHOT_BYTES: usize = 16 * 1024 * 1024;
    static LAST_SNAPSHOT_BYTES: std::sync::atomic::AtomicUsize =
        std::sync::atomic::AtomicUsize::new(0);
    let mut snapshot_size = LAST_SNAPSHOT_BYTES
        .load(std::sync::atomic::Ordering::Relaxed)
        .clamp(256 * 1024, MAX_SNAPSHOT_BYTES);
    // Processes appear and vanish faster than one enumeration takes, so the
    // guess is routinely smaller than the list the fill pass renders. Retrying
    // at the size the fill pass demanded keeps a busy machine from turning a
    // perfectly readable process list into no verdict.
    for _ in 0..4 {
        let mut candidate = vec![0u8; snapshot_size];
        let written = unsafe {
            spanky_get_process_snapshot_utf8(candidate.as_mut_ptr(), candidate.len(), mode)
        };
        // A zero-length table is no verdict, same as the old size query.
        if written > 0 && written as usize <= candidate.len() {
            candidate.truncate(written as usize);
            LAST_SNAPSHOT_BYTES.store(
                written as usize + 4096,
                std::sync::atomic::Ordering::Relaxed,
            );
            return Some(candidate);
        }
        let Some(needed) = (written < 0 && written != isize::MIN).then_some(written.unsigned_abs())
        else {
            break;
        };
        if needed > MAX_SNAPSHOT_BYTES {
            break;
        }
        snapshot_size = needed;
    }
    None
}
