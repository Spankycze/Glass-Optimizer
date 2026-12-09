use std::io;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::Arc;
use std::time::{Duration, Instant};

use windows::Win32::System::SystemInformation::GetTickCount;

use super::epp::AdaptivePowerEppTuner;
use super::ownership::{
    active_spanky_scheme, apply_mode, ensure_base_settings, is_setting_suppressed, read_ac_setting,
    restore_all, BOOST_SETTING, EPP_SETTING,
};
use super::profile::AdaptivePowerProfile;
use super::sampler::AdaptiveProcessSampler;
use crate::adaptive_power_types::{
    AdaptivePowerRuntimeStatus, ForegroundIdentity, PowerModeInput, PowerModeState, ProcessSample,
    RuntimeMode, StatusCriticalKey,
};
use crate::ai_smart::AiSmartRuntimeDecision;
use crate::ai_system_types::{load_config, AiSystemRuntimeConfig};
use crate::atomic_file;
use crate::cancel::{CancellationToken, Cancelled};
use crate::lianli_hid;
use crate::logging;
use crate::native::power::WorkloadStabilizer;
use crate::native::{AiCpuLoadSource, AiWorkloadClass, NativeCore};
use crate::paths;
use crate::telemetry::CpuTelemetrySample;
use crate::time::{qpc_frequency, qpc_now, DotNetDateTime, TICKS_PER_SECOND};

const REFRESH_INTERVAL_TICKS: i64 = 30 * TICKS_PER_SECOND;
const STATUS_RETRY_TICKS: i64 = 30 * TICKS_PER_SECOND;
const STATUS_ERROR_LOG_TICKS: i64 = 5 * 60 * TICKS_PER_SECOND;
const SAMPLE_METRIC_INTERVAL_TICKS: i64 = 60 * TICKS_PER_SECOND;

/// Odmítnuté čtení přední oblasti se dosud chovalo jako „žádné aktivní okno".
/// Shoda pak vyšla neshodná, `tick` vrátil `Ok(())` ještě než napsal status, a
/// AI motor se celý vypnul bez jediné značky – zatímco „skutečně žádné okno"
/// je zdravý stav. Značka se tiskne jen na hraně přechodu, aby odpojená
/// relace nezaplavila kanál každý druhý tick.
static FOREGROUND_FAULT_REPORTED: AtomicBool = AtomicBool::new(false);

/// Produkční orchestrace adaptive power runtimeu. Čisté politiky a mutace
/// zůstávají v NativeCore; tento modul jen spojuje evidence, stav a read-back.
pub(crate) struct AdaptivePowerRuntimeService {
    native: Arc<NativeCore>,
    sampler: Option<AdaptiveProcessSampler>,
    profile: AdaptivePowerProfile,
    epp_tuner: AdaptivePowerEppTuner,
    stabilizer: Option<WorkloadStabilizer>,
    frequency: i64,
    mode: RuntimeMode,
    power_state: PowerModeState,
    load_initialized: bool,
    last_cpu_load_source: AiCpuLoadSource,
    smoothed_load: f64,
    last_apply_stamp: i64,
    last_mode_transition_utc: DotNetDateTime,
    last_mode_transition_stamp: i64,
    last_idle_exit_utc: DotNetDateTime,
    verified_transitions: i32,
    last_log_utc: DotNetDateTime,
    last_cooling_limit_log_utc: DotNetDateTime,
    last_base_heal_stamp: i64,
    last_disabled_restore_utc: DotNetDateTime,
    was_power_managed: bool,
    last_status_write_utc: DotNetDateTime,
    last_status_failure_utc: DotNetDateTime,
    last_status_error_log_utc: DotNetDateTime,
    last_critical_status_key: Option<StatusCriticalKey>,
    cached_process_sample: ProcessSample,
    last_process_sample_utc: DotNetDateTime,
    last_sampled_foreground: ForegroundIdentity,
    last_blocker: String,
    current_config: Option<AiSystemRuntimeConfig>,
    game_active: bool,
    real_idle: bool,
    load_percent: f64,
    cpu_load_known: bool,
    workload: AiWorkloadClass,
    last_sample_metric_utc: DotNetDateTime,
    sample_metrics: SampleMetrics,
    sampler_summary: String,
}

use metrics::SampleMetrics;

mod foreground;
mod metrics;
mod service;
mod tick;

#[cfg(test)]
mod tests;
