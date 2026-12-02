use std::collections::BTreeMap;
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

struct Cursor<'a> {
    bytes: &'a [u8],
    offset: usize,
}

impl<'a> Cursor<'a> {
    fn new(bytes: &'a [u8]) -> Self {
        Self { bytes, offset: 0 }
    }

    fn take(&mut self, length: usize) -> io::Result<&'a [u8]> {
        let end = self
            .offset
            .checked_add(length)
            .ok_or_else(invalid_summary)?;
        let value = self
            .bytes
            .get(self.offset..end)
            .ok_or_else(invalid_summary)?;
        self.offset = end;
        Ok(value)
    }

    fn u32(&mut self) -> io::Result<u32> {
        let bytes: [u8; 4] = self.take(4)?.try_into().map_err(|_| invalid_summary())?;
        Ok(u32::from_le_bytes(bytes))
    }

    fn i32(&mut self) -> io::Result<i32> {
        let bytes: [u8; 4] = self.take(4)?.try_into().map_err(|_| invalid_summary())?;
        Ok(i32::from_le_bytes(bytes))
    }

    fn i64(&mut self) -> io::Result<i64> {
        let bytes: [u8; 8] = self.take(8)?.try_into().map_err(|_| invalid_summary())?;
        Ok(i64::from_le_bytes(bytes))
    }

    fn f64(&mut self) -> io::Result<f64> {
        let bytes: [u8; 8] = self.take(8)?.try_into().map_err(|_| invalid_summary())?;
        Ok(f64::from_le_bytes(bytes))
    }

    fn string(&mut self) -> io::Result<String> {
        let length = self.u32()? as usize;
        let bytes = self.take(length)?;
        String::from_utf8(bytes.to_vec()).map_err(|_| invalid_summary())
    }
}

fn invalid_summary() -> io::Error {
    io::Error::new(
        io::ErrorKind::InvalidData,
        "NativeCore adaptive process summary APL2 je neplatná",
    )
}

pub(crate) fn parse_reduced_summary(bytes: &[u8]) -> io::Result<ReducedSummary> {
    let mut cursor = Cursor::new(bytes);
    if cursor.take(4)? != b"APL2" {
        return Err(invalid_summary());
    }
    let flags = cursor.u32()?;
    if flags & !15 != 0 {
        return Err(invalid_summary());
    }
    let process_count = cursor.i32()?;
    let thread_count = cursor.i32()?;
    let comparable_count = cursor.i32()?;
    let invalid_deltas = cursor.i32()?;
    let reused_names = cursor.i32()?;
    let native_names = cursor.i32()?;
    if process_count > 16 * 1024 * 1024
        || [
            thread_count,
            comparable_count,
            invalid_deltas,
            reused_names,
            native_names,
        ]
        .iter()
        .any(|value| *value < 0)
        || comparable_count > process_count
        || invalid_deltas > process_count
        || reused_names > process_count
        || native_names != process_count - reused_names
    {
        return Err(invalid_summary());
    }
    let total_percent = cursor.f64()?;
    let foreground_process = cursor.string()?;
    let top_process = cursor.string()?;
    let top_percent = cursor.f64()?;
    let duplicate_working_set_candidates = cursor.i32()?;
    let retained_length = cursor.u32()? as usize;
    if retained_length != (process_count as usize).div_ceil(8)
        || duplicate_working_set_candidates < 0
        || !total_percent.is_finite()
        || !(0.0..=100.0).contains(&total_percent)
        || !top_percent.is_finite()
        || !(0.0..=100.0).contains(&top_percent)
    {
        return Err(invalid_summary());
    }
    let retained = cursor.take(retained_length)?.to_vec();
    let mut targets = [ProcessTarget::default(); 7];
    for target in &mut targets {
        *target = ProcessTarget {
            instances: cursor.i32()?,
            pid: cursor.i32()?,
            flags: cursor.u32()?,
            working_set: cursor.i64()?,
            cpu_percent: cursor.f64()?,
        };
        let comparable = target.flags & 1 != 0;
        let cpu_present = target.flags & 4 != 0;
        if target.instances < 0
            || target.instances > process_count
            || target.flags & !7 != 0
            || target.working_set < 0
            || (target.instances == 1 && target.pid <= 0)
            || (target.instances != 1 && target.pid != 0)
            || (cpu_present
                && (target.instances != 1
                    || !comparable
                    || !target.cpu_percent.is_finite()
                    || !(0.0..=100.0).contains(&target.cpu_percent)))
            || (!cpu_present && target.instances == 1 && comparable)
        {
            return Err(invalid_summary());
        }
    }
    if cursor.offset != bytes.len() {
        return Err(invalid_summary());
    }
    Ok(ReducedSummary {
        flags,
        process_count,
        thread_count,
        comparable_count,
        total_percent,
        foreground_process,
        top_process,
        top_percent,
        retained,
        targets,
    })
}

pub(crate) fn parse_process_snapshot(text: &str) -> io::Result<Vec<RawProcessRow>> {
    let mut rows = Vec::new();
    for line in text.lines() {
        if line.is_empty() {
            continue;
        }
        let fields: Vec<&str> = line.split('\t').collect();
        if fields.len() != 7
            || fields[0].is_empty()
            || fields[0].contains('\r')
            || fields[0].contains('\n')
        {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "NativeCore process snapshot TSV je neplatná",
            ));
        }
        let parse = |value: &str| -> io::Result<u64> {
            value.parse::<u64>().map_err(|_| {
                io::Error::new(
                    io::ErrorKind::InvalidData,
                    "Neplatný čítač process snapshot",
                )
            })
        };
        let pid = fields[1].parse::<i32>().map_err(|_| {
            io::Error::new(io::ErrorKind::InvalidData, "Neplatné PID process snapshot")
        })?;
        let previous = fields[6].parse::<i64>().map_err(|_| {
            io::Error::new(io::ErrorKind::InvalidData, "Neplatné předchozí CPU okno")
        })?;
        let status = parse(fields[5])?;
        if fields[0].trim().is_empty()
            || pid <= 0
            || parse(fields[2])? > i64::MAX as u64
            || parse(fields[4])? > i32::MAX as u64
            || status > 7
            || previous < -1
            || (status & 4 != 0 && previous < 0)
        {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "Neplatný řádek process snapshot",
            ));
        }
        rows.push(RawProcessRow {
            name: fields[0].to_owned(),
            pid,
            working_set: i64::try_from(parse(fields[2])?)
                .map_err(|_| io::Error::new(io::ErrorKind::InvalidData, "Přetéká working set"))?,
            cpu_ticks: parse(fields[3])?,
            thread_count: i32::try_from(parse(fields[4])?)
                .map_err(|_| io::Error::new(io::ErrorKind::InvalidData, "Přetéká počet vláken"))?,
            status: status as u32,
            previous_cpu_ticks: previous,
        });
    }
    Ok(rows)
}

#[cfg(test)]
mod tests {
    use super::AdaptivePowerRuntimeStatus;

    #[test]
    fn snapshot_keeps_the_managed_unit_spelling() {
        let managed_written = r#"{"UpdatedUtc":"2026-12-02T00:09:05.0865962Z","Mode":"Balanced","ClockMHz":356.0,"OneDriveWorkingSetMiB":12.5,"DropboxWorkingSetMiB":1.5,"SearchIndexerWorkingSetMiB":39.63,"SearchProtocolHostWorkingSetMiB":19.21,"SearchFilterHostWorkingSetMiB":4.25,"QBittorrentWorkingSetMiB":7.75}"#;
        let status: AdaptivePowerRuntimeStatus =
            serde_json::from_str(managed_written).expect("snapshot must load");
        assert_eq!(status.clock_mhz, Some(356.0));
        assert_eq!(status.one_drive_working_set_mib, Some(12.5));
        assert_eq!(status.dropbox_working_set_mib, Some(1.5));
        assert_eq!(status.search_indexer_working_set_mib, Some(39.63));
        assert_eq!(status.search_protocol_host_working_set_mib, Some(19.21));
        assert_eq!(status.search_filter_host_working_set_mib, Some(4.25));
        assert_eq!(status.q_bittorrent_working_set_mib, Some(7.75));
        let text = serde_json::to_string(&status).unwrap();
        for key in [
            "\"ClockMHz\"",
            "\"OneDriveWorkingSetMiB\"",
            "\"DropboxWorkingSetMiB\"",
            "\"SearchIndexerWorkingSetMiB\"",
            "\"SearchProtocolHostWorkingSetMiB\"",
            "\"SearchFilterHostWorkingSetMiB\"",
            "\"QBittorrentWorkingSetMiB\"",
        ] {
            assert!(text.contains(key), "host už nezapisuje {key}: {text}");
        }
    }
}
