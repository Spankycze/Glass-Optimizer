use super::exports::*;
use super::health::*;
use super::*;

/// Rust implementace AiSystemSmoothnessGuardService bez managed fallbacku.
pub struct AiSystemSmoothnessGuardService {
    pub(super) _native: Arc<NativeCore>,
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

    pub(super) fn publish_unavailable(&mut self, now: DotNetDateTime, game_active: bool) {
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

    pub(super) fn persistence_due(&self, state: &str, now: DotNetDateTime) -> bool {
        if state != self.last_state {
            return true;
        }
        let Some(previous) = self.last_written_utc else {
            return true;
        };
        now.ticks() < previous.ticks() || now.ticks() - previous.ticks() >= PERSIST_INTERVAL_TICKS
    }

    pub(super) fn update_recovery_state(&mut self, state: &str, now_ticks: i64) {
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

impl Drop for AiSystemSmoothnessGuardService {
    fn drop(&mut self) {
        self.stop_sampling();
    }
}
