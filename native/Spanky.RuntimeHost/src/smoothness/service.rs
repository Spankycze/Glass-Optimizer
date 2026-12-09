use std::path::PathBuf;
use std::sync::Arc;

use super::exports::{DisposePdh, SmoothnessExports};
use super::health::AiSystemSmoothnessHealth;
use super::policy::utf16_terminated;
use super::{
    CURRENT_MAX_AGE_TICKS, KIND_UTC, PERSIST_INTERVAL_TICKS, QUIET_SAMPLES_REQUIRED,
    RECOVERY_COOLDOWN_TICKS,
};
use crate::native::NativeCore;
use crate::paths::program_data_root;
use crate::time::DotNetDateTime;

/// Rust implementace AiSystemSmoothnessGuardService bez managed fallbacku.
pub struct AiSystemSmoothnessGuardService {
    _native: Arc<NativeCore>,
    pub(super) exports: Option<SmoothnessExports>,
    pub(super) dispose_logical_cpu_pdh: Option<DisposePdh>,
    pub(super) dispose_disk_pdh: Option<DisposePdh>,
    pub(super) status_path: PathBuf,
    pub(super) latest: Option<AiSystemSmoothnessHealth>,
    pub(super) last_sample_utc: Option<DotNetDateTime>,
    pub(super) last_written_utc: Option<DotNetDateTime>,
    pub(super) last_state: String,
    pub(super) sustained_logical_core_samples: i32,
    pub(super) sustained_disk_busy_samples: i32,
    pub(super) sustained_disk_latency_samples: i32,
    pub(super) stable_normal_samples: i32,
    pub(super) last_pressure_ticks: i64,
    pub(super) last_game_active: bool,
    pub(super) stopped: bool,
}

impl AiSystemSmoothnessGuardService {
    pub fn new(native: Arc<NativeCore>) -> Self {
        let exports = SmoothnessExports::load(&native);
        let dispose_logical_cpu_pdh = native.export("dispose_logical_cpu_pdh").ok();
        let dispose_disk_pdh = native.export("dispose_disk_pdh").ok();
        Self {
            _native: native,
            exports,
            dispose_logical_cpu_pdh,
            dispose_disk_pdh,
            status_path: program_data_root().join("ai-system-smoothness.json"),
            latest: None,
            last_sample_utc: None,
            last_written_utc: None,
            last_state: String::new(),
            sustained_logical_core_samples: 0,
            sustained_disk_busy_samples: 0,
            sustained_disk_latency_samples: 0,
            stable_normal_samples: 0,
            last_pressure_ticks: 0,
            last_game_active: false,
            stopped: false,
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
    pub fn current(&self) -> Option<&AiSystemSmoothnessHealth> {
        let health = self.latest.as_ref()?;
        if self.stopped {
            return None;
        }
        let now = DotNetDateTime::utc_now();
        if let Some(exports) = self.exports {
            // SAFETY: Export přijímá jen hodnoty .NET ticků a druh DateTime.
            let fresh = unsafe {
                (exports.fresh)(
                    health.updated_utc.ticks(),
                    KIND_UTC,
                    now.ticks(),
                    KIND_UTC,
                    CURRENT_MAX_AGE_TICKS,
                )
            };
            (fresh == 1).then_some(health)
        } else {
            let age = now.ticks().checked_sub(health.updated_utc.ticks())?;
            (health.updated_utc.ticks() != 0 && (0..=CURRENT_MAX_AGE_TICKS).contains(&age))
                .then_some(health)
        }
    }
    pub fn stop_sampling(&mut self) {
        if self.stopped {
            return;
        }
        self.stopped = true;
        if let Some(dispose) = self.dispose_logical_cpu_pdh {
            // SAFETY: Export nevrací chybu a uvolní PDH query vytvořený NativeCore.
            unsafe { dispose() };
        }
        if let Some(dispose) = self.dispose_disk_pdh {
            // SAFETY: Export nevrací chybu a uvolní PDH query vytvořený NativeCore.
            unsafe { dispose() };
        }
        self.latest = None;
        self.last_sample_utc = None;
        self.last_state.clear();
        self.reset_pressure_streaks(DotNetDateTime::utc_now().ticks());
    }
    pub(super) fn cpu_load_is_valid(&self, value: f64) -> bool {
        if let Some(exports) = self.exports {
            // SAFETY: Export přijímá jedinou číselnou hodnotu.
            unsafe { (exports.cpu_load_valid)(value) == 1 }
        } else {
            value.is_finite() && (0.0..=100.0).contains(&value)
        }
    }
    pub(super) fn persistence_due(&self, state: &str, now: DotNetDateTime) -> bool {
        if state != self.last_state {
            return true;
        }
        let Some(previous) = self.last_written_utc else {
            return true;
        };
        now.ticks() < previous.ticks() || now.ticks() - previous.ticks() >= PERSIST_INTERVAL_TICKS
    }
}

impl Drop for AiSystemSmoothnessGuardService {
    fn drop(&mut self) {
        self.stop_sampling();
    }
}
