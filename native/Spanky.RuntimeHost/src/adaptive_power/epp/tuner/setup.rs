use std::fs::File;
use std::io::{self, Read};
use std::path::PathBuf;
use std::sync::Arc;

use crate::adaptive_power_types::SavedEppState;
use crate::atomic_file::write_text_atomic;
use crate::native::NativeCore;
use crate::paths;

use super::super::functions::Functions;
use super::super::samples::Probe;
use super::super::system::{logical_processor_count, SystemIdentity};
use super::super::MAX_STORE_BYTES;
use super::AdaptivePowerEppTuner;

impl AdaptivePowerEppTuner {
    pub(crate) fn new(core: Arc<NativeCore>) -> Self {
        let processors = logical_processor_count().unwrap_or(0);
        let initialized = (|| {
            let functions = Functions::load(&core)?;
            let identity = SystemIdentity::read(&functions)?;
            if processors <= 0 {
                return Err(io::Error::other("Chybí počet logických procesorů"));
            }
            let probe = Probe::new(functions, processors)?;
            Ok::<_, io::Error>((functions, identity, probe))
        })();
        let (functions, identity, probe) = match initialized {
            Ok(value) => (Some(value.0), Some(value.1), Some(value.2)),
            Err(_) => (None, None, None),
        };
        let cpu_identity = identity
            .as_ref()
            .map(|value| value.cpu_identity(processors))
            .unwrap_or_default();
        Self {
            _core: core,
            functions,
            identity,
            probe,
            cpu_identity,
            loaded: false,
            saved: SavedEppState::default(),
            current_plan: String::new(),
            phase: None,
            plan: String::new(),
            trial_started: 0,
            last_sample: 0,
            invalid_samples: 0,
            phase_window_retries: 0,
            trial_window_retries: 0,
            baseline: Vec::new(),
            candidate: Vec::new(),
            reference: Vec::new(),
            preflight_first: None,
            preflight_first_stamp: 0,
            preflight_retry_at: 0,
            lease: None,
            opportunity: "EPP učení: zatím nevyhodnoceno".to_owned(),
        }
    }

    pub(super) fn load_once(&mut self) {
        if self.loaded {
            return;
        }
        self.loaded = true;
        let Ok(file) = File::open(store_path()) else {
            return;
        };
        let mut bytes = Vec::new();
        if file
            .take(MAX_STORE_BYTES + 1)
            .read_to_end(&mut bytes)
            .is_err()
            || bytes.len() as u64 > MAX_STORE_BYTES
        {
            return;
        }
        if let Ok(saved) = serde_json::from_slice::<SavedEppState>(&bytes) {
            self.saved = saved;
        }
    }

    pub(super) fn store(&self, state: &SavedEppState) -> bool {
        let Ok(json) = serde_json::to_vec(state) else {
            return false;
        };
        let Ok(json) = String::from_utf8(json) else {
            return false;
        };
        write_text_atomic(&store_path(), &json).is_ok()
    }

    pub(super) fn cooldown_active(&self, functions: Functions, now: i64) -> bool {
        functions
            .cooldown_active(self.saved.checked_utc.ticks(), now, &self.saved.evidence)
            .unwrap_or(true)
    }

    pub(super) fn is_approved(&self, functions: Functions, plan: &str, now: i64) -> bool {
        self.identity.is_some()
            && functions
                .approval_prerequisites(
                    &self.saved,
                    plan,
                    self.identity
                        .as_ref()
                        .map_or(0, |value| value.windows_build),
                    now,
                )
                .unwrap_or(false)
            && functions
                .identity_verified(&self.saved, &self.cpu_identity)
                .unwrap_or(false)
    }
}

fn store_path() -> PathBuf {
    paths::program_data_root().join("ai-verified-epp.json")
}
