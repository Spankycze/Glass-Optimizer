use std::io;
use std::time::Duration;

use crate::ai_system_catalog::{DRIVER_ALLOWLIST, SERVICE_ALLOWLIST, TASK_ALLOWLIST};
use crate::ai_system_policy::Baseline;
use crate::ai_system_types::AiSystemRuntimeConfig;
use crate::ai_system_win32::{read_service_start, validate_driver_provenance};
use crate::time::DotNetDateTime;

use super::task_xml::task_trigger_block_reason;
use super::types::AiSystemTickInput;
use super::types::{DriverObservation, TaskObservation};
use super::util::{invalid, item_key};
use super::win32::{query_service_status, SERVICE_STOPPED};
use super::MAX_DISCOVERY_PROBES_PER_TICK;
use super::{AiSystemResourceManagerService, REQUIRED_SAMPLES, TASK_MIN_LAST_RUN_AGE_SECONDS};
use crate::cancel::CancellationToken;

impl AiSystemResourceManagerService {
    pub(super) fn observe_driver(&self, name: &str) -> io::Result<DriverObservation> {
        let registry = self.read_service_registry(name)?;
        validate_driver_provenance(&registry)
            .map_err(|reason| io::Error::new(io::ErrorKind::PermissionDenied, reason))?;
        let start = registry
            .start
            .ok_or_else(|| invalid("driver nemá Start v registry"))?;
        let direct_start = read_service_start(name)?;
        let service_type = registry
            .service_type
            .ok_or_else(|| invalid("driver nemá Type v registry"))?;
        if direct_start != start {
            return Err(invalid(
                "driver Start není konzistentní s registry snapshot",
            ));
        }
        let status = query_service_status(name)?;
        if !(1..=7).contains(&status.current_state) {
            return Err(invalid("driver má neznámý runtime stav"));
        }
        Ok(DriverObservation {
            attached: registry.enum_count.unwrap_or(0) != 0,
            status: status.current_state,
            start,
            service_type,
        })
    }

    pub(super) fn driver_candidate_reason(observed: &DriverObservation) -> io::Result<()> {
        if !matches!(observed.start, 2 | 3) {
            return Err(invalid("driver není v Automatic/Demand stavu"));
        }
        if observed.status != SERVICE_STOPPED {
            return Err(invalid("driver není zastavený"));
        }
        if observed.attached {
            return Err(invalid("driver má připojené zařízení"));
        }
        if observed.service_type != 1 {
            return Err(invalid("driver nemá kernel driver type"));
        }
        Ok(())
    }

    pub(super) fn task_definition_safe(
        &self,
        path: &str,
        next_run: Option<DotNetDateTime>,
    ) -> io::Result<()> {
        let xml = match self.native.get_task_xml(path) {
            crate::native::TaskXmlRead::Found(xml) => xml,
            crate::native::TaskXmlRead::Missing => {
                return Err(invalid("task není registrovaný"));
            }
            crate::native::TaskXmlRead::Refused(code) => {
                return Err(io::Error::other(format!(
                    "Task Scheduler odmítl XML tasku {path:?}: {code:#010x}"
                )));
            }
            crate::native::TaskXmlRead::NoVerdict => {
                return Err(invalid("XML tasku nemá verdikt"));
            }
        };
        if let Some(reason) = task_trigger_block_reason(&xml, next_run, DotNetDateTime::utc_now()) {
            return Err(invalid(reason));
        }
        Ok(())
    }

    pub(super) fn task_candidate_reason(
        &self,
        path: &str,
        observed: &TaskObservation,
    ) -> io::Result<()> {
        let now = DotNetDateTime::utc_now();
        if !observed.enabled {
            return Err(invalid("task není povolený"));
        }
        if observed.running {
            return Err(invalid("task právě běží"));
        }
        if observed.last_run.is_some_and(|last| {
            last.ticks()
                > now
                    .ticks()
                    .saturating_sub(TASK_MIN_LAST_RUN_AGE_SECONDS * 10_000_000)
        }) {
            return Err(invalid("task běžel nedávno nebo má budoucí LastRunTime"));
        }
        self.task_definition_safe(path, observed.next_run)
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

    pub(super) fn reset_discovery_focus(&mut self, config: &AiSystemRuntimeConfig) {
        if let Some(candidate_index) = self.focus.take() {
            if let Some((kind, id)) = Self::candidate_at(config, candidate_index) {
                if let Some(item_index) = self.item_index(kind, id) {
                    if self.items[item_index].observation_since_utc.is_some() {
                        self.items[item_index].observation_since_utc = None;
                        self.dirty = true;
                    }
                }
            }
        }
        self.baselines.clear();
    }

    pub(super) fn discover_one(
        &mut self,
        input: &AiSystemTickInput,
        config: &AiSystemRuntimeConfig,
        token: &CancellationToken,
    ) -> bool {
        let count = Self::candidate_count(config);
        if count == 0 {
            return false;
        }
        let max_probes = count.min(MAX_DISCOVERY_PROBES_PER_TICK);
        let mut candidate_index = self.focus.unwrap_or(self.cursor % count);
        let mut selected: Option<(usize, &'static str, &'static str, usize)> = None;
        for _ in 0..max_probes {
            if candidate_index >= count {
                candidate_index = 0;
            }
            let Some((kind, id)) = Self::candidate_at(config, candidate_index) else {
                self.advance_focus(candidate_index, count);
                candidate_index = (candidate_index + 1) % count;
                continue;
            };
            let item_index = self.ensure_item(kind, id);
            if self.items[item_index].managed
                || self.items[item_index]
                    .cooldown_until_utc
                    .is_some_and(|until| until.ticks() > DotNetDateTime::utc_now().ticks())
            {
                self.advance_focus(candidate_index, count);
                candidate_index = (candidate_index + 1) % count;
                continue;
            }
            let focus_key = item_key(kind, id);
            let skip_probe = self.focus == Some(candidate_index)
                && self
                    .baselines
                    .get(&focus_key)
                    .is_some_and(|baseline| !baseline.is_stale() && !baseline.probe_due());
            if !skip_probe {
                if let Err(error) = match kind {
                    "service" => self.observe_service(id).and_then(|observed| {
                        self.service_candidate_reason(id, &observed)?;
                        Ok(())
                    }),
                    "task" => self.task_runtime(id).and_then(|observed| {
                        self.task_candidate_reason(id, &observed)?;
                        Ok(())
                    }),
                    "driver" => self.observe_driver(id).and_then(|observed| {
                        Self::driver_candidate_reason(&observed)?;
                        Ok(())
                    }),
                    _ => Err(invalid("neznámý kind kandidáta")),
                } {
                    self.block_candidate(item_index, &error.to_string());
                    self.advance_focus(candidate_index, count);
                    candidate_index = (candidate_index + 1) % count;
                    continue;
                }
                if let Some(baseline) = self.baselines.get_mut(&focus_key) {
                    baseline.mark_probed();
                }
            }
            selected = Some((candidate_index, kind, id, item_index));
            break;
        }
        let Some((candidate_index, kind, id, item_index)) = selected else {
            return false;
        };
        let key = item_key(kind, id);
        if self.baselines.get(&key).is_some_and(Baseline::is_stale) {
            self.baselines.remove(&key);
            if self.items[item_index].observation_since_utc.is_some() {
                self.items[item_index].observation_since_utc = None;
                self.dirty = true;
            }
        }
        let (baseline_ready, baseline_load) = {
            let baseline = self
                .baselines
                .entry(key.clone())
                .or_insert_with(Baseline::new);
            if baseline.sample_due() {
                baseline.add(input.cpu_load_percent);
            }
            let ready = baseline.samples >= REQUIRED_SAMPLES
                && baseline.started.elapsed()
                    >= Duration::from_secs(config.observation_seconds as u64);
            (ready, baseline.mean())
        };
        if self.items[item_index].observation_since_utc.is_none() {
            self.items[item_index].observation_since_utc = Some(DotNetDateTime::utc_now());
            self.dirty = true;
        }
        if !self.items[item_index].blocked_reason.is_empty() {
            self.items[item_index].blocked_reason.clear();
            self.dirty = true;
        }
        if !baseline_ready {
            self.focus = Some(candidate_index);
            return false;
        }
        if let Err(error) = self.ensure_lease() {
            self.health.last_error = format!("experiment lease není dostupný: {error}");
            self.focus = Some(candidate_index);
            return false;
        }
        let baseline_ram = input.available_ram_mib;
        let result = match kind {
            "service" => {
                self.start_service_trial(item_index, id, baseline_load, baseline_ram, token)
            }
            "task" => self.start_task_trial(item_index, id, baseline_load, baseline_ram, token),
            "driver" => self.start_driver_trial(item_index, id, baseline_load, baseline_ram, token),
            _ => Err(invalid("neznámý kind kandidáta")),
        };
        match result {
            Ok(()) => {
                self.baselines.remove(&key);
                self.advance_focus(candidate_index, count);
                true
            }
            Err(error) => {
                if !token.is_cancelled() {
                    self.block_candidate(item_index, &error.to_string());
                    self.health.last_error = error.to_string();
                }
                self.advance_focus(candidate_index, count);
                false
            }
        }
    }
}
