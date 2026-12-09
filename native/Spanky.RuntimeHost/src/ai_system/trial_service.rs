use super::*;

impl AiSystemResourceManagerService {
    pub(super) fn start_service_trial(
        &mut self,
        index: usize,
        name: &str,
        baseline: f64,
        baseline_ram: Option<f64>,
        token: &CancellationToken,
    ) -> io::Result<()> {
        let observed = self.observe_service(name)?;
        self.service_candidate_reason(name, &observed)?;
        let prior = self.items[index].clone();
        let now = DotNetDateTime::utc_now();
        let mut intent = prior.clone();
        intent.managed = true;
        intent.sleeping = true;
        intent.blocked_reason.clear();
        intent.original_service_start = Some(observed.start);
        intent.was_running_before = observed.status == SERVICE_RUNNING;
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
        intent.pending_mutation = "ServiceStop".to_string();
        intent.last_action = "Candidate B WAL".to_string();
        intent.last_changed_utc = Some(now);
        self.begin_mutation(index, intent, token)?;

        let fresh = match self.observe_service(name).and_then(|observed| {
            self.service_candidate_reason(name, &observed)?;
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
        if fresh.start != observed.start || fresh.status != observed.status {
            self.abort_mutation(index, prior)?;
            return Err(invalid("služba se změnila mezi WAL a mutací"));
        }
        if let Err(error) = stop_service(name, token) {
            let cleanup = CancellationToken::new();
            let rollback = self.perform_service_restore(index, &cleanup, false);
            return Err(match rollback {
                Ok(()) => error,
                Err(rollback) => io::Error::new(
                    error.kind(),
                    format!("{error}; rollback selhal: {rollback}"),
                ),
            });
        }
        let expected_start = if observed.start == 2 {
            3
        } else {
            observed.start
        };
        if observed.start == 2 {
            if let Err(error) = write_service_start(name, 3) {
                let cleanup = CancellationToken::new();
                let rollback = self.perform_service_restore(index, &cleanup, false);
                return Err(match rollback {
                    Ok(()) => error,
                    Err(rollback) => io::Error::new(
                        error.kind(),
                        format!("{error}; rollback selhal: {rollback}"),
                    ),
                });
            }
        }
        let readback = match self.observe_service(name) {
            Ok(readback) => readback,
            Err(error) => {
                let cleanup = CancellationToken::new();
                let rollback = self.perform_service_restore(index, &cleanup, false);
                return Err(match rollback {
                    Ok(()) => error,
                    Err(rollback) => io::Error::new(
                        error.kind(),
                        format!("{error}; rollback selhal: {rollback}"),
                    ),
                });
            }
        };
        if readback.status != SERVICE_STOPPED || readback.start != expected_start {
            let cleanup = CancellationToken::new();
            let rollback = self.perform_service_restore(index, &cleanup, false);
            let error = invalid("Candidate B nebyla potvrzena read-backem");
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
            "service",
            name,
            "Candidate B",
            "stop a Start read-back potvrzeny",
        );
        Ok(())
    }

    pub(super) fn reapply_service(
        &mut self,
        index: usize,
        name: &str,
        token: &CancellationToken,
    ) -> io::Result<()> {
        let observed = self.observe_service(name)?;
        self.service_candidate_reason(name, &observed)?;
        let original = self.items[index]
            .original_service_start
            .ok_or_else(|| invalid("service ownership nemá original Start"))?;
        if observed.start != original {
            return Err(invalid("reference A nemá original Start"));
        }
        let prior = self.items[index].clone();
        let mut intent = prior.clone();
        intent.pending_mutation = "ServiceReapply".to_string();
        intent.sleeping = true;
        self.begin_mutation(index, intent, token)?;
        let _fresh = match self.observe_service(name).and_then(|observed| {
            self.service_candidate_reason(name, &observed)?;
            if observed.start != original {
                return Err(invalid("reference A se změnila před reapply"));
            }
            Ok(observed)
        }) {
            Ok(observed) => observed,
            Err(error) => {
                self.abort_mutation(index, prior)?;
                return Err(error);
            }
        };
        if let Err(error) = stop_service(name, token) {
            let cleanup = CancellationToken::new();
            let rollback = self.perform_service_restore(index, &cleanup, false);
            return Err(match rollback {
                Ok(()) => error,
                Err(rollback) => io::Error::new(
                    error.kind(),
                    format!("{error}; rollback selhal: {rollback}"),
                ),
            });
        }
        let expected_start = if original == 2 { 3 } else { original };
        if original == 2 {
            if let Err(error) = write_service_start(name, 3) {
                let cleanup = CancellationToken::new();
                let rollback = self.perform_service_restore(index, &cleanup, false);
                return Err(match rollback {
                    Ok(()) => error,
                    Err(rollback) => io::Error::new(
                        error.kind(),
                        format!("{error}; rollback selhal: {rollback}"),
                    ),
                });
            }
        }
        let readback = self.observe_service(name)?;
        if readback.status != SERVICE_STOPPED || readback.start != expected_start {
            let cleanup = CancellationToken::new();
            self.perform_service_restore(index, &cleanup, false)?;
            return Err(invalid("Service reapply nebyl potvrzen read-backem"));
        }
        let mut completed = self.items[index].clone();
        completed.pending_mutation.clear();
        completed.performance_verified = true;
        completed.last_action = "A/B/A benefit potvrzen".to_string();
        completed.last_changed_utc = Some(DotNetDateTime::utc_now());
        self.commit_mutation(index, completed)?;
        self.record_action(
            "service",
            name,
            "verified A/B/A",
            "druhá Candidate B potvrzena",
        );
        Ok(())
    }

    pub(super) fn restore_service(
        &mut self,
        index: usize,
        token: &CancellationToken,
        externally_needed: bool,
    ) -> io::Result<()> {
        let mut intent = self.items[index].clone();
        intent.pending_mutation = "ServiceRestore".to_string();
        intent.sleeping = true;
        self.begin_mutation(index, intent, token)?;
        self.perform_service_restore(index, token, externally_needed)
    }

    pub(super) fn perform_service_restore(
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
            .ok_or_else(|| invalid("service ownership nemá original Start"))?;
        let observed = self.observe_service(&name)?;
        let expected_candidate = if original == 2 { 3 } else { original };
        let already_original = observed.start == original
            && (if state.was_running_before {
                observed.status == SERVICE_RUNNING
            } else {
                observed.status != SERVICE_RUNNING
            });
        if already_original {
            return self.finish_restore(index, externally_needed, "reference A již byla obnovena");
        }
        if !service_start_allows_restore(observed.start, original, expected_candidate) {
            return Err(invalid("služba byla změněna zvenčí; AI ji nepřepíše zpět"));
        }
        if !state.was_running_before && observed.status == SERVICE_RUNNING {
            return self.finish_restore(
                index,
                externally_needed,
                "externí běh služby byl zachován",
            );
        }
        if observed.start != original {
            ensure_active(token)?;
            write_service_start(&name, original)?;
        }
        if state.was_running_before && observed.status != SERVICE_RUNNING {
            start_service(&name, token)?;
        }
        let readback = self.observe_service(&name)?;
        if readback.start != original
            || (state.was_running_before && readback.status != SERVICE_RUNNING)
            || (!state.was_running_before && readback.status == SERVICE_RUNNING)
        {
            return Err(invalid("service rollback nebyl potvrzen read-backem"));
        }
        self.finish_restore(
            index,
            externally_needed,
            "original Start a runtime stav potvrzeny",
        )
    }

    pub(super) fn finish_restore(
        &mut self,
        index: usize,
        externally_needed: bool,
        reason: &str,
    ) -> io::Result<()> {
        let mut completed = release_item_state(self.items[index].clone(), externally_needed);
        completed.last_action = format!("obnoveno: {reason}");
        completed.last_changed_utc = Some(DotNetDateTime::utc_now());
        let kind = completed.kind.clone();
        let id = completed.id.clone();
        self.commit_mutation(index, completed)?;
        self.health.restored = self.health.restored.saturating_add(1);
        self.record_action(&kind, &id, "rollback", reason);
        Ok(())
    }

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
}
