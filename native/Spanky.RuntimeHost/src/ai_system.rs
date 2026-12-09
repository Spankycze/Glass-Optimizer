use std::collections::{HashMap, HashSet};
use std::fs::{self, File, OpenOptions};
use std::io::{self, Write};
use std::os::windows::fs::OpenOptionsExt;
use std::sync::Arc;
use std::time::{Duration, Instant};

use crate::ai_system_catalog::{
    DRIVER_ALLOWLIST, OPTIONAL_FEATURES, SERVICE_ALLOWLIST, TASK_ALLOWLIST,
};
use crate::ai_system_policy::{
    is_journal_conflict, is_passive_observation, is_structural_block_reason, round_load_tenth,
    service_start_allows_restore, unsupported_config_error, AiSystemHealthFingerprint, Baseline,
    SafeWindowGate, SafeWindowVerdict, JOURNAL_CONFLICT_CHANGED, JOURNAL_CONFLICT_CREATED,
    MAX_SAMPLE_SILENCE_SECONDS,
};
#[cfg(test)]
use crate::ai_system_policy::{normalize_system_image_path, CLOUD_DISABLED, SEARCH_DISABLED};
use crate::ai_system_types::{
    self, AiSystemActionHistoryEntry, AiSystemRuntimeHealth, AiSystemRuntimeItemState,
    MAX_ACTION_HISTORY,
};
#[cfg(test)]
use crate::ai_system_win32::split_executable;
use crate::ai_system_win32::{
    read_service_start, validate_driver_provenance, validate_service_provenance, wide,
    write_service_start, ServiceRegistryRow,
};
use crate::cancel::{CancellationToken, WaitOutcome};
use crate::native::{NativeCore, MIN_ABI};
use crate::paths;
use crate::time::DotNetDateTime;

pub use crate::ai_system_types::AiSystemRuntimeConfig;

use abi::*;
use feedback::*;
use registry::*;
use task_xml::*;
use time::*;
use types::*;
use util::*;
use win32::*;

const HEALTH_HEARTBEAT_INTERVAL: Duration = Duration::from_secs(60);
const HEALTH_LOAD_DEADBAND_PP: f64 = 1.5;
const MIN_TRIAL_SAMPLE_GAP_SECONDS: i64 = 15;
const TRANSIENT_BLOCK_COOLDOWN_SECONDS: i64 = 20 * 60;
const REPEATED_TRANSIENT_BLOCK_COOLDOWN_SECONDS: i64 = 45 * 60;
const STRUCTURAL_BLOCK_COOLDOWN_SECONDS: i64 = 120 * 60;
const MIN_RAM_BENEFIT_MIB: f64 = 16.0;
const MAX_DISCOVERY_PROBES_PER_TICK: usize = 8;
const REQUIRED_SAMPLES: i32 = 3;
const MAX_PHASE_SECONDS: i64 = 30 * 60;
const PASSIVE_OBSERVATION_INTERVAL: Duration = Duration::from_secs(10 * 60);
const SERVICE_STOP_TIMEOUT: Duration = Duration::from_secs(5);
const DRIVER_MAX_HOLD_SECONDS: i64 = 24 * 60 * 60;
const KIND_UTC: u8 = 1;
const TASK_MIN_NEXT_RUN_SECONDS: i64 = 30 * 60;
const TASK_MIN_LAST_RUN_AGE_SECONDS: i64 = 2 * 60 * 60;

#[derive(Clone, Debug)]
pub struct AiSystemTickInput {
    pub config: Option<AiSystemRuntimeConfig>,
    pub cpu_load_percent: f64,
    pub game_active: bool,
    pub real_idle: bool,
    pub smoothness_allows_experiment: bool,
    pub scheduler_allows_priority_trial: bool,
    pub available_ram_mib: Option<f64>,
}

const _: () = assert!(std::mem::size_of::<TaskRuntimeRow>() == 24);

const _: () = assert!(std::mem::size_of::<FeedbackNativeResult>() == 72);

pub struct AiSystemResourceManagerService {
    native: Arc<NativeCore>,
    abi: Option<Abi>,
    abi_error: Option<String>,
    items: Vec<AiSystemRuntimeItemState>,
    history: Vec<AiSystemActionHistoryEntry>,
    health: AiSystemRuntimeHealth,
    journal_snapshot: Option<Vec<u8>>,
    journal_error: Option<String>,
    write_faulted: bool,
    recovery_required: bool,
    recovery_keys: HashSet<String>,
    lease: Option<ExperimentLease>,
    cursor: usize,
    focus: Option<usize>,
    baselines: HashMap<String, Baseline>,
    last_passive_observation: Option<Instant>,
    safe_window_gate: SafeWindowGate,
    last_health_fingerprint: Option<AiSystemHealthFingerprint>,
    last_health_saved_at: Option<Instant>,
    last_health_saved_load: f64,
    dirty: bool,
    shutdown: bool,
}

const SC_MANAGER_CONNECT: u32 = 0x0001;
const SERVICE_QUERY_STATUS: u32 = 0x0004;
const SERVICE_START: u32 = 0x0010;
const SERVICE_STOP: u32 = 0x0020;
const SERVICE_ACCEPT_STOP: u32 = 0x0001;
const SERVICE_CONTROL_STOP: u32 = 0x0001;
const SERVICE_STOPPED: u32 = 1;
const SERVICE_RUNNING: u32 = 4;

mod abi;
mod discovery;
mod evidence;
mod feedback;
mod lifecycle;
mod managed;
mod observe;
mod registry;
mod service;
mod task_xml;
mod time;
mod trial_driver;
mod trial_service;
mod trial_task;
mod types;
mod util;
mod verification;
mod win32;

#[cfg(test)]
mod tests;
