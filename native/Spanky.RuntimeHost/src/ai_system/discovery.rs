use super::*;

impl AiSystemResourceManagerService {
    pub(super) fn observe_optional_features_passive(&mut self) {
        let Some(abi) = self.abi else {
            return;
        };
        let Ok(payload) = read_utf8_snapshot(
            |buffer, capacity| {
                // SAFETY: `buffer` má přidělenou kapacitu `capacity` bajtů.
                unsafe { (abi.service_status_snapshot)(buffer, capacity) }
            },
            512 * 1024,
        ) else {
            return;
        };
        let Ok(states) = parse_service_status_snapshot(&payload) else {
            return;
        };
        let now = DotNetDateTime::utc_now();

        for &candidate in SERVICE_ALLOWLIST {
            if let Some(&state) = states.get(&candidate.to_ascii_lowercase()) {
                self.observe_one_feature_passive(abi, candidate, "AI kandidáti", state, true, now);
            }
        }
        for &(service_name, area) in OPTIONAL_FEATURES {
            if SERVICE_ALLOWLIST
                .iter()
                .any(|item| item.eq_ignore_ascii_case(service_name))
            {
                continue;
            }
            if let Some(&state) = states.get(&service_name.to_ascii_lowercase()) {
                self.observe_one_feature_passive(abi, service_name, area, state, false, now);
            }
        }
    }

    pub(super) fn observe_one_feature_passive(
        &mut self,
        abi: Abi,
        service_name: &str,
        area: &str,
        state: u32,
        automatically_eligible: bool,
        now: DotNetDateTime,
    ) {
        let index = self.ensure_item("service", service_name);
        if self.items[index].managed {
            return;
        }
        let prev = match (
            self.items[index].feature_first_observed_utc,
            self.items[index].feature_last_observed_utc,
            self.items[index].feature_observed_running,
        ) {
            (Some(first), Some(last), Some(was_running)) => Some((
                first.ticks(),
                last.ticks(),
                self.items[index].feature_observation_samples,
                was_running,
            )),
            _ => None,
        };
        let running = state != 1;
        let mut next_first_ticks = 0_i64;
        let mut next_first_kind = 0_u8;
        let mut next_last_ticks = 0_i64;
        let mut next_last_kind = 0_u8;
        let mut next_samples = 0_i32;
        let mut next_was_running = 0_u8;
        // SAFETY: Všechny výstupní ukazatele směřují na platné místní proměnné.
        let status = unsafe {
            (abi.observation_next)(
                u8::from(prev.is_some()),
                prev.map_or(0, |value| value.0),
                KIND_UTC,
                prev.map_or(0, |value| value.1),
                KIND_UTC,
                prev.map_or(0, |value| value.2),
                u8::from(prev.is_some_and(|value| value.3)),
                now.ticks(),
                KIND_UTC,
                u8::from(running),
                &mut next_first_ticks,
                &mut next_first_kind,
                &mut next_last_ticks,
                &mut next_last_kind,
                &mut next_samples,
                &mut next_was_running,
            )
        };
        if status != 0 || next_first_kind != KIND_UTC || next_last_kind != KIND_UTC {
            return;
        }
        // SAFETY: Čistě číselné argumenty bez ukazatelů.
        let must_refresh = unsafe {
            (abi.probe_must_refresh)(
                0,
                u8::from(prev.is_some()),
                prev.map_or(0, |value| value.0),
                prev.map_or(0, |value| value.1),
                prev.map_or(0, |value| value.2),
                u8::from(prev.is_some_and(|value| value.3)),
                next_first_ticks,
                next_last_ticks,
                next_samples,
                next_was_running,
            )
        };
        if must_refresh != 1 {
            return;
        }
        let (Some(first_utc), Some(last_utc)) = (
            DotNetDateTime::from_ticks(next_first_ticks),
            DotNetDateTime::from_ticks(next_last_ticks),
        ) else {
            return;
        };
        // SAFETY: Čistě číselné argumenty bez ukazatelů.
        let long_stopped = unsafe {
            (abi.has_long_stopped_observation)(
                next_first_ticks,
                next_first_kind,
                next_last_ticks,
                next_last_kind,
                next_samples,
                next_was_running,
                now.ticks(),
            )
        } == 1;

        let item = &mut self.items[index];
        item.feature_first_observed_utc = Some(first_utc);
        item.feature_last_observed_utc = Some(last_utc);
        item.feature_observation_samples = next_samples;
        item.feature_observed_running = Some(next_was_running != 0);
        if !automatically_eligible {
            if item.last_action.is_empty() {
                item.last_action = "none".to_string();
            }
            if item.last_action == "none" && !item.sleeping && item.rollbacks == 0 {
                item.blocked_reason = passive_observation_reason(area, state, long_stopped);
            }
        }
        self.dirty = true;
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
