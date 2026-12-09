use super::*;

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

    pub(crate) fn load_once(&mut self) {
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

    pub(crate) fn store(&self, state: &SavedEppState) -> bool {
        let Ok(json) = serde_json::to_vec(state) else {
            return false;
        };
        let Ok(json) = String::from_utf8(json) else {
            return false;
        };
        write_text_atomic(&store_path(), &json).is_ok()
    }

    pub(crate) fn take_sample(&mut self, cancellation: &CancellationToken) -> SampleOutcome {
        let Some(probe) = self.probe.as_mut() else {
            return SampleOutcome::Failed;
        };
        probe.sample(cancellation)
    }

    pub(crate) fn sample_blocker(&self, functions: Functions, sample: &Sample) -> io::Result<i32> {
        let sample = FfiSample::new(sample);
        functions.sample_blocker(&sample.value)
    }

    pub(crate) fn window(&self, phase: Phase) -> &[Sample] {
        match phase {
            Phase::A1 => &self.baseline,
            Phase::B => &self.candidate,
            Phase::A2 => &self.reference,
        }
    }

    pub(crate) fn window_mut(&mut self, phase: Phase) -> &mut Vec<Sample> {
        match phase {
            Phase::A1 => &mut self.baseline,
            Phase::B => &mut self.candidate,
            Phase::A2 => &mut self.reference,
        }
    }

    pub(crate) fn cooldown_active(&self, functions: Functions, now: i64) -> bool {
        functions
            .cooldown_active(self.saved.checked_utc.ticks(), now, &self.saved.evidence)
            .unwrap_or(true)
    }

    pub(crate) fn is_approved(&self, functions: Functions, plan: &str, now: i64) -> bool {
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

