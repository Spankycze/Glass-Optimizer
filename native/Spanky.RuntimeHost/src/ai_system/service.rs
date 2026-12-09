use super::*;

impl AiSystemResourceManagerService {
    pub fn new(native: Arc<NativeCore>) -> Self {
        let (abi, abi_error) = match Abi::load(&native) {
            Ok(abi) => (Some(abi), None),
            Err(error) => (None, Some(error.to_string())),
        };
        let (items, journal_snapshot, journal_error) = match ai_system_types::load_items() {
            Ok(items) => match serde_json::to_vec(&items) {
                Ok(snapshot) => (items, Some(snapshot), None),
                Err(error) => (Vec::new(), None, Some(error.to_string())),
            },
            Err(error) => (Vec::new(), None, Some(error.to_string())),
        };
        let mut recovery_keys = HashSet::new();
        let mut recovery_required = false;
        for item in &items {
            if item.managed || item.sleeping || !item.pending_mutation.is_empty() {
                recovery_keys.insert(item_key(&item.kind, &item.id));
                recovery_required = true;
            }
            if !item.pending_mutation.is_empty() && !item.managed {
                recovery_required = true;
            }
        }
        let mut health = ai_system_types::load_health().unwrap_or_else(|_| AiSystemRuntimeHealth {
            last_error: "AI runtime health journal je nečitelný".to_string(),
            ..AiSystemRuntimeHealth::default()
        });
        if let Some(error) = &abi_error {
            health.last_error = error.clone();
        }
        if let Some(error) = &journal_error {
            health.last_error = error.clone();
        }
        let history = ai_system_types::load_action_history().unwrap_or_default();
        Self {
            native,
            abi,
            abi_error,
            items,
            history,
            health,
            journal_snapshot,
            journal_error,
            write_faulted: false,
            recovery_required,
            recovery_keys,
            lease: None,
            cursor: 0,
            focus: None,
            baselines: HashMap::new(),
            last_passive_observation: None,
            safe_window_gate: SafeWindowGate::default(),
            last_health_fingerprint: None,
            last_health_saved_at: None,
            last_health_saved_load: f64::NAN,
            dirty: false,
            shutdown: false,
        }
    }

    pub(super) fn item_index(&self, kind: &str, id: &str) -> Option<usize> {
        self.items.iter().position(|item| {
            item.kind.eq_ignore_ascii_case(kind) && item.id.eq_ignore_ascii_case(id)
        })
    }

    pub(super) fn save_health_if_due(&mut self, force: bool) -> io::Result<()> {
        let now = Instant::now();
        let fingerprint = AiSystemHealthFingerprint::from_health(&self.health);
        let unchanged = self
            .last_health_fingerprint
            .as_ref()
            .is_some_and(|previous| *previous == fingerprint);
        let load_within_deadband = self.last_health_saved_load.is_finite()
            && (self.health.last_load_percent - self.last_health_saved_load).abs()
                < HEALTH_LOAD_DEADBAND_PP;
        let heartbeat_pending = self
            .last_health_saved_at
            .is_some_and(|saved| now.saturating_duration_since(saved) < HEALTH_HEARTBEAT_INTERVAL);
        if !force && unchanged && load_within_deadband && heartbeat_pending {
            return Ok(());
        }
        ai_system_types::save_health(&self.health)?;
        self.last_health_fingerprint = Some(fingerprint);
        self.last_health_saved_at = Some(now);
        self.last_health_saved_load = self.health.last_load_percent;
        Ok(())
    }

    pub(super) fn ensure_item(&mut self, kind: &str, id: &str) -> usize {
        if let Some(index) = self.item_index(kind, id) {
            return index;
        }
        self.items.push(AiSystemRuntimeItemState {
            kind: kind.to_string(),
            id: id.to_string(),
            ..AiSystemRuntimeItemState::default()
        });
        self.items.len() - 1
    }

    pub(super) fn persist_items(&mut self) -> io::Result<()> {
        let path = ai_system_types::item_state_path();
        if let Some(expected) = &self.journal_snapshot {
            // Fast path: raw byte equality avoids parsing and re-serializing 150+ items
            // when no external writer touched the journal since our last compact write.
            let raw_matches = fs::read(&path).ok().is_some_and(|raw| raw == *expected);
            if !raw_matches {
                let disk = ai_system_types::load_items()?;
                let actual = serde_json::to_vec(&disk)
                    .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))?;
                if &actual != expected {
                    return Err(invalid(JOURNAL_CONFLICT_CHANGED));
                }
            }
        } else if path.exists() {
            return Err(invalid(JOURNAL_CONFLICT_CREATED));
        }
        let written = ai_system_types::save_items_compact(&self.items)?;
        self.journal_snapshot = Some(written);
        self.dirty = false;
        Ok(())
    }

    pub(super) fn reload_journal_from_disk(&mut self) -> io::Result<()> {
        let items = ai_system_types::load_items()?;
        let snapshot = serde_json::to_vec(&items)
            .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))?;
        let mut recovery_keys = HashSet::new();
        let mut recovery_required = false;
        for item in &items {
            if item.managed || item.sleeping || !item.pending_mutation.is_empty() {
                recovery_keys.insert(item_key(&item.kind, &item.id));
                recovery_required = true;
            }
            if !item.pending_mutation.is_empty() && !item.managed {
                recovery_required = true;
            }
        }
        self.items = items;
        self.journal_snapshot = Some(snapshot);
        self.journal_error = None;
        self.write_faulted = false;
        self.recovery_keys = recovery_keys;
        self.recovery_required = recovery_required;
        self.baselines.clear();
        self.focus = None;
        self.dirty = false;
        crate::logging::info(
            "ai-system",
            "AI ownership journal byl změněn jiným procesem; stav byl bezpečně znovu načten z disku",
        );
        Ok(())
    }

    pub(super) fn begin_mutation(
        &mut self,
        index: usize,
        intent: AiSystemRuntimeItemState,
        token: &CancellationToken,
    ) -> io::Result<()> {
        ensure_active(token)?;
        if self.write_faulted {
            return Err(invalid(
                "AI mutace jsou blokovány po selhání trvalého zápisu",
            ));
        }
        let prior = self.items[index].clone();
        let key = item_key(&intent.kind, &intent.id);
        self.items[index] = intent;
        if let Err(error) = self.persist_items() {
            self.items[index] = prior;
            if is_journal_conflict(&error) && !self.recovery_required {
                if self.reload_journal_from_disk().is_err() {
                    self.write_faulted = true;
                }
            } else {
                self.write_faulted = true;
            }
            return Err(error);
        }
        self.recovery_required = true;
        self.recovery_keys.insert(key);
        Ok(())
    }

    pub(super) fn commit_mutation(
        &mut self,
        index: usize,
        completed: AiSystemRuntimeItemState,
    ) -> io::Result<()> {
        let intent = self.items[index].clone();
        self.items[index] = completed;
        if let Err(error) = self.persist_items() {
            self.items[index] = intent;
            self.write_faulted = true;
            self.recovery_required = true;
            return Err(error);
        }
        self.recovery_keys
            .remove(&item_key(&self.items[index].kind, &self.items[index].id));
        self.recovery_required = !self.recovery_keys.is_empty()
            || self
                .items
                .iter()
                .any(|item| !item.pending_mutation.is_empty());
        Ok(())
    }

    pub(super) fn abort_mutation(
        &mut self,
        index: usize,
        prior: AiSystemRuntimeItemState,
    ) -> io::Result<()> {
        self.commit_mutation(index, prior)
    }

    pub(super) fn ensure_lease(&mut self) -> io::Result<()> {
        if self.lease.is_none() {
            self.lease = Some(ExperimentLease::try_acquire()?);
        }
        Ok(())
    }

    pub(super) fn release_lease_if_idle(&mut self) {
        let needed = self.recovery_required
            || self.recovery_keys.iter().any(|key| {
                self.items
                    .iter()
                    .any(|item| item_key(&item.kind, &item.id) == *key)
            })
            || self
                .items
                .iter()
                .any(|item| item.managed || item.sleeping || !item.pending_mutation.is_empty());
        if !needed {
            self.lease = None;
        }
    }

    pub(super) fn record_action(&mut self, kind: &str, id: &str, action: &str, reason: &str) {
        self.history.push(AiSystemActionHistoryEntry {
            timestamp_utc: DotNetDateTime::utc_now(),
            kind: kind.to_string(),
            id: id.to_string(),
            action: action.to_string(),
            reason: reason.to_string(),
        });
        if self.history.len() > MAX_ACTION_HISTORY {
            self.history
                .drain(0..self.history.len() - MAX_ACTION_HISTORY);
        }
        if let Err(error) = ai_system_types::save_action_history(&self.history) {
            self.health.last_error = error.to_string();
        }
        self.health.last_action = format!("{kind} {id}: {action}");
    }

    pub(super) fn update_health_counts(&mut self) {
        self.health.managed = self.items.iter().filter(|item| item.managed).count() as i32;
        self.health.sleeping = self.items.iter().filter(|item| item.sleeping).count() as i32;
        self.health.blocked = self
            .items
            .iter()
            .filter(|item| !item.blocked_reason.is_empty() && !is_passive_observation(item))
            .count() as i32;
        self.health.service_managed = self
            .items
            .iter()
            .filter(|item| item.managed && item.kind.eq_ignore_ascii_case("service"))
            .count() as i32;
        self.health.task_managed = self
            .items
            .iter()
            .filter(|item| item.managed && item.kind.eq_ignore_ascii_case("task"))
            .count() as i32;
        self.health.device_managed = self
            .items
            .iter()
            .filter(|item| item.managed && item.kind.eq_ignore_ascii_case("driver"))
            .count() as i32;
        self.health.active_verified_optimizations = self
            .items
            .iter()
            .filter(|item| item.managed && item.sleeping && item.performance_verified)
            .count() as i32;
        let now = DotNetDateTime::utc_now().ticks();
        self.health.recent_verified_wins = self
            .items
            .iter()
            .filter(|item| {
                item.last_benefit_verified_utc
                    .is_some_and(|at| now.saturating_sub(at.ticks()) <= 7 * 86_400 * 10_000_000)
            })
            .count() as i32;
    }

    pub(super) fn abi(&self) -> io::Result<Abi> {
        self.abi.ok_or_else(|| {
            io::Error::new(
                io::ErrorKind::Unsupported,
                self.abi_error
                    .clone()
                    .unwrap_or_else(|| "NativeCore AI System exporty nejsou dostupné".to_string()),
            )
        })
    }

    pub(super) fn read_service_registry(&self, name: &str) -> io::Result<ServiceRegistryRow> {
        let abi = self.abi()?;
        let packed = wide(name);
        let payload = read_utf8_snapshot(
            |buffer, capacity| unsafe {
                (abi.read_service_registry)(packed.as_ptr(), 0x1f, buffer, capacity)
            },
            64 * 1024,
        )?;
        parse_service_registry(name, &payload)
    }

    pub(super) fn query_service_config(&self, name: &str) -> io::Result<(u32, u32)> {
        let abi = self.abi()?;
        let packed = wide(name);
        let mut service_type = 0_u32;
        let mut start = 0_u32;
        let mut error = 0_i32;
        let ok = unsafe {
            (abi.query_service_config)(packed.as_ptr(), &mut service_type, &mut start, &mut error)
        };
        if ok == 0 || error != 0 {
            return Err(io::Error::other(format!(
                "NativeCore nemohl číst konfiguraci služby {name:?} (HRESULT {error})"
            )));
        }
        Ok((service_type, start))
    }

    pub(super) fn service_dependents(&self, name: &str) -> io::Result<Vec<u32>> {
        let abi = self.abi()?;
        let packed = wide(name);
        let payload = read_utf8_snapshot(
            |buffer, capacity| unsafe {
                (abi.service_dependents)(packed.as_ptr(), buffer, capacity)
            },
            4 * 1024 * 1024,
        )?;
        parse_service_dependents(&payload)
    }

    pub(super) fn task_runtime(&self, path: &str) -> io::Result<TaskObservation> {
        let abi = self.abi()?;
        let packed = wide(path);
        let mut row = TaskRuntimeRow::default();
        let status = unsafe {
            (abi.get_task_runtime)(
                packed.as_ptr(),
                packed.len() as i32,
                1,
                &mut row,
                std::mem::size_of::<TaskRuntimeRow>() as i32,
            )
        };
        if status != 0 || row.status != 0 {
            return Err(io::Error::other(format!(
                "Task Scheduler odmítl čtení {path:?} (status {status}, row {})",
                row.status
            )));
        }
        Ok(TaskObservation {
            enabled: row.flags & 1 != 0,
            running: row.flags & 2 != 0,
            next_run: ole_date_to_utc(row.next_date),
            last_run: ole_date_to_utc(row.last_date),
        })
    }

    pub(super) fn set_task_enabled(&self, path: &str, enabled: bool) -> io::Result<()> {
        let abi = self.abi()?;
        let packed = wide(path);
        let code = unsafe { (abi.set_task_enabled)(packed.as_ptr(), i32::from(enabled)) };
        if code != 0 {
            return Err(io::Error::other(format!(
                "Task Scheduler odmítl změnu Enabled={enabled} pro {path:?}: {code:#010x}"
            )));
        }
        Ok(())
    }

    pub(super) fn feedback(
        &self,
        baseline: f64,
        samples: i32,
        total: f64,
        minimum: Option<f64>,
        maximum: Option<f64>,
    ) -> io::Result<FeedbackEvaluation> {
        let abi = self.abi()?;
        let mut result = FeedbackNativeResult::default();
        let status = unsafe {
            (abi.feedback)(
                baseline,
                samples,
                total,
                u8::from(minimum.is_some()),
                minimum.unwrap_or(0.0),
                u8::from(maximum.is_some()),
                maximum.unwrap_or(0.0),
                &mut result,
            )
        };
        if status != 0 {
            return Ok(FeedbackEvaluation {
                verdict: FeedbackVerdict::Unavailable,
                improvement_percent: 0.0,
                improvement_absolute: 0.0,
            });
        }
        Ok(classify_feedback(result, false))
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "osm naměřených vstupů jedné A/B/reference evaluace; struktura by byla vrstva navíc"
    )]
    pub(super) fn feedback_aba(
        &self,
        baseline: f64,
        candidate: f64,
        samples: i32,
        total: f64,
        candidate_min: Option<f64>,
        candidate_max: Option<f64>,
        reference_min: Option<f64>,
        reference_max: Option<f64>,
    ) -> io::Result<FeedbackEvaluation> {
        let abi = self.abi()?;
        let mut result = FeedbackNativeResult::default();
        let status = unsafe {
            (abi.feedback_aba)(
                baseline,
                candidate,
                samples,
                total,
                u8::from(candidate_min.is_some()),
                candidate_min.unwrap_or(0.0),
                u8::from(candidate_max.is_some()),
                candidate_max.unwrap_or(0.0),
                u8::from(reference_min.is_some()),
                reference_min.unwrap_or(0.0),
                u8::from(reference_max.is_some()),
                reference_max.unwrap_or(0.0),
                &mut result,
            )
        };
        if status != 0 {
            return Ok(FeedbackEvaluation {
                verdict: FeedbackVerdict::Unavailable,
                improvement_percent: 0.0,
                improvement_absolute: 0.0,
            });
        }
        Ok(classify_feedback(result, true))
    }
}
