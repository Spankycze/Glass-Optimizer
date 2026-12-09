use std::collections::BTreeMap;

use serde::{Deserialize, Serialize};

use crate::time::DotNetDateTime;

use super::mode::*;

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub(crate) struct WorkloadStabilizerSnapshot {
    pub stable: i32,
    pub candidate: i32,
    pub votes: i32,
    pub last_observed_cpu_sample_ticks: i64,
}

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub(crate) struct PerformanceSample {
    pub ticks: i64,
    pub cpu: f64,
    pub memory: f64,
    pub delay: f64,
    pub fixed_work: f64,
    pub foreground: f64,
    pub temperature: f64,
    pub workload: *const u16,
    pub workload_len: u32,
    pub valid: u8,
    pub temperature_present: u8,
}

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub(crate) struct EppApproval {
    pub plan: *const u16,
    pub current_plan: *const u16,
    pub cpu: *const u16,
    pub plan_len: i32,
    pub current_plan_len: i32,
    pub cpu_len: i32,
    pub epp: i32,
    pub build: i32,
    pub current_build: i32,
    pub checked: i64,
    pub now: i64,
}

const _: () = assert!(std::mem::size_of::<PowerModeInput>() == 104);
const _: () = assert!(std::mem::align_of::<PowerModeInput>() == 8);
const _: () = assert!(std::mem::size_of::<PowerModeState>() == 20);
const _: () = assert!(std::mem::size_of::<WorkloadStabilizerSnapshot>() == 24);
const _: () = assert!(std::mem::size_of::<PerformanceSample>() == 72);
const _: () = assert!(std::mem::size_of::<EppApproval>() == 64);
const _: () = assert!(std::mem::size_of::<PowerGuid>() == 16);

#[derive(Clone, Debug, Default, Deserialize, Serialize)]
#[serde(default, rename_all = "PascalCase")]
pub(crate) struct OwnershipRecord {
    pub guid: String,
    pub setting: String,
    pub original: i32,
    pub applied: i32,
    pub managed: bool,
    pub suppressed: bool,
}

pub(crate) type OwnershipJournal = BTreeMap<String, OwnershipRecord>;

#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(default, rename_all = "PascalCase")]
pub(crate) struct SavedEppState {
    pub plan: String,
    pub windows_build: i32,
    pub epp: i32,
    pub checked_utc: DotNetDateTime,
    pub evidence: String,
    pub cpu_identity: String,
}

impl Default for SavedEppState {
    fn default() -> Self {
        Self {
            plan: String::new(),
            windows_build: 0,
            epp: 20,
            checked_utc: DotNetDateTime::MIN_VALUE,
            evidence: String::new(),
            cpu_identity: String::new(),
        }
    }
}

#[derive(Clone, Copy, Debug, Default)]
pub(crate) struct ForegroundIdentity {
    pub window: i64,
    pub process_id: i32,
}

#[derive(Clone, Copy, Debug, Default)]
pub(crate) struct ProcessTarget {
    pub instances: i32,
    pub pid: i32,
    pub flags: u32,
    pub working_set: i64,
    pub cpu_percent: f64,
}

impl ProcessTarget {
    pub(crate) fn cpu(self) -> Option<f64> {
        (self.instances == 1 && self.flags & 4 != 0 && self.cpu_percent.is_finite())
            .then_some(self.cpu_percent)
    }

    pub(crate) fn pid(self) -> Option<i32> {
        (self.instances == 1 && self.pid > 0).then_some(self.pid)
    }

    pub(crate) fn working_set(self) -> Option<i64> {
        (self.instances == 1 && self.flags & 2 != 0 && self.working_set >= 0)
            .then_some(self.working_set)
    }
}

#[derive(Clone, Debug, Default)]
pub(crate) struct RawProcessRow {
    pub name: String,
    pub pid: i32,
    pub working_set: i64,
    pub cpu_ticks: u64,
    pub thread_count: i32,
    pub status: u32,
    pub previous_cpu_ticks: i64,
}

#[derive(Clone, Debug, Default)]
pub(crate) struct ProcessSample {
    pub total_percent: f64,
    pub top_process: String,
    pub top_percent: f64,
    pub foreground_process: String,
    pub foreground_pid: i32,
    pub game_active: bool,
    pub representative_coverage: bool,
    pub comparable_count: i32,
    pub process_count: i32,
    pub thread_count: i32,
    pub one_drive: ProcessTarget,
    pub dropbox: ProcessTarget,
    pub q_bittorrent: ProcessTarget,
    pub search_indexer: ProcessTarget,
    pub search_protocol_host: ProcessTarget,
    pub search_filter_host: ProcessTarget,
    pub one_drive_working_set_mib: Option<f64>,
    pub dropbox_working_set_mib: Option<f64>,
    pub search_indexer_working_set_mib: Option<f64>,
    pub search_protocol_host_working_set_mib: Option<f64>,
    pub search_filter_host_working_set_mib: Option<f64>,
    pub q_bittorrent_working_set_mib: Option<f64>,
    pub working_set_observed_utc: Option<DotNetDateTime>,
}

#[derive(Clone, Debug)]
pub(crate) struct ReducedSummary {
    pub flags: u32,
    pub process_count: i32,
    pub thread_count: i32,
    pub comparable_count: i32,
    pub total_percent: f64,
    pub foreground_process: String,
    pub top_process: String,
    pub top_percent: f64,
    pub retained: Vec<u8>,
    pub targets: [ProcessTarget; 7],
}
