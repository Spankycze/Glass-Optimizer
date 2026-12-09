use std::io;

use super::{AdaptivePowerRuntimeService, STATUS_RETRY_TICKS};
use crate::adaptive_power::ownership::{
    active_spanky_scheme, read_ac_setting, BOOST_SETTING, EPP_SETTING,
};
use crate::adaptive_power_types::{
    AdaptivePowerRuntimeStatus, PowerGuid, ProcessSample, RuntimeMode, StatusCriticalKey,
};
use crate::atomic_file;
use crate::logging;
use crate::native::AiWorkloadClass;
use crate::paths;
use crate::telemetry::CpuTelemetrySample;
use crate::time::{DotNetDateTime, TICKS_PER_SECOND};

const STATUS_ERROR_LOG_TICKS: i64 = 5 * 60 * TICKS_PER_SECOND;

/// Co tick zjistil a co se má propsat do statusu; drží pohromadě, aby čtení
/// aktuálních hodnot plánu i sestavení statusu zůstalo jeden krok.
pub(super) struct StatusInput<'a> {
    pub(super) telemetry: &'a CpuTelemetrySample,
    pub(super) load: f64,
    pub(super) process_sample: &'a ProcessSample,
    pub(super) real_idle: bool,
    pub(super) workload: AiWorkloadClass,
    pub(super) power_managed: bool,
    pub(super) epp_known: bool,
    pub(super) actual_epp: i32,
    pub(super) boost_known: bool,
    pub(super) boost: i32,
    pub(super) scheme_may_have_changed: bool,
    pub(super) plan: Option<&'a PowerGuid>,
}

impl AdaptivePowerRuntimeService {
    pub(super) fn build_status(
        &self,
        input: &StatusInput<'_>,
    ) -> io::Result<AdaptivePowerRuntimeStatus> {
        let process_sample = input.process_sample;
        let status_guid = if input.scheme_may_have_changed {
            active_spanky_scheme(&self.native)?
        } else {
            input.plan.copied()
        };
        let mut current_epp = -1;
        let mut current_boost = -1;
        if let Some(guid) = status_guid.as_ref() {
            let status_text = guid.to_string();
            let preflight_text = input.plan.map(ToString::to_string);
            if self.native.power_status_reuse(
                input.epp_known,
                input.scheme_may_have_changed,
                Some(&status_text),
                preflight_text.as_deref(),
            )? {
                current_epp = input.actual_epp;
            } else {
                current_epp = read_ac_setting(&self.native, guid, EPP_SETTING)?.unwrap_or(-1);
            }
            if self.native.power_status_reuse(
                input.boost_known,
                input.scheme_may_have_changed,
                Some(&status_text),
                preflight_text.as_deref(),
            )? {
                current_boost = input.boost;
            } else {
                current_boost = read_ac_setting(&self.native, guid, BOOST_SETTING)?.unwrap_or(-1);
            }
        }
        let mode_text = if !input.power_managed {
            "Observation (AI off)"
        } else if status_guid.is_none() {
            "Observation (no Spanky plan)"
        } else if self.mode == RuntimeMode::Unknown {
            "Observation (EPP unverified)"
        } else {
            self.mode.name()
        };
        Ok(AdaptivePowerRuntimeStatus {
            updated_utc: DotNetDateTime::utc_now(),
            mode: mode_text.to_owned(),
            load_percent: round_to(input.load, 1),
            blocker: self.last_blocker.clone(),
            temperature_c: input.telemetry.celsius,
            clock_mhz: input.telemetry.effective_clock_mhz,
            package_power_w: input.telemetry.package_power_w,
            real_idle: input.real_idle,
            game_active: process_sample.game_active,
            epp: current_epp,
            boost: current_boost,
            workload: input.workload.name().to_owned(),
            epp_evidence: self.epp_tuner.status_text(),
            top_cpu_process: process_sample.top_process.clone(),
            top_cpu_process_percent: round_to(process_sample.top_percent, 2),
            foreground_process: process_sample.foreground_process.clone(),
            one_drive_cpu_percent: process_sample.one_drive.cpu(),
            dropbox_cpu_percent: process_sample.dropbox.cpu(),
            one_drive_instance_count: process_sample.one_drive.instances,
            dropbox_instance_count: process_sample.dropbox.instances,
            search_indexer_cpu_percent: process_sample.search_indexer.cpu(),
            search_protocol_host_cpu_percent: process_sample.search_protocol_host.cpu(),
            search_filter_host_cpu_percent: process_sample.search_filter_host.cpu(),
            search_indexer_instance_count: process_sample.search_indexer.instances,
            search_protocol_host_instance_count: process_sample.search_protocol_host.instances,
            search_filter_host_instance_count: process_sample.search_filter_host.instances,
            foreground_process_id: process_sample.foreground_pid,
            one_drive_process_id: process_sample.one_drive.pid().unwrap_or(0),
            dropbox_process_id: process_sample.dropbox.pid().unwrap_or(0),
            search_indexer_process_id: process_sample.search_indexer.pid().unwrap_or(0),
            search_protocol_host_process_id: process_sample.search_protocol_host.pid().unwrap_or(0),
            search_filter_host_process_id: process_sample.search_filter_host.pid().unwrap_or(0),
            one_drive_working_set_mib: process_sample.one_drive_working_set_mib,
            dropbox_working_set_mib: process_sample.dropbox_working_set_mib,
            search_indexer_working_set_mib: process_sample.search_indexer_working_set_mib,
            search_protocol_host_working_set_mib: process_sample
                .search_protocol_host_working_set_mib,
            search_filter_host_working_set_mib: process_sample.search_filter_host_working_set_mib,
            working_set_observed_utc: process_sample
                .working_set_observed_utc
                .unwrap_or(DotNetDateTime::MIN_VALUE),
            sampler_summary: self.sampler_summary.clone(),
            process_cpu_observed_utc: self.last_process_sample_utc,
            foreground_window_handle: self.last_sampled_foreground.window,
            verified_power_setting_transitions_this_session: self.verified_transitions,
            deferred_ordinary_transition_evaluations_this_session: self
                .power_state
                .deferred_transitions,
            epp_trial_opportunity_status: self.epp_tuner.opportunity_status().to_owned(),
            q_bittorrent_cpu_percent: process_sample.q_bittorrent.cpu(),
            q_bittorrent_instance_count: process_sample.q_bittorrent.instances,
            q_bittorrent_process_id: process_sample.q_bittorrent.pid().unwrap_or(0),
            q_bittorrent_working_set_mib: process_sample.q_bittorrent_working_set_mib,
        })
    }

    pub(super) fn maybe_write_status(
        &mut self,
        status: &AdaptivePowerRuntimeStatus,
    ) -> io::Result<()> {
        let key = StatusCriticalKey::from_status(status);
        let now = DotNetDateTime::utc_now();
        let changed = self
            .last_critical_status_key
            .as_ref()
            .is_none_or(|previous| previous != &key);
        if !self.native.power_status_write_due(
            changed,
            self.last_status_write_utc.ticks(),
            now.ticks(),
        )? {
            return Ok(());
        }
        if !self.native.power_wall_clock_due(
            now.ticks(),
            self.last_status_failure_utc.ticks(),
            STATUS_RETRY_TICKS,
            false,
        )? {
            return Ok(());
        }
        let bytes = serde_json::to_vec(status)
            .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))?;
        if let Err(error) =
            atomic_file::write_bytes_atomic(&paths::adaptive_power_runtime_path(), &bytes)
        {
            self.last_status_failure_utc = now;
            if self.native.power_wall_clock_due(
                now.ticks(),
                self.last_status_error_log_utc.ticks(),
                STATUS_ERROR_LOG_TICKS,
                false,
            )? {
                self.last_status_error_log_utc = now;
                logging::error(
                    "power",
                    "Adaptive runtime status write failed",
                    Some(&error),
                );
            }
            return Ok(());
        }
        self.last_status_write_utc = now;
        self.last_status_failure_utc = DotNetDateTime::MIN_VALUE;
        self.last_critical_status_key = Some(key);
        Ok(())
    }
}

pub(super) fn round_to(value: f64, digits: i32) -> f64 {
    if !value.is_finite() {
        return value;
    }
    let factor = 10_f64.powi(digits);
    (value * factor).round_ties_even() / factor
}
