use super::*;

impl AiSystemResourceManagerService {
    pub(super) fn process_managed(
        &mut self,
        input: &AiSystemTickInput,
        config: &AiSystemRuntimeConfig,
        safe: bool,
        token: &CancellationToken,
    ) -> bool {
        let keys: Vec<String> = self
            .items
            .iter()
            .filter(|item| item.managed && item.pending_mutation.is_empty())
            .map(|item| item_key(&item.kind, &item.id))
            .collect();
        let mut mutated = false;
        for key in keys {
            let Some(index) = self
                .items
                .iter()
                .position(|item| item_key(&item.kind, &item.id) == key)
            else {
                continue;
            };
            let state = self.items[index].clone();
            if !Self::category_enabled(config, &state.kind) || !safe {
                let externally_needed =
                    !Self::category_enabled(config, &state.kind) || input.game_active;
                if let Err(error) = self.restore_one(index, token, externally_needed) {
                    self.health.last_error = error.to_string();
                }
                mutated = true;
                continue;
            }
            match self.managed_state_matches(&state) {
                Err(error) => {
                    self.health.last_error = error.to_string();
                    continue;
                }
                Ok(false) => {
                    if let Err(error) =
                        self.release_external(index, "live state neodpovídá ownership")
                    {
                        self.health.last_error = error.to_string();
                    }
                    mutated = true;
                    continue;
                }
                Ok(true) => {}
            }
            if Self::hold_expired(&state) {
                if let Err(error) = self.restore_one(index, token, false) {
                    self.health.last_error = error.to_string();
                }
                mutated = true;
                continue;
            }
            if state.performance_verified && state.sleeping {
                continue;
            }
            if state.verification_phase.is_empty() || !Self::trial_time_valid(&state) {
                if let Err(error) = self.restore_one(index, token, false) {
                    self.health.last_error = error.to_string();
                }
                mutated = true;
                continue;
            }
            if (state.verification_phase.eq_ignore_ascii_case("CandidateB") && !state.sleeping)
                || (state.verification_phase.eq_ignore_ascii_case("ReferenceA") && state.sleeping)
            {
                if let Err(error) = self.restore_one(index, token, false) {
                    self.health.last_error = error.to_string();
                }
                mutated = true;
                continue;
            }
            if self.items[index]
                .verification_last_sample_utc
                .is_some_and(|last| {
                    DotNetDateTime::utc_now()
                        .ticks()
                        .saturating_sub(last.ticks())
                        < MIN_TRIAL_SAMPLE_GAP_SECONDS * 10_000_000
                })
            {
                continue;
            }
            self.collect_trial_sample(index, input.cpu_load_percent, input.available_ram_mib);
            if self.items[index].verification_samples < REQUIRED_SAMPLES {
                continue;
            }
            if self.items[index]
                .verification_phase
                .eq_ignore_ascii_case("CandidateB")
            {
                let evaluation = match self.feedback(
                    self.items[index].baseline_load_percent.unwrap_or(f64::NAN),
                    self.items[index].verification_samples,
                    self.items[index].verification_load_total,
                    self.items[index].verification_load_min,
                    self.items[index].verification_load_max,
                ) {
                    Ok(evaluation) => evaluation,
                    Err(error) => {
                        self.health.last_error = error.to_string();
                        if let Err(restore) = self.restore_one(index, token, false) {
                            self.health.last_error = restore.to_string();
                        }
                        mutated = true;
                        continue;
                    }
                };
                match evaluation.verdict {
                    FeedbackVerdict::Collecting => continue,
                    FeedbackVerdict::Accepted => {
                        if Self::ram_regression(&self.items[index]) {
                            self.items[index].failed_benefit_trials =
                                self.items[index].failed_benefit_trials.saturating_add(1);
                            if let Err(error) = self.restore_one(index, token, false) {
                                self.health.last_error = error.to_string();
                            }
                            mutated = true;
                            continue;
                        }
                        if let Err(error) = self.transition_to_reference(index, token) {
                            self.health.last_error = error.to_string();
                        }
                        mutated = true;
                    }
                    FeedbackVerdict::Rejected | FeedbackVerdict::Unavailable => {
                        let ram_gain = Self::candidate_b_ram_benefit(&self.items[index]);
                        let no_cpu_regression = evaluation.improvement_absolute.is_finite()
                            && evaluation.improvement_absolute >= -0.35;
                        if ram_gain.is_some()
                            && no_cpu_regression
                            && !Self::ram_regression(&self.items[index])
                        {
                            if let Err(error) = self.transition_to_reference(index, token) {
                                self.health.last_error = error.to_string();
                            }
                            mutated = true;
                            continue;
                        }
                        self.items[index].failed_benefit_trials =
                            self.items[index].failed_benefit_trials.saturating_add(1);
                        if let Err(error) = self.restore_one(index, token, false) {
                            self.health.last_error = error.to_string();
                        }
                        mutated = true;
                    }
                }
            } else {
                let candidate = self.items[index].candidate_load_percent.unwrap_or(f64::NAN);
                let evaluation = match self.feedback_aba(
                    self.items[index].baseline_load_percent.unwrap_or(f64::NAN),
                    candidate,
                    self.items[index].verification_samples,
                    self.items[index].verification_load_total,
                    self.items[index].candidate_load_min,
                    self.items[index].candidate_load_max,
                    self.items[index].verification_load_min,
                    self.items[index].verification_load_max,
                ) {
                    Ok(evaluation) => evaluation,
                    Err(error) => {
                        self.health.last_error = error.to_string();
                        if let Err(restore) = self.restore_one(index, token, false) {
                            self.health.last_error = restore.to_string();
                        }
                        mutated = true;
                        continue;
                    }
                };
                match evaluation.verdict {
                    FeedbackVerdict::Collecting => continue,
                    FeedbackVerdict::Accepted => {
                        if Self::ram_regression(&self.items[index]) {
                            if let Err(error) = self.restore_one(index, token, false) {
                                self.health.last_error = error.to_string();
                            }
                            mutated = true;
                            continue;
                        }
                        let kind = self.items[index].kind.clone();
                        let id = self.items[index].id.clone();
                        let reapply = match kind.to_ascii_lowercase().as_str() {
                            "service" => self.reapply_service(index, &id, token),
                            "task" => self.reapply_task(index, &id, token),
                            "driver" => self.reapply_driver(index, &id, token),
                            _ => Err(invalid("ownership journal má neznámý kind")),
                        };
                        match reapply {
                            Ok(()) => {
                                if let Err(error) = self.finish_verified(index, evaluation) {
                                    self.health.last_error = error.to_string();
                                }
                            }
                            Err(error) => {
                                self.health.last_error = error.to_string();
                                if let Err(restore) = self.restore_one(index, token, false) {
                                    self.health.last_error = restore.to_string();
                                }
                            }
                        }
                        mutated = true;
                    }
                    FeedbackVerdict::Rejected | FeedbackVerdict::Unavailable => {
                        let ram_gain = Self::ram_benefit(&self.items[index]);
                        let no_cpu_regression = evaluation.improvement_absolute.is_finite()
                            && evaluation.improvement_absolute >= -0.35;
                        if ram_gain.is_some()
                            && no_cpu_regression
                            && !Self::ram_regression(&self.items[index])
                        {
                            let kind = self.items[index].kind.clone();
                            let id = self.items[index].id.clone();
                            let reapply = match kind.to_ascii_lowercase().as_str() {
                                "service" => self.reapply_service(index, &id, token),
                                "task" => self.reapply_task(index, &id, token),
                                "driver" => self.reapply_driver(index, &id, token),
                                _ => Err(invalid("ownership journal má neznámý kind")),
                            };
                            match reapply {
                                Ok(()) => {
                                    if let Err(error) = self.finish_verified(index, evaluation) {
                                        self.health.last_error = error.to_string();
                                    }
                                }
                                Err(error) => {
                                    self.health.last_error = error.to_string();
                                    if let Err(restore) = self.restore_one(index, token, false) {
                                        self.health.last_error = restore.to_string();
                                    }
                                }
                            }
                            mutated = true;
                            continue;
                        }
                        self.items[index].failed_benefit_trials =
                            self.items[index].failed_benefit_trials.saturating_add(1);
                        if let Err(error) = self.restore_one(index, token, false) {
                            self.health.last_error = error.to_string();
                        }
                        mutated = true;
                    }
                }
            }
        }
        mutated
    }

    pub(super) fn candidate_count(config: &AiSystemRuntimeConfig) -> usize {
        (if config.services_enabled {
            SERVICE_ALLOWLIST.len()
        } else {
            0
        }) + (if config.scheduled_tasks_enabled {
            TASK_ALLOWLIST.len()
        } else {
            0
        }) + (if config.optional_devices_enabled {
            DRIVER_ALLOWLIST.len()
        } else {
            0
        })
    }

    pub(super) fn candidate_at(
        config: &AiSystemRuntimeConfig,
        mut index: usize,
    ) -> Option<(&'static str, &'static str)> {
        if config.services_enabled {
            if index < SERVICE_ALLOWLIST.len() {
                return Some(("service", SERVICE_ALLOWLIST[index]));
            }
            index -= SERVICE_ALLOWLIST.len();
        }
        if config.scheduled_tasks_enabled {
            if index < TASK_ALLOWLIST.len() {
                return Some(("task", TASK_ALLOWLIST[index]));
            }
            index -= TASK_ALLOWLIST.len();
        }
        if config.optional_devices_enabled && index < DRIVER_ALLOWLIST.len() {
            Some(("driver", DRIVER_ALLOWLIST[index]))
        } else {
            None
        }
    }

    pub(super) fn advance_focus(&mut self, index: usize, count: usize) {
        self.cursor = if count == 0 { 0 } else { (index + 1) % count };
        self.focus = None;
    }

    pub(super) fn block_candidate(&mut self, index: usize, reason: &str) {
        let clipped: String = reason.chars().take(512).collect();
        let repeated_same = self.items[index].blocked_reason == clipped;
        let cooldown_seconds = if is_structural_block_reason(&clipped) {
            STRUCTURAL_BLOCK_COOLDOWN_SECONDS
        } else if repeated_same {
            REPEATED_TRANSIENT_BLOCK_COOLDOWN_SECONDS
        } else {
            TRANSIENT_BLOCK_COOLDOWN_SECONDS
        };
        self.items[index].blocked_reason = clipped;
        self.items[index].observation_since_utc = None;
        self.items[index].cooldown_until_utc =
            Some(DotNetDateTime::utc_now().saturating_add_seconds(cooldown_seconds));
        self.baselines
            .remove(&item_key(&self.items[index].kind, &self.items[index].id));
        self.dirty = true;
    }
}
