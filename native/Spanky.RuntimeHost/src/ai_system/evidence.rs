use std::collections::HashSet;
use std::fs;
use std::io;
use std::time::Instant;

use crate::ai_system_policy::{
    is_journal_conflict, is_passive_observation, AiSystemHealthFingerprint,
    JOURNAL_CONFLICT_CHANGED, JOURNAL_CONFLICT_CREATED,
};
use crate::ai_system_types::{
    self, AiSystemActionHistoryEntry, AiSystemRuntimeItemState, MAX_ACTION_HISTORY,
};
use crate::cancel::CancellationToken;
use crate::time::DotNetDateTime;

use super::util::{ensure_active, invalid, item_key, ExperimentLease};
use super::{AiSystemResourceManagerService, HEALTH_HEARTBEAT_INTERVAL, HEALTH_LOAD_DEADBAND_PP};

impl AiSystemResourceManagerService {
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
}
