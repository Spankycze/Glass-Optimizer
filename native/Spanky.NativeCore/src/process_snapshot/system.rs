//! NtQuerySystemInformation sampling of the system process rows.

use super::push_utf16_lossy;
use crate::process_snapshot::row::process_image_stem;
use windows::Win32::System::WindowsProgramming::SYSTEM_PROCESS_INFORMATION;

#[derive(Clone, Copy)]
pub(crate) struct SystemProcessCounters {
    pub(crate) working_set: u64,
}

pub(crate) struct SystemProcessSnapshotRow {
    pub(crate) pid: u32,
    pub(crate) name_start: usize,
    pub(crate) name_len: usize,
    pub(crate) working_set: u64,
    pub(crate) thread_count: u32,
    pub(crate) cpu_ticks: u64,
    pub(crate) creation_time: u64,
}

pub(crate) struct SystemProcessSnapshot {
    pub(crate) rows: Vec<SystemProcessSnapshotRow>,
    pub(crate) names: String,
}

// Reserved1 carries CreateTime/UserTime/KernelTime; the layout is validated at runtime.
pub(crate) fn system_process_timing(entry: &SYSTEM_PROCESS_INFORMATION) -> Option<(u64, u64, u64)> {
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

pub(crate) fn system_process_timing_is_current(snapshot: Option<(u64, u64, u64)>) -> bool {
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
pub(crate) fn visit_system_process_information<F>(mut visit: F) -> Option<()>
where
    F: FnMut(&SYSTEM_PROCESS_INFORMATION),
{
    let mut bytes = PROCESS_TABLE_BYTES
        .load(std::sync::atomic::Ordering::Relaxed)
        .clamp(MIN_PROCESS_TABLE_BYTES, MAX_PROCESS_TABLE_BYTES);
    loop {
        if bytes > MAX_PROCESS_TABLE_BYTES {
            return None;
        }
        match unsafe { query_process_table(bytes) } {
            ProcessTableQuery::Failed => return None,
            ProcessTableQuery::Grow(required) => {
                PROCESS_TABLE_BYTES.fetch_max(required, std::sync::atomic::Ordering::Relaxed);
                bytes = required;
            }
            ProcessTableQuery::Filled { buffer, returned } => {
                return unsafe { walk_process_table(&buffer, returned, &mut visit) };
            }
        }
    }
}

const MIN_PROCESS_TABLE_BYTES: usize = 64 * 1024;
const MAX_PROCESS_TABLE_BYTES: usize = 64 * 1024 * 1024;

/// The largest table one query has filled, kept to size the next one.
static PROCESS_TABLE_BYTES: std::sync::atomic::AtomicUsize =
    std::sync::atomic::AtomicUsize::new(256 * 1024);

/// The scratch space one query fills, word-aligned and not yet initialized.
type ProcessTableBuffer = Vec<std::mem::MaybeUninit<u64>>;

/// What one `NtQuerySystemInformation` pass answered.
enum ProcessTableQuery {
    /// The kernel filled `returned` bytes of `buffer`.
    Filled {
        buffer: ProcessTableBuffer,
        returned: usize,
    },
    /// The buffer was too small: retry at this many bytes.
    Grow(usize),
    /// No verdict for this size.
    Failed,
}

unsafe fn query_process_table(bytes: usize) -> ProcessTableQuery {
    use windows::Wdk::System::SystemInformation::{
        NtQuerySystemInformation, SystemProcessInformation,
    };
    use windows::Win32::Foundation::NTSTATUS;

    let mut buffer =
        vec![std::mem::MaybeUninit::<u64>::uninit(); bytes.div_ceil(std::mem::size_of::<u64>())];
    let mut returned = 0u32;
    // SAFETY: NtQuerySystemInformation initializes the returned prefix; only that prefix is read below.
    let status = NtQuerySystemInformation(
        SystemProcessInformation,
        buffer.as_mut_ptr().cast(),
        (buffer.len() * std::mem::size_of::<u64>()) as u32,
        &mut returned,
    );
    if status == NTSTATUS(0xC0000004u32 as i32) {
        return ProcessTableQuery::Grow((returned as usize).max(bytes.saturating_mul(2)));
    }
    if status.0 < 0 || returned as usize > buffer.len() * 8 {
        return ProcessTableQuery::Failed;
    }
    ProcessTableQuery::Filled {
        buffer,
        returned: returned as usize,
    }
}

/// Walks the entries the kernel filled in, answering `None` for a list that
/// cannot be read to its end.
unsafe fn walk_process_table<F>(
    buffer: &[std::mem::MaybeUninit<u64>],
    length: usize,
    visit: &mut F,
) -> Option<()>
where
    F: FnMut(&SYSTEM_PROCESS_INFORMATION),
{
    let base = buffer.as_ptr().cast::<u8>();
    let mut offset = 0usize;
    loop {
        let remaining = length.checked_sub(offset)?;
        if remaining < std::mem::size_of::<SYSTEM_PROCESS_INFORMATION>() {
            return None;
        }
        let entry = unsafe { &*base.add(offset).cast::<SYSTEM_PROCESS_INFORMATION>() };
        if !process_entry_is_readable(entry, base, length) {
            return None;
        }
        visit(entry);
        match next_process_entry(entry, remaining)? {
            NextProcessEntry::End => return Some(()),
            NextProcessEntry::At(next) => offset = offset.checked_add(next)?,
        }
    }
}

/// Whether one entry's image name can be read: even length, and a buffer that
/// lies inside the filled region when it names one.
unsafe fn process_entry_is_readable(
    entry: &SYSTEM_PROCESS_INFORMATION,
    base: *const u8,
    length: usize,
) -> bool {
    let units = entry.ImageName.Length;
    if !units.is_multiple_of(2) {
        return false;
    }
    if units == 0 {
        return true;
    }
    if entry.ImageName.Buffer.is_null() {
        return false;
    }
    name_range_is_inside(entry.ImageName.Buffer.0, units, base, length).unwrap_or(false)
}

pub(super) fn name_range_is_inside(
    buffer: *const u16,
    units: u16,
    base: *const u8,
    length: usize,
) -> Option<bool> {
    let start = buffer as usize;
    let end = start.checked_add(units as usize)?;
    let buffer_end = (base as usize).checked_add(length)?;
    Some(buffer.is_aligned() && start >= base as usize && end <= buffer_end)
}

/// Where the entry list continues after one entry.
pub(super) enum NextProcessEntry {
    /// The list ends at this entry.
    End,
    /// The next entry sits this many bytes further.
    At(usize),
}

pub(super) fn next_process_entry(
    entry: &SYSTEM_PROCESS_INFORMATION,
    remaining: usize,
) -> Option<NextProcessEntry> {
    let next = entry.NextEntryOffset as usize;
    if next == 0 {
        return Some(NextProcessEntry::End);
    }
    if next < std::mem::size_of::<SYSTEM_PROCESS_INFORMATION>()
        || next > remaining
        || !next.is_multiple_of(8)
    {
        return None;
    }
    Some(NextProcessEntry::At(next))
}

pub(crate) fn query_system_process_snapshot() -> Option<SystemProcessSnapshot> {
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
pub(crate) fn query_system_process_counters()
-> Option<std::collections::HashMap<u32, SystemProcessCounters>> {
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
