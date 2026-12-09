use std::sync::Arc;

use crate::adaptive_power_types::SavedEppState;
use crate::native::NativeCore;

use super::functions::Functions;
use super::samples::{Probe, Sample};
use super::system::SystemIdentity;
use super::trial::{ExperimentLease, Phase};

pub(super) mod report;
pub(super) mod setup;
pub(super) mod trial;

/// Reversible A/B/A EPP learning. Tento modul pouze vrací cíl EPP; skutečné
/// powercfg mutace provádí výhradně existující mutační cesta NativeCore.
pub(crate) struct AdaptivePowerEppTuner {
    _core: Arc<NativeCore>,
    functions: Option<Functions>,
    identity: Option<SystemIdentity>,
    probe: Option<Probe>,
    cpu_identity: String,
    loaded: bool,
    saved: SavedEppState,
    current_plan: String,
    phase: Option<Phase>,
    plan: String,
    trial_started: i64,
    last_sample: i64,
    invalid_samples: u8,
    phase_window_retries: u8,
    trial_window_retries: u8,
    baseline: Vec<Sample>,
    candidate: Vec<Sample>,
    reference: Vec<Sample>,
    preflight_first: Option<Sample>,
    preflight_first_stamp: i64,
    preflight_retry_at: i64,
    lease: Option<ExperimentLease>,
    opportunity: String,
}
