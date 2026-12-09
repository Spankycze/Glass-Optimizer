use std::io;

use super::exports::SmoothnessExports;
use super::health::AiSystemSmoothnessHealth;
use super::policy::{
    adaptive_sample_interval_ticks, detail_for_state, invalid_evidence, round_to_even, state_name,
};
use super::readers::{read_disk_pdh, read_logical_cpu_peak, read_physical_memory};
use super::service::AiSystemSmoothnessGuardService;
use super::{MAX_SUSTAINED_SAMPLES, QUIET_SAMPLES_REQUIRED, RECOVERY_COOLDOWN_TICKS};
use crate::atomic_file::write_text_atomic;
use crate::time::DotNetDateTime;

impl AiSystemSmoothnessGuardService {
    pub fn sample_if_due(&mut self, cpu_load_percent: f64, game_active: bool) {
        if self.stopped {
            return;
        }

        let now = DotNetDateTime::utc_now();
        if !self.cpu_load_is_valid(cpu_load_percent) {
            self.last_sample_utc = None;
            self.publish_unavailable(now, game_active);
            return;
        }

        let Some(exports) = self.exports else {
            self.last_sample_utc = Some(now);
            self.publish_unavailable(now, game_active);
            return;
        };

        let game_transition =
            self.last_sample_utc.is_some() && self.last_game_active != game_active;
        if let Some(previous) = self.last_sample_utc {
            let gap = now.ticks() - previous.ticks();
            let interval = adaptive_sample_interval_ticks(
                game_active,
                &self.last_state,
                self.stable_normal_samples,
                cpu_load_percent,
                self.sustained_logical_core_samples > 0
                    || self.sustained_disk_busy_samples > 0
                    || self.sustained_disk_latency_samples > 0,
            );
            if !game_transition && (0..interval).contains(&gap) {
                return;
            }
            // SAFETY: Export přijímá pouze hodnoty .NET ticků a nemá ukazatele.
            let reset = unsafe { (exports.sample_gap_reset_required)(gap) };
            if reset == 1 {
                self.latest = None;
                self.last_state.clear();
                self.reset_pressure_streaks(now.ticks());
            } else if reset != 0 {
                self.last_sample_utc = Some(now);
                self.last_game_active = game_active;
                self.publish_unavailable(now, game_active);
                return;
            }
        }

        self.last_sample_utc = Some(now);
        self.last_game_active = game_active;
        if let Err(error) = self.sample_valid(now, cpu_load_percent, game_active, exports) {
            crate::logging::error(
                "ai-system",
                "CPU/RAM/disk smoothness sample failed",
                Some(&error),
            );
            self.publish_unavailable(now, game_active);
        }
    }
    fn sample_valid(
        &mut self,
        now: DotNetDateTime,
        cpu_load_percent: f64,
        game_active: bool,
        exports: SmoothnessExports,
    ) -> io::Result<()> {
        let (total_physical, available_physical) = read_physical_memory(exports)?;
        let logical_core = read_logical_cpu_peak(exports);
        // SAFETY: Export má pouze číselné argumenty a žádné ukazatele.
        self.sustained_logical_core_samples = unsafe {
            (exports.logical_core_next_streak)(
                self.sustained_logical_core_samples,
                logical_core.as_ref().map_or(f64::NAN, |peak| peak.percent),
                cpu_load_percent,
            )
        };
        if !(0..=MAX_SUSTAINED_SAMPLES).contains(&self.sustained_logical_core_samples) {
            return Err(invalid_evidence("logical-core pressure streak"));
        }

        // Při aktivní hře NativeCore vyhodnocuje stav jako Gaming před kontrolou
        // disku a experimenty jsou zakázané; přeskočením PDH diskového dotazu
        // eliminujeme zbytečnou režii měření během hraní.
        let (disk_busy, disk_latency_ms) = if game_active {
            self.sustained_disk_busy_samples = 0;
            self.sustained_disk_latency_samples = 0;
            (None, None)
        } else {
            let (busy, latency_ms) = read_disk_pdh(exports);
            self.sustained_disk_busy_samples =
                if busy.is_some_and(|value| (80.0..=100.0).contains(&value)) {
                    (self.sustained_disk_busy_samples + 1).min(MAX_SUSTAINED_SAMPLES)
                } else {
                    0
                };

            // SAFETY: Export přijímá jen hodnoty a příznaky přítomnosti nullable polí.
            let latency_pressure = unsafe {
                (exports.disk_latency_pressure)(
                    0,
                    u8::from(busy.is_some()),
                    busy.unwrap_or(0.0),
                    u8::from(latency_ms.is_some()),
                    latency_ms.unwrap_or(0.0),
                )
            };
            if !(0..=1).contains(&latency_pressure) {
                return Err(invalid_evidence("disk latency policy"));
            }
            self.sustained_disk_latency_samples = if latency_pressure == 1 {
                (self.sustained_disk_latency_samples + 1).min(MAX_SUSTAINED_SAMPLES)
            } else {
                0
            };
            (busy, latency_ms)
        };

        let free_gib = available_physical as f64 / 1_073_741_824.0;
        let used_percent = 100.0 * (1.0 - available_physical as f64 / total_physical as f64);
        // SAFETY: Export má pouze číselné argumenty a příznaky nullable disk hodnot.
        let state_code = unsafe {
            (exports.evaluate)(
                used_percent,
                free_gib,
                cpu_load_percent,
                u8::from(game_active),
                u8::from(disk_busy.is_some()),
                disk_busy.unwrap_or(0.0),
                self.sustained_disk_busy_samples,
                u8::from(disk_latency_ms.is_some()),
                disk_latency_ms.unwrap_or(0.0),
                self.sustained_disk_latency_samples,
                self.sustained_logical_core_samples,
            )
        };
        let state = state_name(state_code)
            .ok_or_else(|| invalid_evidence("smoothness pressure classification"))?;
        self.update_recovery_state(state, now.ticks());

        // SAFETY: Export pracuje pouze s číselnými ticky a počty vzorků.
        let recovery_wait_seconds = unsafe {
            (exports.recovery_remaining_seconds)(
                self.stable_normal_samples,
                self.last_pressure_ticks,
                now.ticks(),
                RECOVERY_COOLDOWN_TICKS,
            )
        };
        if recovery_wait_seconds < 0 {
            return Err(invalid_evidence("smoothness recovery countdown"));
        }

        let detail = detail_for_state(
            state,
            logical_core.as_ref(),
            self.sustained_logical_core_samples,
        );
        let health = AiSystemSmoothnessHealth {
            updated_utc: now,
            cpu_load_percent: round_to_even(cpu_load_percent, 1),
            used_ram_percent: round_to_even(used_percent, 1),
            free_ram_gib: round_to_even(free_gib, 2),
            state: state.to_string(),
            detail,
            game_active,
            disk_busy_percent: disk_busy.map(|value| round_to_even(value, 1)),
            disk_latency_ms: disk_latency_ms.map(|value| round_to_even(value, 1)),
            recovery_wait_seconds,
            hottest_logical_processor_percent: logical_core.as_ref().map(|peak| peak.percent),
            hottest_logical_processor: logical_core.map_or_else(String::new, |peak| peak.name),
            logical_core_pressure_samples: self.sustained_logical_core_samples,
        };
        let persist = self.persistence_due(state, now);
        let json = if persist {
            Some(
                serde_json::to_string(&health)
                    .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))?,
            )
        } else {
            None
        };
        self.latest = Some(health);

        if let Some(json) = json {
            write_text_atomic(&self.status_path, &json)?;
            self.last_state = state.to_string();
            self.last_written_utc = Some(now);
        }
        Ok(())
    }
    fn publish_unavailable(&mut self, now: DotNetDateTime, game_active: bool) {
        self.latest = None;
        self.reset_pressure_streaks(now.ticks());
        let unavailable = AiSystemSmoothnessHealth {
            updated_utc: now,
            cpu_load_percent: 0.0,
            used_ram_percent: 0.0,
            free_ram_gib: 0.0,
            state: "Unknown".to_string(),
            detail: "Měření výkonu není dostupné. AI ladění je dočasně pozastaveno.".to_string(),
            game_active,
            disk_busy_percent: None,
            disk_latency_ms: None,
            recovery_wait_seconds: 0,
            hottest_logical_processor_percent: None,
            hottest_logical_processor: String::new(),
            logical_core_pressure_samples: 0,
        };
        let json = self
            .persistence_due("Unknown", now)
            .then(|| serde_json::to_string(&unavailable).ok())
            .flatten();
        self.latest = Some(unavailable);

        if let Some(json) = json {
            if write_text_atomic(&self.status_path, &json).is_ok() {
                self.last_state = "Unknown".to_string();
                self.last_written_utc = Some(now);
            }
        }
    }
    fn update_recovery_state(&mut self, state: &str, now_ticks: i64) {
        if state == "Normal" {
            self.stable_normal_samples =
                (self.stable_normal_samples + 1).min(QUIET_SAMPLES_REQUIRED);
        } else {
            self.stable_normal_samples = 0;
            self.last_pressure_ticks = now_ticks;
        }
    }
    pub(super) fn reset_pressure_streaks(&mut self, now_ticks: i64) {
        self.sustained_logical_core_samples = 0;
        self.sustained_disk_busy_samples = 0;
        self.sustained_disk_latency_samples = 0;
        self.stable_normal_samples = 0;
        self.last_pressure_ticks = now_ticks;
    }
}
