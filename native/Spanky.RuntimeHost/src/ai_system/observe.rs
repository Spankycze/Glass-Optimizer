use crate::ai_system_catalog::{OPTIONAL_FEATURES, SERVICE_ALLOWLIST};
use crate::time::DotNetDateTime;

use super::abi::Abi;
use super::registry::{parse_service_status_snapshot, read_utf8_snapshot};
use super::{AiSystemResourceManagerService, KIND_UTC};

pub(super) fn passive_observation_reason(area: &str, state: u32, long_stopped: bool) -> String {
    let mut reason = match state {
        1 => format!("Sledování [{area}]: nyní neběží; dlouhodobé využití není ověřené"),
        4 => format!("Sledování [{area}]: služba běží; skutečné využití není ověřené"),
        _ => format!("Sledování [{area}]: služba mění stav / je pozastavená; využití není ověřené"),
    };
    if long_stopped {
        reason.push_str("; 6 h bez běhu při kontrolních vzorcích (mezi nimi neověřeno)");
    }
    reason
}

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
}
