use std::io;
use std::time::Instant;

use crate::ai_system_policy::{is_structural_block_reason, SafeWindowVerdict};
use crate::ai_system_types::{AiSystemRuntimeConfig, AiSystemRuntimeItemState};
use crate::cancel::CancellationToken;
use crate::time::DotNetDateTime;

use super::feedback::FeedbackVerdict;
use super::types::AiSystemTickInput;
use super::util::{invalid, item_key};
use super::win32::{SERVICE_RUNNING, SERVICE_STOPPED};
use super::{
    AiSystemResourceManagerService, MIN_TRIAL_SAMPLE_GAP_SECONDS,
    REPEATED_TRANSIENT_BLOCK_COOLDOWN_SECONDS, REQUIRED_SAMPLES, STRUCTURAL_BLOCK_COOLDOWN_SECONDS,
    TRANSIENT_BLOCK_COOLDOWN_SECONDS,
};

pub(super) fn release_item_state(
    mut state: AiSystemRuntimeItemState,
    externally_needed: bool,
) -> AiSystemRuntimeItemState {
    state.managed = false;
    state.sleeping = false;
    state.pending_mutation.clear();
    state.original_service_start = None;
    state.original_task_enabled = None;
    state.was_running_before = false;
    state.observation_since_utc = None;
    state.baseline_load_percent = None;
    state.baseline_available_ram_mib = None;
    state.verification_started_utc = None;
    state.verification_last_sample_utc = None;
    state.verification_samples = 0;
    state.verification_load_total = 0.0;
    state.performance_verified = false;
    state.verification_phase.clear();
    state.candidate_load_percent = None;
    state.verification_load_min = None;
    state.verification_load_max = None;
    state.candidate_load_min = None;
    state.candidate_load_max = None;
    state.verification_memory_samples = 0;
    state.verification_memory_total_mib = 0.0;
    state.verification_memory_min_mib = None;
    state.verification_memory_max_mib = None;
    state.verification_last_memory_snapshot_utc = None;
    state.candidate_memory_samples = 0;
    state.candidate_available_ram_mib = None;
    state.candidate_memory_min_mib = None;
    state.candidate_memory_max_mib = None;
    state.rollbacks = state.rollbacks.saturating_add(1);
    let cooldown_minutes = if externally_needed {
        360
    } else {
        10_i64.saturating_mul(state.rollbacks as i64)
    };
    state.cooldown_until_utc =
        Some(DotNetDateTime::utc_now().saturating_add_seconds(cooldown_minutes * 60));
    state
}

impl AiSystemResourceManagerService {
    pub(super) fn release_external(&mut self, index: usize, reason: &str) -> io::Result<()> {
        if !self.items[index].pending_mutation.is_empty() {
            return Err(invalid(
                "externí změna během pending mutace vyžaduje recovery, ne tiše uvolnění",
            ));
        }
        let mut completed = release_item_state(self.items[index].clone(), true);
        completed.last_action = format!("externí změna: {reason}");
        completed.last_changed_utc = Some(DotNetDateTime::utc_now());
        let kind = completed.kind.clone();
        let id = completed.id.clone();
        self.commit_mutation(index, completed)?;
        self.record_action(&kind, &id, "external override", reason);
        Ok(())
    }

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
