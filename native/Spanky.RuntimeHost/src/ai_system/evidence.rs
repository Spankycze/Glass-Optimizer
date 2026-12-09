use super::*;

impl AiSystemResourceManagerService {
    pub(super) fn evaluate_safe_window(
        &mut self,
        input: &AiSystemTickInput,
        config: &AiSystemRuntimeConfig,
    ) -> SafeWindowVerdict {
        self.safe_window_gate.evaluate_at(
            config.enabled,
            config.self_optimization_enabled,
            input.cpu_load_percent,
            input.game_active,
            input.smoothness_allows_experiment,
            Instant::now(),
        )
    }

    pub(super) fn category_enabled(config: &AiSystemRuntimeConfig, kind: &str) -> bool {
        match kind {
            "service" => config.services_enabled,
            "task" => config.scheduled_tasks_enabled,
            "driver" => config.optional_devices_enabled,
            _ => false,
        }
    }

    pub(super) fn restore_one(
        &mut self,
        index: usize,
        token: &CancellationToken,
        externally_needed: bool,
    ) -> io::Result<()> {
        match self.items[index].kind.to_ascii_lowercase().as_str() {
            "service" => self.restore_service(index, token, externally_needed),
            "task" => self.restore_task(index, token, externally_needed),
            "driver" => self.restore_driver(index, token, externally_needed),
            _ => Err(invalid("ownership journal má neznámý kind")),
        }
    }

    pub(super) fn restore_all_owned(&mut self, token: &CancellationToken) -> io::Result<()> {
        let keys: Vec<String> = self
            .items
            .iter()
            .filter(|item| item.managed || item.sleeping || !item.pending_mutation.is_empty())
            .map(|item| item_key(&item.kind, &item.id))
            .collect();
        let mut first_error = None;
        for key in keys {
            let Some(index) = self
                .items
                .iter()
                .position(|item| item_key(&item.kind, &item.id) == key)
            else {
                self.recovery_keys.remove(&key);
                continue;
            };
            if let Err(error) = self.restore_one(index, token, true) {
                if first_error.is_none() {
                    first_error = Some(error);
                }
            }
        }
        match first_error {
            Some(error) => Err(error),
            None => Ok(()),
        }
    }

    pub(super) fn recover_interrupted(&mut self, token: &CancellationToken) {
        let keys: Vec<String> = self.recovery_keys.iter().cloned().collect();
        for key in keys {
            let Some(index) = self
                .items
                .iter()
                .position(|item| item_key(&item.kind, &item.id) == key)
            else {
                self.recovery_keys.remove(&key);
                continue;
            };
            if !self.items[index].managed && !self.items[index].pending_mutation.is_empty() {
                self.health.last_error =
                    "ownership journal obsahuje pending mutaci bez vlastníka; recovery je blokován"
                        .to_string();
                continue;
            }
            let result = if !self.items[index].pending_mutation.is_empty() {
                match self.items[index].kind.to_ascii_lowercase().as_str() {
                    "service" => self.perform_service_restore(index, token, true),
                    "task" => self.perform_task_restore(index, token, true),
                    "driver" => self.perform_driver_restore(index, token, true),
                    _ => Err(invalid("ownership journal má neznámý kind")),
                }
            } else if self.items[index].sleeping {
                self.restore_one(index, token, true)
            } else {
                self.release_external(index, "po restartu nebyl důvěryhodný A/B/A baseline")
            };
            if let Err(error) = result {
                self.health.last_error = error.to_string();
            }
        }
        self.recovery_required = !self.recovery_keys.is_empty()
            || self
                .items
                .iter()
                .any(|item| !item.pending_mutation.is_empty());
    }

    pub(super) fn managed_state_matches(
        &self,
        state: &AiSystemRuntimeItemState,
    ) -> io::Result<bool> {
        match state.kind.to_ascii_lowercase().as_str() {
            "service" => {
                let original = state
                    .original_service_start
                    .ok_or_else(|| invalid("service ownership nemá original Start"))?;
                let observed = self.observe_service(&state.id)?;
                let expected_start = if state.sleeping && original == 2 {
                    3
                } else {
                    original
                };
                let expected_running = !state.sleeping && state.was_running_before;
                Ok(observed.start == expected_start
                    && (observed.status == SERVICE_RUNNING) == expected_running)
            }
            "task" => {
                let observed = self.task_runtime(&state.id)?;
                Ok(observed.enabled == !state.sleeping && !observed.running)
            }
            "driver" => {
                let original = state
                    .original_service_start
                    .ok_or_else(|| invalid("driver ownership nemá original Start"))?;
                let observed = self.observe_driver(&state.id)?;
                Ok(observed.start == if state.sleeping { 4 } else { original }
                    && observed.status == SERVICE_STOPPED)
            }
            _ => Err(invalid("ownership journal má neznámý kind")),
        }
    }

    pub(super) fn hold_expired(state: &AiSystemRuntimeItemState) -> bool {
        let hold_seconds = match state.kind.to_ascii_lowercase().as_str() {
            "service" => 6 * 60 * 60,
            "driver" | "task" => DRIVER_MAX_HOLD_SECONDS,
            _ => 0,
        };
        let changed = state
            .last_changed_utc
            .or(state.verification_started_utc)
            .unwrap_or(DotNetDateTime::MIN_VALUE);
        DotNetDateTime::utc_now()
            .ticks()
            .saturating_sub(changed.ticks())
            > hold_seconds * 10_000_000
    }

    pub(super) fn trial_time_valid(state: &AiSystemRuntimeItemState) -> bool {
        let now = DotNetDateTime::utc_now();
        let Some(started) = state.verification_started_utc else {
            return false;
        };
        let elapsed = now.ticks().saturating_sub(started.ticks());
        if started.ticks() > now.ticks() || elapsed > MAX_PHASE_SECONDS * 10_000_000 {
            return false;
        }
        if state.verification_samples == 0 {
            return state.verification_last_sample_utc.is_none()
                && elapsed <= MAX_SAMPLE_SILENCE_SECONDS * 10_000_000;
        }
        if !(1..=REQUIRED_SAMPLES).contains(&state.verification_samples) {
            return false;
        }
        let Some(last) = state.verification_last_sample_utc else {
            return false;
        };
        last.ticks() >= started.ticks()
            && last.ticks() <= now.ticks()
            && now.ticks().saturating_sub(last.ticks()) <= MAX_SAMPLE_SILENCE_SECONDS * 10_000_000
    }
}
