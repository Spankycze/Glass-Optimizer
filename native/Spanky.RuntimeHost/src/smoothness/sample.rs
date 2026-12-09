use super::exports::*;
use super::health::*;
use super::policy::*;
use super::readers::*;
use super::*;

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

    pub fn allows_background_experiment(&self) -> bool {
        let Some(health) = self.latest.as_ref() else {
            return false;
        };
        if self.stopped
            || health.state != "Normal"
            || health.game_active
            || self.stable_normal_samples < QUIET_SAMPLES_REQUIRED
        {
            return false;
        }
        let Some(exports) = self.exports else {
            return false;
        };
        let now = DotNetDateTime::utc_now();
        let state = utf16_terminated(&health.state);
        let peak_present = u8::from(health.hottest_logical_processor_percent.is_some());
        // SAFETY: Stav je null-terminated UTF-16 a žije po celé volání; všechny
        // výstupní ukazatele nejsou potřeba a číselné argumenty jsou hodnoty.
        let dangerous = unsafe {
            (exports.dangerous_after_applying)(
                1,
                health.updated_utc.ticks(),
                KIND_UTC,
                health.cpu_load_percent,
                health.used_ram_percent,
                health.free_ram_gib,
                state.as_ptr(),
                u8::from(health.disk_busy_percent.is_some()),
                health.disk_busy_percent.unwrap_or(0.0),
                u8::from(health.disk_latency_ms.is_some()),
                health.disk_latency_ms.unwrap_or(0.0),
                health.logical_core_pressure_samples,
                peak_present,
                health.hottest_logical_processor_percent.unwrap_or(0.0),
                now.ticks(),
                KIND_UTC,
            )
        };
        if dangerous != 0 {
            return false;
        }

        // SAFETY: Export pracuje pouze s číselnými ticky a nemá ukazatele.
        let recovery = unsafe {
            (exports.recovery_allows_experiment)(
                self.stable_normal_samples,
                self.last_pressure_ticks,
                now.ticks(),
                RECOVERY_COOLDOWN_TICKS,
            )
        };
        recovery == 1
    }

    pub(super) fn cpu_load_is_valid(&self, value: f64) -> bool {
        if let Some(exports) = self.exports {
            // SAFETY: Export přijímá jedinou číselnou hodnotu.
            unsafe { (exports.cpu_load_valid)(value) == 1 }
        } else {
            value.is_finite() && (0.0..=100.0).contains(&value)
        }
    }

    pub(super) fn sample_valid(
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
}
