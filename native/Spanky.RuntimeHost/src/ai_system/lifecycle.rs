use std::collections::{HashMap, HashSet};
use std::io;
use std::sync::Arc;
use std::time::Instant;

use crate::ai_system_policy::{
    is_journal_conflict, round_load_tenth, unsupported_config_error, SafeWindowGate,
};
use crate::ai_system_types::{self, AiSystemRuntimeHealth};
use crate::cancel::CancellationToken;
use crate::native::NativeCore;
use crate::time::DotNetDateTime;

use super::abi::Abi;
use super::types::AiSystemTickInput;
use super::util::{ensure_active, invalid, item_key};
use super::{AiSystemResourceManagerService, PASSIVE_OBSERVATION_INTERVAL};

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

    pub fn tick(
        &mut self,
        mut input: AiSystemTickInput,
        token: &CancellationToken,
    ) -> io::Result<()> {
        ensure_active(token)?;
        if self.shutdown {
            return Err(invalid("AI System Resource Manager je ukončený"));
        }
        let config = input
            .config
            .take()
            .unwrap_or_else(ai_system_types::load_config)
            .sanitize();
        self.health.updated_utc = DotNetDateTime::utc_now();
        self.health.enabled = config.enabled;
        self.health.services_enabled = config.services_enabled;
        self.health.scheduled_tasks_enabled = config.scheduled_tasks_enabled;
        self.health.optional_devices_enabled = config.optional_devices_enabled;
        self.health.last_load_percent = round_load_tenth(input.cpu_load_percent);
        self.health.last_game_active = input.game_active;
        self.health.last_real_idle = input.real_idle;
        let window = self.evaluate_safe_window(&input, &config);
        self.health.last_error = unsupported_config_error(&config);
        if let Some(error) = &self.journal_error {
            self.health.last_error = error.clone();
            self.update_health_counts();
            return self.save_health_if_due(false);
        }
        if let Some(error) = &self.abi_error {
            self.health.last_error = error.clone();
            self.update_health_counts();
            return self.save_health_if_due(false);
        }
        if self.write_faulted {
            if !self.recovery_required && self.reload_journal_from_disk().is_ok() {
                self.health.last_error = unsupported_config_error(&config);
            } else {
                self.health.last_error =
                    "AI mutace jsou blokovány po selhání trvalého ownership zápisu".to_string();
                self.update_health_counts();
                return self.save_health_if_due(false);
            }
        }

        let mut mutated;
        if self.recovery_required || !self.recovery_keys.is_empty() {
            if let Err(error) = self.ensure_lease() {
                self.health.last_error = format!("experiment lease není dostupný: {error}");
                self.update_health_counts();
                return self.save_health_if_due(false);
            }
            self.recover_interrupted(token);
            if self.recovery_required {
                if self.dirty {
                    let _ = self.persist_items();
                }
                self.update_health_counts();
                return self.save_health_if_due(false);
            }
        }
        if !config.enabled {
            if let Err(error) = self.ensure_lease() {
                self.health.last_error = format!("experiment lease není dostupný: {error}");
            } else if let Err(error) = self.restore_all_owned(token) {
                self.health.last_error = error.to_string();
            }
            mutated = true;
        } else {
            mutated = self.process_managed(&input, &config, window.allow_managed_continue, token);
            if config.services_enabled
                && !input.game_active
                && self
                    .last_passive_observation
                    .is_none_or(|last| last.elapsed() >= PASSIVE_OBSERVATION_INTERVAL)
            {
                self.last_passive_observation = Some(Instant::now());
                self.observe_optional_features_passive();
            }
            if !config.self_optimization_enabled || input.game_active {
                self.reset_discovery_focus(&config);
            } else if window.allow_new_discovery && !mutated && !self.recovery_required {
                mutated = self.discover_one(&input, &config, token);
            }
        }
        if self.dirty {
            if let Err(error) = self.persist_items() {
                if is_journal_conflict(&error)
                    && !self.recovery_required
                    && self.reload_journal_from_disk().is_ok()
                {
                    self.health.last_error = unsupported_config_error(&config);
                    self.update_health_counts();
                    self.release_lease_if_idle();
                    self.save_health_if_due(true)?;
                    return Ok(());
                }
                self.write_faulted = true;
                self.health.last_error = error.to_string();
                self.update_health_counts();
                let _ = self.save_health_if_due(true);
                return Err(error);
            }
        }
        self.update_health_counts();
        self.release_lease_if_idle();
        self.save_health_if_due(mutated)?;
        Ok(())
    }

    pub fn shutdown(&mut self) -> io::Result<()> {
        if self.shutdown {
            return Ok(());
        }
        let token = CancellationToken::new();
        let mut result = Ok(());
        if let Some(error) = &self.journal_error {
            result = Err(invalid(format!(
                "shutdown nemůže bezpečně obnovit vlastněné prostředky: deník: {error}"
            )));
        } else if let Some(error) = &self.abi_error {
            result = Err(invalid(format!(
                "shutdown nemůže bezpečně obnovit vlastněné prostředky: ABI: {error}"
            )));
        } else if self.write_faulted {
            result = Err(invalid(
                "shutdown nemůže bezpečně obnovit vlastněné prostředky: trvalý ownership zápis selhal",
            ));
        } else {
            if let Err(error) = self.ensure_lease() {
                result = Err(error);
            } else {
                self.recover_interrupted(&token);
                if self.recovery_required {
                    result = Err(invalid("shutdown čeká na nevyřešenou ownership recovery"));
                } else if let Err(error) = self.restore_all_owned(&token) {
                    result = Err(error);
                }
                if self.dirty {
                    if let Err(error) = self.persist_items() {
                        result = Err(error);
                    }
                }
            }
        }
        self.health.enabled = false;
        self.health.updated_utc = DotNetDateTime::utc_now();
        if let Err(error) = ai_system_types::save_health(&self.health) {
            result = Err(error);
        }
        self.release_lease_if_idle();
        self.shutdown = true;
        result
    }
}
