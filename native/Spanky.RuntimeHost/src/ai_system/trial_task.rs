use std::io;

use crate::cancel::CancellationToken;
use crate::time::DotNetDateTime;

use super::util::{ensure_active, invalid};
use super::AiSystemResourceManagerService;

pub(super) fn same_last_run(left: Option<DotNetDateTime>, right: Option<DotNetDateTime>) -> bool {
    match (left, right) {
        (Some(left), Some(right)) => left.ticks() == right.ticks(),
        (None, None) => true,
        _ => false,
    }
}

impl AiSystemResourceManagerService {
    pub(super) fn start_task_trial(
        &mut self,
        index: usize,
        path: &str,
        baseline: f64,
        baseline_ram: Option<f64>,
        token: &CancellationToken,
    ) -> io::Result<()> {
        let observed = self.task_runtime(path)?;
        self.task_candidate_reason(path, &observed)?;
        let prior = self.items[index].clone();
        let now = DotNetDateTime::utc_now();
        let mut intent = prior.clone();
        intent.managed = true;
        intent.sleeping = true;
        intent.blocked_reason.clear();
        intent.original_task_enabled = Some(true);
        intent.was_running_before = false;
        intent.original_task_next_run_utc = observed.next_run;
        intent.baseline_load_percent = Some(baseline);
        intent.baseline_available_ram_mib = baseline_ram;
        intent.verification_started_utc = Some(now);
        intent.verification_last_sample_utc = None;
        intent.verification_samples = 0;
        intent.verification_load_total = 0.0;
        intent.verification_load_min = None;
        intent.verification_load_max = None;
        intent.verification_memory_samples = 0;
        intent.verification_memory_total_mib = 0.0;
        intent.verification_memory_min_mib = None;
        intent.verification_memory_max_mib = None;
        intent.verification_phase = "CandidateB".to_string();
        intent.pending_mutation = "TaskDisable".to_string();
        intent.last_action = "Candidate B WAL".to_string();
        intent.last_changed_utc = Some(now);
        self.begin_mutation(index, intent, token)?;

        let fresh = match self.task_runtime(path).and_then(|observed| {
            self.task_candidate_reason(path, &observed)?;
            Ok(observed)
        }) {
            Ok(observed) => observed,
            Err(error) => {
                self.abort_mutation(index, prior)?;
                self.items[index].blocked_reason = error.to_string();
                self.dirty = true;
                return Err(error);
            }
        };
        if let Err(error) = self.set_task_enabled(path, false) {
            let cleanup = CancellationToken::new();
            let rollback = self.perform_task_restore(index, &cleanup, false);
            return Err(match rollback {
                Ok(()) => error,
                Err(rollback) => io::Error::new(
                    error.kind(),
                    format!("{error}; rollback selhal: {rollback}"),
                ),
            });
        }
        let after = match self.task_runtime(path) {
            Ok(after) => after,
            Err(error) => {
                let cleanup = CancellationToken::new();
                let rollback = self.perform_task_restore(index, &cleanup, false);
                return Err(match rollback {
                    Ok(()) => error,
                    Err(rollback) => io::Error::new(
                        error.kind(),
                        format!("{error}; rollback selhal: {rollback}"),
                    ),
                });
            }
        };
        if after.enabled || after.running || !same_last_run(fresh.last_run, after.last_run) {
            let cleanup = CancellationToken::new();
            let rollback = self.perform_task_restore(index, &cleanup, false);
            let error = invalid("Task Disable nebyl potvrzen čistým read-backem");
            return Err(match rollback {
                Ok(()) => error,
                Err(rollback) => io::Error::new(
                    error.kind(),
                    format!("{error}; rollback selhal: {rollback}"),
                ),
            });
        }
        let mut completed = self.items[index].clone();
        completed.pending_mutation.clear();
        completed.last_action = "Candidate B potvrzena".to_string();
        completed.last_changed_utc = Some(DotNetDateTime::utc_now());
        self.commit_mutation(index, completed)?;
        self.record_action(
            "task",
            path,
            "Candidate B",
            "Enabled=false a LastRunTime read-back potvrzeny",
        );
        Ok(())
    }

    pub(super) fn restore_task(
        &mut self,
        index: usize,
        token: &CancellationToken,
        externally_needed: bool,
    ) -> io::Result<()> {
        let mut intent = self.items[index].clone();
        intent.pending_mutation = "TaskRestore".to_string();
        intent.sleeping = true;
        self.begin_mutation(index, intent, token)?;
        self.perform_task_restore(index, token, externally_needed)
    }

    pub(super) fn perform_task_restore(
        &mut self,
        index: usize,
        token: &CancellationToken,
        externally_needed: bool,
    ) -> io::Result<()> {
        ensure_active(token)?;
        let state = self.items[index].clone();
        let path = state.id.clone();
        let observed = self.task_runtime(&path)?;
        if observed.enabled {
            return self.finish_restore(index, externally_needed, "Enabled=true již bylo obnoveno");
        }
        ensure_active(token)?;
        self.set_task_enabled(&path, true)?;
        let readback = self.task_runtime(&path)?;
        if !readback.enabled {
            return Err(invalid("Task rollback nebyl potvrzen read-backem"));
        }
        self.finish_restore(index, externally_needed, "Enabled=true potvrzeno")
    }

    pub(super) fn reapply_task(
        &mut self,
        index: usize,
        path: &str,
        token: &CancellationToken,
    ) -> io::Result<()> {
        let observed = self.task_runtime(path)?;
        self.task_candidate_reason(path, &observed)?;
        let prior = self.items[index].clone();
        let mut intent = prior.clone();
        intent.pending_mutation = "TaskReapply".to_string();
        intent.sleeping = true;
        self.begin_mutation(index, intent, token)?;
        let fresh = match self.task_runtime(path).and_then(|observed| {
            self.task_candidate_reason(path, &observed)?;
            Ok(observed)
        }) {
            Ok(observed) => observed,
            Err(error) => {
                self.abort_mutation(index, prior)?;
                return Err(error);
            }
        };
        self.set_task_enabled(path, false)?;
        let after = self.task_runtime(path)?;
        if after.enabled || after.running || !same_last_run(fresh.last_run, after.last_run) {
            let cleanup = CancellationToken::new();
            self.perform_task_restore(index, &cleanup, false)?;
            return Err(invalid("Task reapply nebyl potvrzen read-backem"));
        }
        let mut completed = self.items[index].clone();
        completed.pending_mutation.clear();
        completed.performance_verified = true;
        completed.last_action = "A/B/A benefit potvrzen".to_string();
        completed.last_changed_utc = Some(DotNetDateTime::utc_now());
        self.commit_mutation(index, completed)?;
        self.record_action(
            "task",
            path,
            "verified A/B/A",
            "druhá Candidate B potvrzena",
        );
        Ok(())
    }
}
