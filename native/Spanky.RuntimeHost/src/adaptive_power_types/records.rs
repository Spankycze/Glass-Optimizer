use std::collections::BTreeMap;

use serde::{Deserialize, Serialize};

use crate::time::DotNetDateTime;

/// Veřejný stav publikovaný do stávajícího adaptive-power-runtime.json.
#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(default, rename_all = "PascalCase")]
pub struct AdaptivePowerRuntimeStatus {
    pub updated_utc: DotNetDateTime,
    pub mode: String,
    pub load_percent: f64,
    pub blocker: String,
    pub temperature_c: Option<f64>,
    // Managed AdaptivePowerRuntimeStatus píše `ClockMHz` a `…WorkingSetMiB`;
    // PascalCase z nich dělá `ClockMhz`/`…Mib` a System.Text.Json porovnává
    // jména case-sensitively, takže by se hodnota na obou stranách ztratila.
    #[serde(rename = "ClockMHz")]
    pub clock_mhz: Option<f64>,
    pub package_power_w: Option<f64>,
    pub real_idle: bool,
    pub game_active: bool,
    pub epp: i32,
    pub boost: i32,
    pub workload: String,
    pub epp_evidence: String,
    pub top_cpu_process: String,
    pub top_cpu_process_percent: f64,
    pub foreground_process: String,
    pub one_drive_cpu_percent: Option<f64>,
    pub dropbox_cpu_percent: Option<f64>,
    pub one_drive_instance_count: i32,
    pub dropbox_instance_count: i32,
    pub search_indexer_cpu_percent: Option<f64>,
    pub search_protocol_host_cpu_percent: Option<f64>,
    pub search_filter_host_cpu_percent: Option<f64>,
    pub search_indexer_instance_count: i32,
    pub search_protocol_host_instance_count: i32,
    pub search_filter_host_instance_count: i32,
    pub foreground_process_id: i32,
    pub one_drive_process_id: i32,
    pub dropbox_process_id: i32,
    pub search_indexer_process_id: i32,
    pub search_protocol_host_process_id: i32,
    pub search_filter_host_process_id: i32,
    #[serde(rename = "OneDriveWorkingSetMiB")]
    pub one_drive_working_set_mib: Option<f64>,
    #[serde(rename = "DropboxWorkingSetMiB")]
    pub dropbox_working_set_mib: Option<f64>,
    #[serde(rename = "SearchIndexerWorkingSetMiB")]
    pub search_indexer_working_set_mib: Option<f64>,
    #[serde(rename = "SearchProtocolHostWorkingSetMiB")]
    pub search_protocol_host_working_set_mib: Option<f64>,
    #[serde(rename = "SearchFilterHostWorkingSetMiB")]
    pub search_filter_host_working_set_mib: Option<f64>,
    pub working_set_observed_utc: DotNetDateTime,
    pub sampler_summary: String,
    pub process_cpu_observed_utc: DotNetDateTime,
    pub foreground_window_handle: i64,
    pub verified_power_setting_transitions_this_session: i32,
    pub deferred_ordinary_transition_evaluations_this_session: i32,
    pub epp_trial_opportunity_status: String,
    pub q_bittorrent_cpu_percent: Option<f64>,
    pub q_bittorrent_instance_count: i32,
    pub q_bittorrent_process_id: i32,
    #[serde(rename = "QBittorrentWorkingSetMiB")]
    pub q_bittorrent_working_set_mib: Option<f64>,
}

impl Default for AdaptivePowerRuntimeStatus {
    fn default() -> Self {
        Self {
            updated_utc: DotNetDateTime::MIN_VALUE,
            mode: "Observation (EPP unverified)".to_owned(),
            load_percent: 0.0,
            blocker: String::new(),
            temperature_c: None,
            clock_mhz: None,
            package_power_w: None,
            real_idle: false,
            game_active: false,
            epp: -1,
            boost: -1,
            workload: "Unknown".to_owned(),
            epp_evidence: String::new(),
            top_cpu_process: String::new(),
            top_cpu_process_percent: 0.0,
            foreground_process: String::new(),
            one_drive_cpu_percent: None,
            dropbox_cpu_percent: None,
            one_drive_instance_count: -1,
            dropbox_instance_count: -1,
            search_indexer_cpu_percent: None,
            search_protocol_host_cpu_percent: None,
            search_filter_host_cpu_percent: None,
            search_indexer_instance_count: -1,
            search_protocol_host_instance_count: -1,
            search_filter_host_instance_count: -1,
            foreground_process_id: 0,
            one_drive_process_id: 0,
            dropbox_process_id: 0,
            search_indexer_process_id: 0,
            search_protocol_host_process_id: 0,
            search_filter_host_process_id: 0,
            one_drive_working_set_mib: None,
            dropbox_working_set_mib: None,
            search_indexer_working_set_mib: None,
            search_protocol_host_working_set_mib: None,
            search_filter_host_working_set_mib: None,
            working_set_observed_utc: DotNetDateTime::MIN_VALUE,
            sampler_summary: String::new(),
            process_cpu_observed_utc: DotNetDateTime::MIN_VALUE,
            foreground_window_handle: 0,
            verified_power_setting_transitions_this_session: 0,
            deferred_ordinary_transition_evaluations_this_session: 0,
            epp_trial_opportunity_status: String::new(),
            q_bittorrent_cpu_percent: None,
            q_bittorrent_instance_count: -1,
            q_bittorrent_process_id: 0,
            q_bittorrent_working_set_mib: None,
        }
    }
}

#[derive(Clone, Debug, Eq, PartialEq)]
pub(crate) struct StatusCriticalKey {
    pub mode: String,
    pub game_active: bool,
    pub real_idle: bool,
    pub epp: i32,
    pub boost: i32,
    pub epp_evidence: String,
}

impl StatusCriticalKey {
    pub(crate) fn from_status(status: &AdaptivePowerRuntimeStatus) -> Self {
        Self {
            mode: status.mode.clone(),
            game_active: status.game_active,
            real_idle: status.real_idle,
            epp: status.epp,
            boost: status.boost,
            epp_evidence: status.epp_evidence.clone(),
        }
    }
}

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
