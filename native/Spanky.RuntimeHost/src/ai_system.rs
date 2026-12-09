use std::collections::{HashMap, HashSet};
use std::sync::Arc;
use std::time::{Duration, Instant};

use crate::ai_system_policy::{AiSystemHealthFingerprint, Baseline, SafeWindowGate};
use crate::ai_system_types::{
    AiSystemActionHistoryEntry, AiSystemRuntimeHealth, AiSystemRuntimeItemState,
};
use crate::native::NativeCore;

pub use crate::ai_system_types::AiSystemRuntimeConfig;

use abi::Abi;
use util::ExperimentLease;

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

pub use types::AiSystemTickInput;
