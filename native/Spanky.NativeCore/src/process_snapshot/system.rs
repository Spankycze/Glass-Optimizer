use windows::Win32::System::WindowsProgramming::SYSTEM_PROCESS_INFORMATION;

use std::collections::HashMap;

use super::{process_image_stem, push_utf16_lossy};

#[derive(Clone, Copy)]
pub(super) struct SystemProcessCounters {
    pub(super) working_set: u64,
}

pub(super) struct SystemProcessSnapshotRow {
    pub(super) pid: u32,
    pub(super) name_start: usize,
    pub(super) name_len: usize,
    pub(super) working_set: u64,
    pub(super) thread_count: u32,
    pub(super) cpu_ticks: u64,
    pub(super) creation_time: u64,
}

pub(super) struct SystemProcessSnapshot {
    pub(super) rows: Vec<SystemProcessSnapshotRow>,
    pub(super) names: String,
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
pub(super) fn visit_system_process_information<F>(mut visit: F) -> Option<()>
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

pub(super) fn query_system_process_snapshot() -> Option<SystemProcessSnapshot> {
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
pub(super) fn query_system_process_counters() -> Option<HashMap<u32, SystemProcessCounters>> {
    let mut result = HashMap::with_capacity(256);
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
