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

/// The working-set leaders mode 4 reports, with their names held by index.
pub(super) struct TopWorkingSetCollection {
    entries: Vec<TopWorkingSetProcess>,
    names: Vec<u16>,
    next_index: usize,
}

mod part1;
mod part2;

#[allow(unused_imports)]
pub(crate) use part1::{write_process_snapshot};
#[allow(unused_imports)]
pub(super) use part1::{
    entry_is_usable, prepare_snapshot_history, thread_count_for, uses_system_rows,
};
#[allow(unused_imports)]
pub(super) use part2::{filetime_ticks, needs_process_handle};
