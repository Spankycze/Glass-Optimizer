use std::io;
use std::path::PathBuf;
use std::sync::Arc;

use serde::{Deserialize, Serialize};

use crate::atomic_file::write_text_atomic;
use crate::native::NativeCore;
use crate::paths::program_data_root;
use crate::time::{DotNetDateTime, TICKS_PER_SECOND};

const SAMPLE_INTERVAL_TICKS: i64 = 30 * TICKS_PER_SECOND;
const RELAXED_SAMPLE_INTERVAL_TICKS: i64 = 45 * TICKS_PER_SECOND;
const RECOVERY_COOLDOWN_TICKS: i64 = 120 * TICKS_PER_SECOND;
const PERSIST_INTERVAL_TICKS: i64 = 90 * TICKS_PER_SECOND;
const CURRENT_MAX_AGE_TICKS: i64 = 120 * TICKS_PER_SECOND;
const QUIET_SAMPLES_REQUIRED: i32 = 3;
const MAX_SUSTAINED_SAMPLES: i32 = 3;
const LOGICAL_PROCESSOR_BUFFER_BYTES: usize = 64;
const KIND_UTC: u8 = 1;

type CpuLoadValid = unsafe extern "C" fn(f64) -> i32;
type ReadPhysicalMemory = unsafe extern "C" fn(*mut u64, *mut u64) -> i32;
type ReadLogicalCpuPeak = unsafe extern "C" fn(*mut u8, usize, *mut f64) -> usize;
type ReadDiskPdh = unsafe extern "C" fn(*mut f64, *mut f64) -> i32;
type DisposePdh = unsafe extern "C" fn();
type LogicalCoreNextStreak = unsafe extern "C" fn(i32, f64, f64) -> i32;
type SmoothnessEvaluate =
    unsafe extern "C" fn(f64, f64, f64, u8, u8, f64, i32, u8, f64, i32, i32) -> i32;
type DiskLatencyPressure = unsafe extern "C" fn(u8, u8, f64, u8, f64) -> i32;
type SampleGapResetRequired = unsafe extern "C" fn(i64) -> i32;
type RecoveryAllowsExperiment = unsafe extern "C" fn(i32, i64, i64, i64) -> i32;
type RecoveryRemainingSeconds = unsafe extern "C" fn(i32, i64, i64, i64) -> i32;
type SmoothnessFresh = unsafe extern "C" fn(i64, u8, i64, u8, i64) -> i32;
type DangerousAfterApplying = unsafe extern "C" fn(
    u8,
    i64,
    u8,
    f64,
    f64,
    f64,
    *const u16,
    u8,
    f64,
    u8,
    f64,
    i32,
    u8,
    f64,
    i64,
    u8,
) -> i32;

/// Okamžitý, read-only obraz systému používaný bezpečnostními branami RuntimeHostu.
#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all = "PascalCase")]
pub struct AiSystemSmoothnessHealth {
    pub updated_utc: DotNetDateTime,
    pub cpu_load_percent: f64,
    pub used_ram_percent: f64,
    // Managed AiSystemSmoothnessHealth má `FreeRamGiB`; PascalCase z `free_ram_gib`
    // dělá `FreeRamGib`, což druhá strana při case-sensitivním čtení přehlédne.
    #[serde(rename = "FreeRamGiB")]
    pub free_ram_gib: f64,
    pub state: String,
    pub detail: String,
    pub game_active: bool,
    pub disk_busy_percent: Option<f64>,
    pub disk_latency_ms: Option<f64>,
    pub recovery_wait_seconds: i32,
    pub hottest_logical_processor_percent: Option<f64>,
    pub hottest_logical_processor: String,
    pub logical_core_pressure_samples: i32,
}

#[derive(Clone)]
struct LogicalCorePeak {
    percent: f64,
    name: String,
}

#[derive(Clone, Copy)]
struct SmoothnessExports {
    cpu_load_valid: CpuLoadValid,
    read_physical_memory: ReadPhysicalMemory,
    read_logical_cpu_peak: ReadLogicalCpuPeak,
    read_disk_pdh: ReadDiskPdh,
    logical_core_next_streak: LogicalCoreNextStreak,
    evaluate: SmoothnessEvaluate,
    disk_latency_pressure: DiskLatencyPressure,
    sample_gap_reset_required: SampleGapResetRequired,
    recovery_allows_experiment: RecoveryAllowsExperiment,
    recovery_remaining_seconds: RecoveryRemainingSeconds,
    fresh: SmoothnessFresh,
    dangerous_after_applying: DangerousAfterApplying,
}

impl SmoothnessExports {
    fn load(native: &NativeCore) -> Option<Self> {
        Some(Self {
            cpu_load_valid: native.export("ai_cpu_load_is_valid").ok()?,
            read_physical_memory: native.export("try_read_physical_memory").ok()?,
            read_logical_cpu_peak: native.export("try_read_logical_cpu_peak").ok()?,
            read_disk_pdh: native.export("try_read_disk_pdh").ok()?,
            logical_core_next_streak: native.export("ai_logical_core_next_streak").ok()?,
            evaluate: native.export("ai_smoothness_evaluate").ok()?,
            disk_latency_pressure: native.export("ai_smoothness_disk_latency_pressure").ok()?,
            sample_gap_reset_required: native
                .export("ai_smoothness_sample_gap_reset_required")
                .ok()?,
            recovery_allows_experiment: native
                .export("ai_smoothness_recovery_allows_experiment")
                .ok()?,
            recovery_remaining_seconds: native
                .export("ai_smoothness_recovery_remaining_seconds")
                .ok()?,
            fresh: native.export("smoothness_fresh").ok()?,
            dangerous_after_applying: native.export("ai_dangerous_after_applying").ok()?,
        })
    }
}

/// Rust implementace AiSystemSmoothnessGuardService bez managed fallbacku.
pub struct AiSystemSmoothnessGuardService {
    _native: Arc<NativeCore>,
    exports: Option<SmoothnessExports>,
    dispose_logical_cpu_pdh: Option<DisposePdh>,
    dispose_disk_pdh: Option<DisposePdh>,
    status_path: PathBuf,
    latest: Option<AiSystemSmoothnessHealth>,
    last_sample_utc: Option<DotNetDateTime>,
    last_written_utc: Option<DotNetDateTime>,
    last_state: String,
    sustained_logical_core_samples: i32,
    sustained_disk_busy_samples: i32,
    sustained_disk_latency_samples: i32,
    stable_normal_samples: i32,
    last_pressure_ticks: i64,
    last_game_active: bool,
    stopped: bool,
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

        let game_transition = self.last_sample_utc.is_some() && self.last_game_active != game_active;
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

    fn cpu_load_is_valid(&self, value: f64) -> bool {
        if let Some(exports) = self.exports {
            // SAFETY: Export přijímá jedinou číselnou hodnotu.
            unsafe { (exports.cpu_load_valid)(value) == 1 }
        } else {
            value.is_finite() && (0.0..=100.0).contains(&value)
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

    fn persistence_due(&self, state: &str, now: DotNetDateTime) -> bool {
        if state != self.last_state {
            return true;
        }
        let Some(previous) = self.last_written_utc else {
            return true;
        };
        now.ticks() < previous.ticks() || now.ticks() - previous.ticks() >= PERSIST_INTERVAL_TICKS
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

    fn reset_pressure_streaks(&mut self, now_ticks: i64) {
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

fn read_physical_memory(exports: SmoothnessExports) -> io::Result<(u64, u64)> {
    let mut total = 0_u64;
    let mut available = 0_u64;
    // SAFETY: Oba výstupní ukazatele směřují na platné místní u64 proměnné.
    let result = unsafe { (exports.read_physical_memory)(&mut total, &mut available) };
    if result != 1 || total == 0 || available > total {
        return Err(invalid_evidence("physical memory"));
    }
    Ok((total, available))
}

fn read_logical_cpu_peak(exports: SmoothnessExports) -> Option<LogicalCorePeak> {
    let mut name = [0_u8; LOGICAL_PROCESSOR_BUFFER_BYTES];
    let mut percent = 0.0_f64;
    // SAFETY: Buffer je zapisovatelný po celou deklarovanou kapacitu a percent
    // je platný výstupní f64 slot; export respektuje capacity.
    let required =
        unsafe { (exports.read_logical_cpu_peak)(name.as_mut_ptr(), name.len(), &mut percent) };
    if !(2..=LOGICAL_PROCESSOR_BUFFER_BYTES).contains(&required)
        || name[required - 1] != 0
        || !percent.is_finite()
        || !(0.0..=100.0).contains(&percent)
    {
        return None;
    }
    let text = std::str::from_utf8(&name[..required - 1]).ok()?;
    (!text.is_empty()).then(|| LogicalCorePeak {
        percent,
        name: text.to_string(),
    })
}

fn read_disk_pdh(exports: SmoothnessExports) -> (Option<f64>, Option<f64>) {
    let mut busy = 0.0_f64;
    let mut latency_seconds = -1.0_f64;
    // SAFETY: Oba výstupní ukazatele směřují na platné místní f64 proměnné.
    let result = unsafe { (exports.read_disk_pdh)(&mut busy, &mut latency_seconds) };
    if result != 1 || !busy.is_finite() {
        return (None, None);
    }
    let busy = busy.clamp(0.0, 100.0);
    let latency_ms = if latency_seconds.is_finite() && (0.0..=5.0).contains(&latency_seconds) {
        Some(latency_seconds * 1000.0)
    } else {
        None
    };
    (Some(busy), latency_ms)
}

fn state_name(value: i32) -> Option<&'static str> {
    match value {
        0 => Some("Unknown"),
        1 => Some("Memory pressure"),
        2 => Some("CPU pressure"),
        3 => Some("Single-core pressure"),
        4 => Some("Gaming"),
        5 => Some("Disk pressure"),
        6 => Some("Disk latency"),
        7 => Some("Normal"),
        _ => None,
    }
}

fn detail_for_state(
    state: &str,
    logical_core: Option<&LogicalCorePeak>,
    sustained_logical_core_samples: i32,
) -> String {
    match state {
        "Memory pressure" => "Nízká volná RAM: odkládám nové výkonové experimenty.".to_string(),
        "CPU pressure" => "Vysoké vytížení CPU: odkládám ladění a chráním odezvu.".to_string(),
        "Single-core pressure" => {
            if sustained_logical_core_samples >= QUIET_SAMPLES_REQUIRED {
                if let Some(peak) = logical_core {
                    format!(
                        "Opakovaně přetížený logický procesor (aktuálně {}: {:.0}%): odkládám nové experimenty a chráním odezvu.",
                        peak.name, peak.percent
                    )
                } else {
                    "Opakovaně přetížený logický procesor: odkládám nové experimenty a chráním odezvu."
                        .to_string()
                }
            } else {
                "Bez zjištěného výrazného tlaku na CPU/RAM.".to_string()
            }
        }
        "Disk pressure" => {
            "Dlouhodobě vytížené úložiště: odkládám experimenty pro zachování odezvy.".to_string()
        }
        "Disk latency" => {
            "Opakovaná vysoká latence SSD/HDD: odkládám výkonové experimenty.".to_string()
        }
        "Gaming" => "Hra aktivní: bez experimentů služeb/úloh/CPU.".to_string(),
        "Unknown" => "Měření výkonu není dostupné. AI ladění je dočasně pozastaveno.".to_string(),
        _ => "Bez zjištěného výrazného tlaku na CPU/RAM.".to_string(),
    }
}

fn utf16_terminated(value: &str) -> Vec<u16> {
    value.encode_utf16().chain(std::iter::once(0)).collect()
}

fn invalid_evidence(subject: &str) -> io::Error {
    io::Error::new(
        io::ErrorKind::InvalidData,
        format!("NativeCore returned invalid {subject} evidence"),
    )
}

fn adaptive_sample_interval_ticks(
    game_active: bool,
    last_state: &str,
    stable_normal_samples: i32,
    cpu_load_percent: f64,
    sustained_pressure: bool,
) -> i64 {
    if game_active {
        return RELAXED_SAMPLE_INTERVAL_TICKS;
    }
    if last_state == "Normal"
        && stable_normal_samples >= QUIET_SAMPLES_REQUIRED
        && !sustained_pressure
        && cpu_load_percent.is_finite()
        && cpu_load_percent < 15.0
    {
        return RELAXED_SAMPLE_INTERVAL_TICKS;
    }
    SAMPLE_INTERVAL_TICKS
}

fn round_to_even(value: f64, digits: u32) -> f64 {
    if !value.is_finite() || digits > 15 {
        return value;
    }
    let factor = 10_f64.powi(digits as i32);
    let scaled = value * factor;
    let lower = scaled.floor();
    let fraction = scaled - lower;
    let rounded = if fraction < 0.5 {
        lower
    } else if fraction > 0.5 {
        lower + 1.0
    } else if (lower / 2.0).fract() == 0.0 {
        lower
    } else {
        lower + 1.0
    };
    rounded / factor
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn adaptive_sample_interval_relaxes_during_game_and_quiet_normal() {
        assert_eq!(
            adaptive_sample_interval_ticks(true, "Gaming", 0, 55.0, false),
            RELAXED_SAMPLE_INTERVAL_TICKS
        );
        assert_eq!(
            adaptive_sample_interval_ticks(false, "Normal", QUIET_SAMPLES_REQUIRED, 8.0, false),
            RELAXED_SAMPLE_INTERVAL_TICKS
        );
        assert_eq!(
            adaptive_sample_interval_ticks(false, "Normal", QUIET_SAMPLES_REQUIRED, 25.0, false),
            SAMPLE_INTERVAL_TICKS
        );
        assert_eq!(
            adaptive_sample_interval_ticks(false, "Normal", 1, 5.0, false),
            SAMPLE_INTERVAL_TICKS
        );
        assert_eq!(
            adaptive_sample_interval_ticks(false, "Normal", QUIET_SAMPLES_REQUIRED, 5.0, true),
            SAMPLE_INTERVAL_TICKS
        );
    }
}
