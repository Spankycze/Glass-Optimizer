use std::io;

use crate::ai_system_win32::write_service_start;
use crate::cancel::CancellationToken;
use crate::time::DotNetDateTime;

use super::util::{ensure_active, invalid};
use super::AiSystemResourceManagerService;

impl AiSystemResourceManagerService {
    pub(super) fn start_driver_trial(
        &mut self,
        index: usize,
        name: &str,
        baseline: f64,
        baseline_ram: Option<f64>,
        token: &CancellationToken,
    ) -> io::Result<()> {
        let observed = self.observe_driver(name)?;
        Self::driver_candidate_reason(&observed)?;
        let prior = self.items[index].clone();
        let now = DotNetDateTime::utc_now();
        let mut intent = prior.clone();
        intent.managed = true;
        intent.sleeping = true;
        intent.blocked_reason.clear();
        intent.original_service_start = Some(observed.start);
        intent.was_running_before = false;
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
        intent.pending_mutation = "DriverDisable".to_string();
        intent.last_action = "Candidate B WAL".to_string();
        intent.last_changed_utc = Some(now);
        self.begin_mutation(index, intent, token)?;
        let fresh = match self.observe_driver(name).and_then(|observed| {
            Self::driver_candidate_reason(&observed)?;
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
        if fresh.start != observed.start {
            self.abort_mutation(index, prior)?;
            return Err(invalid("driver se změnil mezi WAL a mutací"));
        }
        if let Err(error) = write_service_start(name, 4) {
            let cleanup = CancellationToken::new();
            let rollback = self.perform_driver_restore(index, &cleanup, false);
            return Err(match rollback {
                Ok(()) => error,
                Err(rollback) => io::Error::new(
                    error.kind(),
                    format!("{error}; rollback selhal: {rollback}"),
                ),
            });
        }
        let readback = match self.observe_driver(name) {
            Ok(readback) => readback,
            Err(error) => {
                let cleanup = CancellationToken::new();
                let rollback = self.perform_driver_restore(index, &cleanup, false);
                return Err(match rollback {
                    Ok(()) => error,
                    Err(rollback) => io::Error::new(
                        error.kind(),
                        format!("{error}; rollback selhal: {rollback}"),
                    ),
                });
            }
        };
        if readback.start != 4 {
            let cleanup = CancellationToken::new();
            self.perform_driver_restore(index, &cleanup, false)?;
            return Err(invalid("Driver Disable nebyl potvrzen read-backem"));
        }
        let mut completed = self.items[index].clone();
        completed.pending_mutation.clear();
        completed.last_action = "Candidate B potvrzena".to_string();
        completed.last_changed_utc = Some(DotNetDateTime::utc_now());
        self.commit_mutation(index, completed)?;
        self.record_action("driver", name, "Candidate B", "Start=4 potvrzeno");
        Ok(())
    }

    pub(super) fn restore_driver(
        &mut self,
        index: usize,
        token: &CancellationToken,
        externally_needed: bool,
    ) -> io::Result<()> {
        let mut intent = self.items[index].clone();
        intent.pending_mutation = "DriverRestore".to_string();
        intent.sleeping = true;
        self.begin_mutation(index, intent, token)?;
        self.perform_driver_restore(index, token, externally_needed)
    }

    pub(super) fn perform_driver_restore(
        &mut self,
        index: usize,
        token: &CancellationToken,
        externally_needed: bool,
    ) -> io::Result<()> {
        ensure_active(token)?;
        let state = self.items[index].clone();
        let name = state.id.clone();
        let original = state
            .original_service_start
            .ok_or_else(|| invalid("driver ownership nemá original Start"))?;
        let mut observed = self.observe_driver(&name)?;
        if observed.start == original {
            return self.finish_restore(index, externally_needed, "original Start již byl obnoven");
        }
        if observed.start != 4 {
            return Err(invalid("driver byl změněn zvenčí; AI ho nepřepíše zpět"));
        }
        ensure_active(token)?;
        write_service_start(&name, original)?;
        observed = self.observe_driver(&name)?;
        if observed.start != original {
            return Err(invalid("Driver rollback nebyl potvrzen read-backem"));
        }
        self.finish_restore(index, externally_needed, "original Start potvrzen")
    }

    pub(super) fn reapply_driver(
        &mut self,
        index: usize,
        name: &str,
        token: &CancellationToken,
    ) -> io::Result<()> {
        let observed = self.observe_driver(name)?;
        Self::driver_candidate_reason(&observed)?;
        let mut intent = self.items[index].clone();
        intent.pending_mutation = "DriverReapply".to_string();
        intent.sleeping = true;
        self.begin_mutation(index, intent, token)?;
        write_service_start(name, 4)?;
        let readback = self.observe_driver(name)?;
        if readback.start != 4 {
            let cleanup = CancellationToken::new();
            self.perform_driver_restore(index, &cleanup, false)?;
            return Err(invalid("Driver reapply nebyl potvrzen read-backem"));
        }
        let mut completed = self.items[index].clone();
        completed.pending_mutation.clear();
        completed.performance_verified = true;
        completed.last_action = "A/B/A benefit potvrzen".to_string();
        completed.last_changed_utc = Some(DotNetDateTime::utc_now());
        self.commit_mutation(index, completed)?;
        self.record_action(
            "driver",
            name,
            "verified A/B/A",
            "druhá Candidate B potvrzena",
        );
        Ok(())
    }
}
