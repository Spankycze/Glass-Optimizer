use std::io;

use crate::ai_system_policy::MAX_SAMPLE_SILENCE_SECONDS;
use crate::ai_system_types::AiSystemRuntimeItemState;
use crate::cancel::CancellationToken;
use crate::time::DotNetDateTime;

use super::feedback::FeedbackEvaluation;
use super::util::invalid;
use super::{
    AiSystemResourceManagerService, DRIVER_MAX_HOLD_SECONDS, MAX_PHASE_SECONDS,
    MIN_RAM_BENEFIT_MIB, REQUIRED_SAMPLES,
};

impl AiSystemResourceManagerService {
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

    pub(super) fn collect_trial_sample(&mut self, index: usize, load: f64, ram: Option<f64>) {
        let state = &mut self.items[index];
        state.verification_samples = state.verification_samples.saturating_add(1);
        state.verification_load_total += load;
        state.verification_load_min = Some(
            state
                .verification_load_min
                .map_or(load, |minimum| minimum.min(load)),
        );
        state.verification_load_max = Some(
            state
                .verification_load_max
                .map_or(load, |maximum| maximum.max(load)),
        );
        state.verification_last_sample_utc = Some(DotNetDateTime::utc_now());
        if let Some(ram) = ram {
            state.verification_memory_samples = state.verification_memory_samples.saturating_add(1);
            state.verification_memory_total_mib += ram;
            state.verification_memory_min_mib = Some(
                state
                    .verification_memory_min_mib
                    .map_or(ram, |minimum| minimum.min(ram)),
            );
            state.verification_memory_max_mib = Some(
                state
                    .verification_memory_max_mib
                    .map_or(ram, |maximum| maximum.max(ram)),
            );
            state.verification_last_memory_snapshot_utc = Some(DotNetDateTime::utc_now());
        }
        self.dirty = true;
    }

    pub(super) fn transition_to_reference(
        &mut self,
        index: usize,
        token: &CancellationToken,
    ) -> io::Result<()> {
        let state = self.items[index].clone();
        let candidate_mean = state.verification_load_total / state.verification_samples as f64;
        let candidate_memory_mean = (state.verification_memory_samples > 0).then(|| {
            state.verification_memory_total_mib / state.verification_memory_samples as f64
        });
        self.restore_one(index, token, false)?;
        let Some(reference_index) = self.item_index(&state.kind, &state.id) else {
            return Err(invalid("ownership zmizela při přechodu do Reference A"));
        };
        let now = DotNetDateTime::utc_now();
        let mut reference = self.items[reference_index].clone();
        reference.managed = true;
        reference.sleeping = false;
        reference.original_service_start = state.original_service_start;
        reference.original_task_enabled = state.original_task_enabled;
        reference.was_running_before = state.was_running_before;
        reference.baseline_load_percent = state.baseline_load_percent;
        reference.baseline_available_ram_mib = state.baseline_available_ram_mib;
        reference.candidate_load_percent = Some(candidate_mean);
        reference.candidate_load_min = state.verification_load_min;
        reference.candidate_load_max = state.verification_load_max;
        reference.candidate_memory_samples = state.verification_memory_samples;
        reference.candidate_available_ram_mib = candidate_memory_mean;
        reference.candidate_memory_min_mib = state.verification_memory_min_mib;
        reference.candidate_memory_max_mib = state.verification_memory_max_mib;
        reference.verification_started_utc = Some(now);
        reference.verification_last_sample_utc = None;
        reference.verification_samples = 0;
        reference.verification_load_total = 0.0;
        reference.verification_load_min = None;
        reference.verification_load_max = None;
        reference.verification_memory_samples = 0;
        reference.verification_memory_total_mib = 0.0;
        reference.verification_memory_min_mib = None;
        reference.verification_memory_max_mib = None;
        reference.verification_last_memory_snapshot_utc = None;
        reference.verification_phase = "ReferenceA".to_string();
        reference.pending_mutation.clear();
        reference.rollbacks = state.rollbacks;
        reference.cooldown_until_utc = None;
        reference.last_action = "Reference A".to_string();
        reference.last_changed_utc = Some(now);
        self.items[reference_index] = reference;
        self.dirty = true;
        self.record_action(
            &state.kind,
            &state.id,
            "Reference A",
            "Candidate B byla obnovena",
        );
        Ok(())
    }

    pub(super) fn ram_regression(state: &AiSystemRuntimeItemState) -> bool {
        if state.verification_memory_samples < REQUIRED_SAMPLES
            || state.candidate_memory_samples < REQUIRED_SAMPLES
        {
            return false;
        }
        let (Some(candidate_min), Some(candidate_max)) = (
            state.candidate_memory_min_mib,
            state.candidate_memory_max_mib,
        ) else {
            return false;
        };
        let (Some(reference_min), Some(reference_max)) = (
            state.verification_memory_min_mib,
            state.verification_memory_max_mib,
        ) else {
            return false;
        };
        let Some(baseline) = state.baseline_available_ram_mib else {
            return false;
        };
        let candidate = state.candidate_available_ram_mib.unwrap_or(f64::NAN);
        let reference =
            state.verification_memory_total_mib / state.verification_memory_samples as f64;
        candidate.is_finite()
            && reference.is_finite()
            && candidate_max - candidate_min <= 64.0
            && reference_max - reference_min <= 64.0
            && (candidate - baseline).abs() <= 128.0
            && (reference - baseline).abs() <= 128.0
            && candidate - reference >= 256.0
    }

    pub(super) fn ram_benefit(state: &AiSystemRuntimeItemState) -> Option<f64> {
        if state.verification_memory_samples < REQUIRED_SAMPLES
            || state.candidate_memory_samples < REQUIRED_SAMPLES
        {
            return None;
        }
        let candidate_min = state.candidate_memory_min_mib?;
        let candidate_max = state.candidate_memory_max_mib?;
        let reference_min = state.verification_memory_min_mib?;
        let reference_max = state.verification_memory_max_mib?;
        let baseline = state.baseline_available_ram_mib?;
        let candidate = state.candidate_available_ram_mib?;
        let reference =
            state.verification_memory_total_mib / state.verification_memory_samples as f64;
        let benefit = candidate - reference;
        (candidate.is_finite()
            && reference.is_finite()
            && candidate_max - candidate_min <= 64.0
            && reference_max - reference_min <= 64.0
            && (candidate - baseline).abs() <= 256.0
            && (reference - baseline).abs() <= 256.0
            && benefit >= MIN_RAM_BENEFIT_MIB)
            .then_some(benefit)
    }

    pub(super) fn candidate_b_ram_benefit(state: &AiSystemRuntimeItemState) -> Option<f64> {
        if state.verification_memory_samples < REQUIRED_SAMPLES {
            return None;
        }
        let baseline = state.baseline_available_ram_mib?;
        let min = state.verification_memory_min_mib?;
        let max = state.verification_memory_max_mib?;
        let mean = state.verification_memory_total_mib / state.verification_memory_samples as f64;
        let benefit = mean - baseline;
        (mean.is_finite() && max - min <= 64.0 && benefit >= MIN_RAM_BENEFIT_MIB).then_some(benefit)
    }

    pub(super) fn finish_verified(
        &mut self,
        index: usize,
        evaluation: FeedbackEvaluation,
    ) -> io::Result<()> {
        let state = self.items[index].clone();
        let ram = Self::ram_benefit(&state);
        let now = DotNetDateTime::utc_now();
        let mut completed = state;
        completed.performance_verified = true;
        completed.failed_benefit_trials = 0;
        completed.last_verified_benefit_absolute = evaluation.improvement_absolute;
        completed.last_verified_benefit_percent = evaluation.improvement_percent;
        completed.last_verified_available_ram_benefit_mib = ram;
        completed.last_benefit_verified_utc = Some(now);
        completed.verification_started_utc = None;
        completed.verification_last_sample_utc = None;
        completed.verification_samples = 0;
        completed.verification_load_total = 0.0;
        completed.verification_load_min = None;
        completed.verification_load_max = None;
        completed.verification_phase.clear();
        completed.candidate_load_percent = None;
        completed.candidate_load_min = None;
        completed.candidate_load_max = None;
        completed.baseline_load_percent = None;
        completed.baseline_available_ram_mib = None;
        completed.verification_memory_samples = 0;
        completed.verification_memory_total_mib = 0.0;
        completed.verification_memory_min_mib = None;
        completed.verification_memory_max_mib = None;
        completed.verification_last_memory_snapshot_utc = None;
        completed.candidate_memory_samples = 0;
        completed.candidate_available_ram_mib = None;
        completed.candidate_memory_min_mib = None;
        completed.candidate_memory_max_mib = None;
        completed.pending_mutation.clear();
        completed.last_action = "A/B/A benefit potvrzen".to_string();
        completed.last_changed_utc = Some(now);
        self.health.latest_measured_cpu_benefit_pp = evaluation.improvement_absolute;
        self.health.latest_measured_benefit_percent = evaluation.improvement_percent;
        self.health.latest_verified_target = format!("{} {}", completed.kind, completed.id);
        self.health.latest_verified_at_utc = Some(now);
        self.health.latest_measured_available_ram_benefit_mib = ram;
        self.items[index] = completed;
        self.dirty = true;
        Ok(())
    }
}
