use std::fs::File;
use std::io::{self, Read};
use std::path::PathBuf;
use std::sync::Arc;

use crate::adaptive_power_types::SavedEppState;
use crate::atomic_file::write_text_atomic;
use crate::cancel::CancellationToken;
use crate::native::NativeCore;
use crate::paths;
use crate::time::{qpc_frequency, qpc_now, DotNetDateTime};

use super::*;

/// Reversible A/B/A EPP learning. Tento modul pouze vrací cíl EPP; skutečné
/// powercfg mutace provádí výhradně existující mutační cesta NativeCore.
pub(crate) struct AdaptivePowerEppTuner {
    pub(crate) _core: Arc<NativeCore>,
    pub(crate) functions: Option<Functions>,
    pub(crate) identity: Option<SystemIdentity>,
    pub(crate) probe: Option<Probe>,
    pub(crate) cpu_identity: String,
    pub(crate) loaded: bool,
    pub(crate) saved: SavedEppState,
    pub(crate) current_plan: String,
    pub(crate) phase: Option<Phase>,
    pub(crate) plan: String,
    pub(crate) trial_started: i64,
    pub(crate) last_sample: i64,
    pub(crate) invalid_samples: u8,
    pub(crate) phase_window_retries: u8,
    pub(crate) trial_window_retries: u8,
    pub(crate) baseline: Vec<Sample>,
    pub(crate) candidate: Vec<Sample>,
    pub(crate) reference: Vec<Sample>,
    pub(crate) preflight_first: Option<Sample>,
    pub(crate) preflight_first_stamp: i64,
    pub(crate) preflight_retry_at: i64,
    pub(crate) lease: Option<ExperimentLease>,
    pub(crate) opportunity: String,
}

mod report;
mod setup;
mod trial;

pub(crate) use report::*;
