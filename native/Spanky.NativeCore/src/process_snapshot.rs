use windows::Win32::Foundation::CloseHandle;
use windows::Win32::System::Diagnostics::ToolHelp::{
    CreateToolhelp32Snapshot, Process32FirstW, Process32NextW, Thread32First, Thread32Next,
    PROCESSENTRY32W, TH32CS_SNAPPROCESS, TH32CS_SNAPTHREAD, THREADENTRY32,
};
use windows::Win32::System::ProcessStatus::{GetProcessMemoryInfo, PROCESS_MEMORY_COUNTERS};
use windows::Win32::System::Threading::{
    GetProcessTimes, OpenProcess, PROCESS_QUERY_LIMITED_INFORMATION,
};
use windows::Win32::System::WindowsProgramming::SYSTEM_PROCESS_INFORMATION;

use crate::clean_field;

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

const TOP_WORKING_SET_COUNT: usize = 30;

struct TopWorkingSetProcess {
    name_start: usize,
    name_length: usize,
    pid: u32,
    working_set: u64,
    index: usize,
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

struct ProcessCounterRow<'a> {
    pid: u32,
    name: &'a str,
    working_set: u64,
    cpu_ticks: u64,
    thread_count: u32,
    memory_read: bool,
    cpu_read: bool,
    creation_time: Option<u64>,
}

#[allow(clippy::too_many_arguments)]
fn append_process_counter_row(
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

/// Trims working sets in one native process-table pass, excluding newline-delimited UTF-8 names.
/// Returns 1 when the snapshot was processed (individual inaccessible processes are skipped), else 0.
/// # Safety
/// `protected_names` must point to `name_length` readable bytes.
/// Returns matching process identities as UTF-8 `name\tpid\n` records.
/// A null buffer/zero capacity returns the required size as a negative value.
/// # Safety
/// `names` must point to `name_length` readable UTF-8 bytes; output buffer must be writable.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_named_process_ids_utf8(
    buffer: *mut u8,
    capacity: usize,
    names: *const u8,
    name_length: usize,
) -> isize {
    use std::fmt::Write;
    if (buffer.is_null() && capacity != 0)
        || names.is_null()
        || name_length == 0
        || name_length > 1024 * 1024
    {
        return -1;
    }
    let Ok(names) = std::str::from_utf8(std::slice::from_raw_parts(names, name_length)) else {
        return -1;
    };
    let wanted: std::collections::HashSet<String> = names
        .split('\n')
        .filter(|name| !name.is_empty())
        .map(str::to_lowercase)
        .collect();
    if wanted.is_empty() {
        return -1;
    }
    let mut output = String::new();
    let mut probe = String::with_capacity(48);
    let Some(()) = visit_system_process_information(|entry| {
        let pid = entry.UniqueProcessId.0 as usize;
        if pid == 0 || pid > u32::MAX as usize {
            return;
        }
        let name_length = (entry.ImageName.Length / 2) as usize;
        if name_length == 0 {
            return;
        }
        // SAFETY: the query helper validated the UTF-16 buffer for this entry.
        let units = unsafe { std::slice::from_raw_parts(entry.ImageName.Buffer.0, name_length) };
        let full_name = String::from_utf16_lossy(units);
        let name = full_name
            .rsplit_once('.')
            .map(|(stem, _)| stem)
            .filter(|stem| !stem.is_empty())
            .unwrap_or(&full_name);
        probe.clear();
        probe.extend(name.chars().flat_map(char::to_lowercase));
        if wanted.contains(probe.as_str()) {
            let _ = writeln!(output, "{}\t{}", clean_field(name.to_string()), pid as u32);
        }
    }) else {
        return -1;
    };
    if output.is_empty() {
        output.push('\n');
    }
    let bytes = output.as_bytes();
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() {
        return if capacity == 0 {
            -(bytes.len() as isize)
        } else {
            -1
        };
    }
    if capacity < bytes.len() {
        return -(bytes.len() as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    bytes.len() as isize
}

/// Aggregates one process snapshot for a newline-separated, case-insensitive
/// set of executable names. Each output record is
/// `PROCESS_NAME\tCOUNT\tWORKING_SET_BYTES\tCPU_100NS_TICKS`.
/// The process table is sampled once in NativeCore; callers do not need to
/// materialize or open managed process wrappers for the requested names.
///
/// # Safety
/// `names` must point to `name_capacity` readable UTF-8 bytes, and `buffer`
/// must be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_named_process_aggregate_utf8(
    buffer: *mut u8,
    capacity: usize,
    names: *const u8,
    name_capacity: usize,
    include_counters: i32,
) -> isize {
    use std::collections::{HashMap, HashSet};
    use std::fmt::Write;
    use std::str;

    if names.is_null() || name_capacity == 0 || name_capacity > 1024 * 1024 {
        return -1;
    }
    let Ok(name_bytes) = str::from_utf8(std::slice::from_raw_parts(names, name_capacity)) else {
        return -1;
    };
    let wanted: HashSet<String> = name_bytes
        .split('\n')
        .map(str::trim)
        .filter(|name| !name.is_empty() && !name.contains(['\r', '\t']))
        .map(str::to_ascii_lowercase)
        .collect();
    if wanted.is_empty() {
        return 0;
    }

    let mut aggregates: HashMap<String, (u64, u64, u64)> = HashMap::new();
    if include_counters != 0 {
        // Mode 6 is mode 3 without the system-wide thread enumeration. The
        // aggregate reports presence, working set and CPU time only, so the thread
        // column it would have produced was parsed away by every consumer.
        let Some(snapshot) = render_process_snapshot(6) else {
            return -1;
        };
        let Ok(text) = str::from_utf8(&snapshot) else {
            return -1;
        };
        for line in text.lines() {
            let mut fields = line.split('\t');
            let Some(name) = fields.next() else { continue };
            let Some(_pid) = fields.next() else { continue };
            let Some(working_set) = fields.next().and_then(|value| value.parse::<u64>().ok())
            else {
                continue;
            };
            let Some(cpu_ticks) = fields.next().and_then(|value| value.parse::<u64>().ok()) else {
                continue;
            };
            let key = name.to_ascii_lowercase();
            if !wanted.contains(&key) {
                continue;
            }
            let entry = aggregates.entry(key).or_insert((0, 0, 0));
            entry.0 = entry.0.saturating_add(1);
            entry.1 = entry.1.saturating_add(working_set);
            entry.2 = entry.2.saturating_add(cpu_ticks);
        }
    } else {
        let Some(()) = visit_system_process_information(|entry| {
            let pid = entry.UniqueProcessId.0 as usize;
            if pid == 0 || pid > u32::MAX as usize {
                return;
            }
            let name_length = (entry.ImageName.Length / 2) as usize;
            if name_length == 0 {
                return;
            }
            // SAFETY: the query helper validated the UTF-16 buffer for this entry.
            let units =
                unsafe { std::slice::from_raw_parts(entry.ImageName.Buffer.0, name_length) };
            let name = clean_field(String::from_utf16_lossy(process_image_stem(units)));
            let key = name.to_ascii_lowercase();
            if wanted.contains(&key) {
                let entry = aggregates.entry(key).or_insert((0, 0, 0));
                entry.0 = entry.0.saturating_add(1);
            }
        }) else {
            return -1;
        };
    }

    let mut output = String::new();
    for (name, (count, working_set, cpu_ticks)) in aggregates {
        let _ = writeln!(output, "{name}\t{count}\t{working_set}\t{cpu_ticks}");
    }
    let bytes = output.as_bytes();
    if buffer.is_null() {
        return -(bytes.len() as isize);
    }
    if capacity < bytes.len() {
        return -(bytes.len() as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    bytes.len() as isize
}

/// Renders the process table straight into a buffer and remembers the last
/// accepted length. A size query is not a cheap metadata call here: rendering
/// the table is what discovers its length, so the null-buffer pass enumerates
/// every process, thread and working set only to throw the rows away.
fn render_process_snapshot(mode: i32) -> Option<Vec<u8>> {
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

#[derive(Clone, Copy)]
struct SystemProcessCounters {
    working_set: u64,
}

struct SystemProcessSnapshotRow {
    pid: u32,
    name_start: usize,
    name_len: usize,
    working_set: u64,
    thread_count: u32,
    cpu_ticks: u64,
    creation_time: u64,
}

struct SystemProcessSnapshot {
    rows: Vec<SystemProcessSnapshotRow>,
    names: String,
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

// Reserved1 carries CreateTime/UserTime/KernelTime; the layout is validated at runtime.
fn system_process_timing(entry: &SYSTEM_PROCESS_INFORMATION) -> Option<(u64, u64, u64)> {
    let read = |start: usize| {
        let bytes = entry
            .Reserved1
            .get(start..start.checked_add(8)?)?
            .try_into()
            .ok()?;
        Some(i64::from_le_bytes(bytes))
    };
    let creation = read(24)?;
    let user = read(32)?;
    let kernel = read(40)?;
    if creation <= 0 || user < 0 || kernel < 0 {
        return None;
    }
    Some((creation as u64, user as u64, kernel as u64))
}

fn system_process_timing_is_current(snapshot: Option<(u64, u64, u64)>) -> bool {
    use windows::Win32::Foundation::FILETIME;
    use windows::Win32::System::Threading::{GetCurrentProcess, GetProcessTimes};

    let Some((snapshot_creation, snapshot_user, snapshot_kernel)) = snapshot else {
        return false;
    };
    let (mut creation, mut exit, mut kernel, mut user) = (
        FILETIME::default(),
        FILETIME::default(),
        FILETIME::default(),
        FILETIME::default(),
    );
    if unsafe {
        GetProcessTimes(
            GetCurrentProcess(),
            &mut creation,
            &mut exit,
            &mut kernel,
            &mut user,
        )
    }
    .is_err()
    {
        return false;
    }
    let ticks =
        |time: FILETIME| (u64::from(time.dwHighDateTime) << 32) | u64::from(time.dwLowDateTime);
    ticks(creation) == snapshot_creation
        && ticks(user) >= snapshot_user
        && ticks(kernel) >= snapshot_kernel
}

// Presence-only queries avoid rendering the full Toolhelp table to TSV.
fn visit_system_process_information<F>(mut visit: F) -> Option<()>
where
    F: FnMut(&SYSTEM_PROCESS_INFORMATION),
{
    use windows::Wdk::System::SystemInformation::{
        NtQuerySystemInformation, SystemProcessInformation,
    };
    use windows::Win32::Foundation::NTSTATUS;

    static BUFFER_BYTES: std::sync::atomic::AtomicUsize =
        std::sync::atomic::AtomicUsize::new(256 * 1024);
    let mut bytes = BUFFER_BYTES
        .load(std::sync::atomic::Ordering::Relaxed)
        .clamp(64 * 1024, 64 * 1024 * 1024);
    loop {
        if bytes > 64 * 1024 * 1024 {
            return None;
        }
        let mut buffer = vec![
            std::mem::MaybeUninit::<u64>::uninit();
            bytes.div_ceil(std::mem::size_of::<u64>())
        ];
        let mut returned = 0u32;
        // SAFETY: NtQuerySystemInformation initializes the returned prefix; only that prefix is read below.
        let status = unsafe {
            NtQuerySystemInformation(
                SystemProcessInformation,
                buffer.as_mut_ptr().cast(),
                (buffer.len() * std::mem::size_of::<u64>()) as u32,
                &mut returned,
            )
        };
        if status == NTSTATUS(0xC0000004u32 as i32) {
            let required = (returned as usize).max(bytes.saturating_mul(2));
            BUFFER_BYTES.fetch_max(required, std::sync::atomic::Ordering::Relaxed);
            bytes = required;
            continue;
        }
        if status.0 < 0 || returned as usize > buffer.len() * 8 {
            return None;
        }

        let base = buffer.as_ptr().cast::<u8>();
        let length = returned as usize;
        let mut offset = 0usize;
        loop {
            let remaining = length.checked_sub(offset)?;
            if remaining < std::mem::size_of::<SYSTEM_PROCESS_INFORMATION>() {
                return None;
            }
            let entry = unsafe { &*base.add(offset).cast::<SYSTEM_PROCESS_INFORMATION>() };
            let name_in_buffer = if entry.ImageName.Length == 0 {
                true
            } else if entry.ImageName.Buffer.is_null() {
                false
            } else {
                let start = entry.ImageName.Buffer.0 as usize;
                let end = start.checked_add(entry.ImageName.Length as usize)?;
                let buffer_end = (base as usize).checked_add(length)?;
                entry.ImageName.Buffer.0.is_aligned() && start >= base as usize && end <= buffer_end
            };
            if entry.ImageName.Length % 2 != 0 || !name_in_buffer {
                return None;
            }
            visit(entry);
            let next = entry.NextEntryOffset as usize;
            if next == 0 {
                return Some(());
            }
            if next < std::mem::size_of::<SYSTEM_PROCESS_INFORMATION>()
                || next > remaining
                || !next.is_multiple_of(8)
            {
                return None;
            }
            offset = offset.checked_add(next)?;
        }
    }
}

fn query_system_process_snapshot() -> Option<SystemProcessSnapshot> {
    let mut rows = Vec::with_capacity(256);
    let mut names = String::with_capacity(6144);
    let current_pid = std::process::id();
    let mut current_timing = None;
    let mut valid = true;
    visit_system_process_information(|entry| {
        if !valid {
            return;
        }
        let pid = entry.UniqueProcessId.0 as usize;
        if pid == 0 {
            return;
        }
        if pid > u32::MAX as usize {
            valid = false;
            return;
        }
        let Some(timing) = system_process_timing(entry) else {
            valid = false;
            return;
        };
        let pid = pid as u32;
        if pid == current_pid {
            current_timing = Some(timing);
        }
        let name_length = (entry.ImageName.Length / 2) as usize;
        if name_length == 0 {
            valid = false;
            return;
        }
        // SAFETY: the query helper validated the UTF-16 buffer for this entry.
        let units = unsafe { std::slice::from_raw_parts(entry.ImageName.Buffer.0, name_length) };
        let stem = process_image_stem(units);
        let name_start = names.len();
        push_utf16_lossy(&mut names, stem);
        let name_len = names.len() - name_start;
        if name_len == 0 {
            valid = false;
            return;
        }
        let (creation, user, kernel) = timing;
        rows.push(SystemProcessSnapshotRow {
            pid,
            name_start,
            name_len,
            working_set: entry.WorkingSetSize as u64,
            thread_count: entry.NumberOfThreads,
            cpu_ticks: user.saturating_add(kernel),
            creation_time: creation,
        });
    })?;
    if !valid || !system_process_timing_is_current(current_timing) {
        return None;
    }
    Some(SystemProcessSnapshot { rows, names })
}

// SystemProcessInformation exposes resident working-set and thread counters in
// one read-only kernel snapshot, avoiding per-process access restrictions.
fn query_system_process_counters() -> Option<std::collections::HashMap<u32, SystemProcessCounters>>
{
    let mut result = std::collections::HashMap::with_capacity(256);
    visit_system_process_information(|entry| {
        let pid = entry.UniqueProcessId.0 as usize;
        if pid > 0 && pid <= u32::MAX as usize {
            result.insert(
                pid as u32,
                SystemProcessCounters {
                    working_set: entry.WorkingSetSize as u64,
                },
            );
        }
    })?;
    Some(result)
}
