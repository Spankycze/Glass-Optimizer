use std::fmt;
use std::io;

use serde::{Deserialize, Serialize};

use crate::time::DotNetDateTime;

/// Stabilní stavové třídy adaptive power runtime.
#[derive(Clone, Copy, Debug, Default, Eq, PartialEq)]
pub(crate) enum RuntimeMode {
    #[default]
    Unknown,
    Idle,
    Balanced,
    Performance,
}

impl RuntimeMode {
    pub(crate) fn from_ordinal(value: i32) -> Option<Self> {
        match value {
            0 => Some(Self::Unknown),
            1 => Some(Self::Idle),
            2 => Some(Self::Balanced),
            3 => Some(Self::Performance),
            _ => None,
        }
    }

    pub(crate) const fn ordinal(self) -> i32 {
        match self {
            Self::Unknown => 0,
            Self::Idle => 1,
            Self::Balanced => 2,
            Self::Performance => 3,
        }
    }

    pub(crate) const fn name(self) -> &'static str {
        match self {
            Self::Unknown => "Unknown",
            Self::Idle => "Idle",
            Self::Balanced => "Balanced",
            Self::Performance => "Performance",
        }
    }
}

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

/// Windows GUID v přesném C ABI rozložení; bez další závislosti.
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
#[repr(C)]
pub(crate) struct PowerGuid {
    pub data1: u32,
    pub data2: u16,
    pub data3: u16,
    pub data4: [u8; 8],
}

impl PowerGuid {
    pub(crate) fn parse(value: &str) -> io::Result<Self> {
        let hex = |text: &str| -> io::Result<u32> {
            u32::from_str_radix(text, 16)
                .map_err(|_| io::Error::new(io::ErrorKind::InvalidData, "Neplatné power GUID"))
        };
        if value.len() != 36
            || value.as_bytes().get(8) != Some(&b'-')
            || value.as_bytes().get(13) != Some(&b'-')
            || value.as_bytes().get(18) != Some(&b'-')
            || value.as_bytes().get(23) != Some(&b'-')
        {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "Neplatné power GUID",
            ));
        }
        let byte = |range: std::ops::Range<usize>| -> io::Result<u8> {
            let text = value
                .get(range)
                .ok_or_else(|| io::Error::new(io::ErrorKind::InvalidData, "Neplatné power GUID"))?;
            u8::from_str_radix(text, 16)
                .map_err(|_| io::Error::new(io::ErrorKind::InvalidData, "Neplatné power GUID"))
        };
        let data1 = value
            .get(0..8)
            .ok_or_else(|| io::Error::new(io::ErrorKind::InvalidData, "Neplatné power GUID"))?;
        let data2 = value
            .get(9..13)
            .ok_or_else(|| io::Error::new(io::ErrorKind::InvalidData, "Neplatné power GUID"))?;
        let data3 = value
            .get(14..18)
            .ok_or_else(|| io::Error::new(io::ErrorKind::InvalidData, "Neplatné power GUID"))?;
        Ok(Self {
            data1: hex(data1)?,
            data2: hex(data2)? as u16,
            data3: hex(data3)? as u16,
            data4: [
                byte(19..21)?,
                byte(21..23)?,
                byte(24..26)?,
                byte(26..28)?,
                byte(28..30)?,
                byte(30..32)?,
                byte(32..34)?,
                byte(34..36)?,
            ],
        })
    }
}

impl fmt::Display for PowerGuid {
    fn fmt(&self, formatter: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(
            formatter,
            "{:08x}-{:04x}-{:04x}-{:02x}{:02x}-{:02x}{:02x}{:02x}{:02x}{:02x}{:02x}",
            self.data1,
            self.data2,
            self.data3,
            self.data4[0],
            self.data4[1],
            self.data4[2],
            self.data4[3],
            self.data4[4],
            self.data4[5],
            self.data4[6],
            self.data4[7]
        )
    }
}

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub(crate) struct PowerModeInput {
    pub load: f64,
    pub raw_load: f64,
    pub package_power: f64,
    pub clock: f64,
    pub predicted_temperature: f64,
    pub confidence: f64,
    pub anomaly: f64,
    pub last_idle_exit_ticks: i64,
    pub last_transition_ticks: i64,
    pub now_ticks: i64,
    pub workload: i32,
    pub mode: i32,
    pub game_active: u8,
    pub real_idle: u8,
    pub user_input_idle: u8,
    pub smart_enabled: u8,
    pub prefer_idle: u8,
    pub package_power_present: u8,
    pub last_idle_exit_kind: u8,
    pub last_transition_kind: u8,
    pub now_kind: u8,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub(crate) struct PowerModeState {
    pub performance_votes: i32,
    pub idle_votes: i32,
    pub exit_votes: i32,
    pub thermal_votes: i32,
    pub deferred_transitions: i32,
}
