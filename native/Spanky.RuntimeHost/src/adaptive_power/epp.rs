use std::ffi::c_void;
use std::fs::{self, File};
use std::io::{self, Read};
use std::os::windows::ffi::OsStrExt;
use std::path::PathBuf;
use std::sync::Arc;
use std::time::{Duration, Instant};

use windows::core::PCWSTR;
use windows::Win32::Foundation::{
    CloseHandle, GetHandleInformation, GENERIC_READ, GENERIC_WRITE, HANDLE,
};
use windows::Win32::Storage::FileSystem::{
    CreateFileW, FILE_ATTRIBUTE_NORMAL, FILE_FLAGS_AND_ATTRIBUTES, FILE_SHARE_NONE, OPEN_ALWAYS,
};
use windows::Win32::System::Threading::{GetActiveProcessorCount, ALL_PROCESSOR_GROUPS};

use crate::adaptive_power_types::{
    parse_process_snapshot, AdaptivePowerRuntimeStatus, EppApproval, PerformanceSample,
    RawProcessRow, SavedEppState,
};
use crate::atomic_file::write_text_atomic;
use crate::cancel::{CancellationToken, WaitOutcome};
use crate::native::{NativeCore, MIN_ABI};
use crate::paths;
use crate::time::{qpc_frequency, qpc_now, DotNetDateTime, TICKS_PER_SECOND};

const REFERENCE_EPP: i32 = 20;
const CANDIDATE_EPP: i32 = 12;
const SAMPLES_PER_WINDOW: usize = 6;
const MAX_INVALID_SAMPLES: u8 = 10;
/// Kolik dočasných výkyvů práce snesí rozjetý pokus, než ho zahodíme.
const MAX_GATE_BLIPS: u8 = 6;
const MAX_REASON_TEXT: usize = 1024 * 1024;
const MAX_SNAPSHOT_BYTES: usize = 4 * 1024 * 1024;
const MAX_STORE_BYTES: u64 = 1024 * 1024;
const EVIDENCE_UNAVAILABLE: &str = "NativeCore performance evidence unavailable";
const ACCUMULATOR_UNAVAILABLE: &str = "NativeCore process accumulator unavailable";

type SampleCpu = unsafe extern "C" fn(u8, u64, u64, u64, u64) -> f64;
type ProcessCpu = unsafe extern "C" fn(i64, i64, i32) -> f64;
type SampleCoverage = unsafe extern "C" fn(u8, u8, u8, u8, u8, f64, f64) -> i32;
type SampleCpuComparable = unsafe extern "C" fn(u8, i64, i64, u64, u64, u64, u64) -> i32;
type UsedMemory = unsafe extern "C" fn(u64, u64, *mut f64) -> i32;
type SampleTemperature = unsafe extern "C" fn(i64, i64, u8, f64, *mut f64) -> i32;
type ReasonText = unsafe extern "C" fn(u32, i32, *mut u16, u32, *mut u32) -> i32;
type FixedWork = unsafe extern "C" fn(*mut u32) -> i32;
type ReadPhysicalMemory = unsafe extern "C" fn(*mut u64, *mut u64) -> i32;
type ReadSystemTimes = unsafe extern "C" fn(*mut u64, *mut u64, *mut u64) -> i32;
type ReadForeground = unsafe extern "C" fn(*mut isize, *mut u32) -> i32;
type ReadSystemIdentity = unsafe extern "C" fn(*mut u8, u32) -> i32;
type HistoryCreate = unsafe extern "C" fn() -> isize;
type HistoryDestroy = unsafe extern "C" fn(isize);
type HistorySnapshot = unsafe extern "C" fn(isize, *mut u8, usize, *mut u64) -> isize;
type HistoryCommit = unsafe extern "C" fn(isize, u64, *const u8, u32, u32) -> i32;
type OpaqueCreate = unsafe extern "C" fn() -> *mut c_void;
type OpaqueDestroy = unsafe extern "C" fn(*mut c_void);
type AccumulatorReset = unsafe extern "C" fn(*mut c_void) -> i32;
type AccumulatorAdd = unsafe extern "C" fn(*mut c_void, i32, *const u16, u32, f64, u8) -> i32;
type AccumulatorTotal = unsafe extern "C" fn(*mut c_void, *mut f64) -> i32;
type CandidateQuery = unsafe extern "C" fn(u32, *const u16, u32, *const u16, u32) -> i32;
type DeniedBegin = unsafe extern "C" fn(*mut c_void, i64) -> i32;
type DeniedProbe = unsafe extern "C" fn(*mut c_void, i32, i32) -> i32;
type DeniedConfirm = unsafe extern "C" fn(*mut c_void, i32, *const u16, u32) -> i32;
type PerformanceSampleBlocker = unsafe extern "C" fn(*const PerformanceSample) -> i32;
type PerformanceWindowBlocker = unsafe extern "C" fn(*const PerformanceSample, u32) -> i32;
type PerformanceWindowMedian =
    unsafe extern "C" fn(*const PerformanceSample, u32, u32, *mut f64) -> i32;
type PerformanceCompare = unsafe extern "C" fn(
    *const PerformanceSample,
    u32,
    *const PerformanceSample,
    u32,
    *const PerformanceSample,
    u32,
    *mut f64,
) -> i32;
type EppPreflight =
    unsafe extern "C" fn(*const PerformanceSample, u8, *const PerformanceSample, u8, u8) -> i32;
type EppOpportunityTiming = unsafe extern "C" fn(u32, i64, i64, i64, u8, u8, u8, u8) -> i32;
type EppPreflightDeadline = unsafe extern "C" fn(i64, i64, i64) -> i64;
type EppPreflightDelay = unsafe extern "C" fn(u8, f64, *const u16, i32) -> i32;
type EppOpportunity = unsafe extern "C" fn(u32, u32, f64, f64) -> i32;
type EppEvidence = unsafe extern "C" fn(u32, *const u16, i32) -> i32;
type EppTiming = unsafe extern "C" fn(u32, i64, i64, i64) -> i32;
type EppActivate = unsafe extern "C" fn(u8, u8, u8) -> i32;
type EppThermal = unsafe extern "C" fn(f64, f64, f64) -> i32;
type EppTime = unsafe extern "C" fn(u32, i64, i64, *const u16, i32) -> i32;
type EppEarlyAbort = unsafe extern "C" fn(*const u16, i32, i32, i32, i32, *const u16, i32) -> i32;
type EppApprovalCheck = unsafe extern "C" fn(*const EppApproval) -> i32;
type EppIdentity = unsafe extern "C" fn(*const u16, i32, *const u16, i32, *const u16, i32) -> i32;
type EppForegroundComparable = unsafe extern "C" fn(i64, i32, i64, i32, u8, *const u16, f64) -> i32;
type EppWindowCanRetry = unsafe extern "C" fn(*const u16, i32, i32) -> i32;

#[derive(Clone, Copy)]
struct Functions {
    sample_cpu: SampleCpu,
    process_cpu: ProcessCpu,
    sample_coverage: SampleCoverage,
    sample_cpu_comparable: SampleCpuComparable,
    used_memory: UsedMemory,
    sample_temperature: SampleTemperature,
    reason_text: ReasonText,
    fixed_work: FixedWork,
    read_physical_memory: ReadPhysicalMemory,
    read_system_times: ReadSystemTimes,
    read_foreground: ReadForeground,
    read_system_identity: ReadSystemIdentity,
    history_create: HistoryCreate,
    history_destroy: HistoryDestroy,
    history_snapshot: HistorySnapshot,
    history_commit: HistoryCommit,
    accumulator_create: OpaqueCreate,
    accumulator_destroy: OpaqueDestroy,
    accumulator_reset: AccumulatorReset,
    accumulator_add: AccumulatorAdd,
    accumulator_total: AccumulatorTotal,
    candidate_query: CandidateQuery,
    denied_create: OpaqueCreate,
    denied_destroy: OpaqueDestroy,
    denied_begin: DeniedBegin,
    denied_probe: DeniedProbe,
    denied_confirm: DeniedConfirm,
    performance_sample_blocker: PerformanceSampleBlocker,
    performance_window_blocker: PerformanceWindowBlocker,
    performance_window_median: PerformanceWindowMedian,
    performance_compare: PerformanceCompare,
    epp_preflight: EppPreflight,
    epp_opportunity_timing: EppOpportunityTiming,
    epp_preflight_deadline: EppPreflightDeadline,
    epp_preflight_delay: EppPreflightDelay,
    epp_opportunity: EppOpportunity,
    epp_evidence: EppEvidence,
    epp_timing: EppTiming,
    epp_activate: EppActivate,
    epp_thermal: EppThermal,
    epp_time: EppTime,
    epp_early_abort: EppEarlyAbort,
    epp_approval: EppApprovalCheck,
    epp_identity: EppIdentity,
    epp_foreground_comparable: EppForegroundComparable,
    epp_window_can_retry: EppWindowCanRetry,
}

impl Functions {
    fn load(core: &NativeCore) -> io::Result<Self> {
        if core.version() < MIN_ABI {
            return Err(io::Error::new(
                io::ErrorKind::Unsupported,
                "NativeCore nepodporuje minimální EPP ABI",
            ));
        }
        macro_rules! export {
            ($kind:ty, $name:literal) => {
                core.export::<$kind>($name)?
            };
        }
        Ok(Self {
            sample_cpu: export!(SampleCpu, "ai_sample_cpu"),
            process_cpu: export!(ProcessCpu, "ai_process_cpu"),
            sample_coverage: export!(SampleCoverage, "ai_sample_coverage"),
            sample_cpu_comparable: export!(SampleCpuComparable, "ai_sample_cpu_comparable"),
            used_memory: export!(UsedMemory, "ai_sample_used_memory_mb"),
            sample_temperature: export!(SampleTemperature, "ai_sample_temperature"),
            reason_text: export!(ReasonText, "ai_reason_text"),
            fixed_work: export!(FixedWork, "ai_fixed_work"),
            read_physical_memory: export!(ReadPhysicalMemory, "try_read_physical_memory"),
            read_system_times: export!(ReadSystemTimes, "try_read_system_times"),
            read_foreground: export!(ReadForeground, "try_read_foreground_window_identity"),
            read_system_identity: export!(ReadSystemIdentity, "get_system_identity_utf8"),
            history_create: export!(HistoryCreate, "process_cpu_history_create"),
            history_destroy: export!(HistoryDestroy, "process_cpu_history_destroy"),
            history_snapshot: export!(HistorySnapshot, "get_process_cpu_history_snapshot_utf8"),
            history_commit: export!(HistoryCommit, "process_cpu_history_commit"),
            accumulator_create: export!(OpaqueCreate, "ai_accumulator_create"),
            accumulator_destroy: export!(OpaqueDestroy, "ai_accumulator_destroy"),
            accumulator_reset: export!(AccumulatorReset, "ai_accumulator_reset"),
            accumulator_add: export!(AccumulatorAdd, "ai_accumulator_add"),
            accumulator_total: export!(AccumulatorTotal, "ai_accumulator_total"),
            candidate_query: export!(CandidateQuery, "ai_candidate_query"),
            denied_create: export!(OpaqueCreate, "ai_cpu_denied_create"),
            denied_destroy: export!(OpaqueDestroy, "ai_cpu_denied_destroy"),
            denied_begin: export!(DeniedBegin, "ai_cpu_denied_begin_cycle"),
            denied_probe: export!(DeniedProbe, "ai_cpu_denied_probe_skip"),
            denied_confirm: export!(DeniedConfirm, "ai_cpu_denied_confirm_skip"),
            performance_sample_blocker: export!(
                PerformanceSampleBlocker,
                "ai_performance_sample_blocker"
            ),
            performance_window_blocker: export!(
                PerformanceWindowBlocker,
                "ai_performance_window_blocker"
            ),
            performance_window_median: export!(
                PerformanceWindowMedian,
                "ai_performance_window_median"
            ),
            performance_compare: export!(PerformanceCompare, "ai_performance_compare"),
            epp_preflight: export!(EppPreflight, "ai_epp_preflight"),
            epp_opportunity_timing: export!(EppOpportunityTiming, "ai_epp_opportunity_timing"),
            epp_preflight_deadline: export!(EppPreflightDeadline, "ai_epp_preflight_deadline"),
            epp_preflight_delay: export!(EppPreflightDelay, "ai_epp_preflight_delay"),
            epp_opportunity: export!(EppOpportunity, "ai_epp_opportunity"),
            epp_evidence: export!(EppEvidence, "ai_epp_evidence"),
            epp_timing: export!(EppTiming, "ai_epp_timing"),
            epp_activate: export!(EppActivate, "ai_epp_activate"),
            epp_thermal: export!(EppThermal, "ai_epp_thermal"),
            epp_time: export!(EppTime, "ai_epp_time"),
            epp_early_abort: export!(EppEarlyAbort, "ai_epp_early_abort"),
            epp_approval: export!(EppApprovalCheck, "ai_epp_approval"),
            epp_identity: export!(EppIdentity, "ai_epp_identity"),
            epp_foreground_comparable: export!(
                EppForegroundComparable,
                "ai_epp_foreground_is_comparable"
            ),
            epp_window_can_retry: export!(EppWindowCanRetry, "ai_epp_window_can_retry"),
        })
    }

    fn read_system_times(&self) -> io::Result<(u64, u64, u64)> {
        let mut idle = 0_u64;
        let mut kernel = 0_u64;
        let mut user = 0_u64;
        // SAFETY: Všechny tři výstupní ukazatele směřují na platné lokální u64.
        let result = unsafe { (self.read_system_times)(&mut idle, &mut kernel, &mut user) };
        if result == 1 {
            Ok((idle, kernel, user))
        } else {
            Err(io::Error::other("NativeCore nečetl systémové CPU čítače"))
        }
    }

    fn read_physical_memory(&self) -> io::Result<(u64, u64)> {
        let mut total = 0_u64;
        let mut available = 0_u64;
        // SAFETY: Oba výstupní ukazatele směřují na platné lokální u64.
        let result = unsafe { (self.read_physical_memory)(&mut total, &mut available) };
        if result == 1 {
            Ok((total, available))
        } else {
            Err(io::Error::other("NativeCore nečetl fyzickou paměť"))
        }
    }

    fn read_foreground(&self) -> io::Result<Option<(i64, i32)>> {
        let mut window = 0_isize;
        let mut process_id = 0_u32;
        // SAFETY: Oba výstupní ukazatele směřují na platné lokální hodnoty.
        let result = unsafe { (self.read_foreground)(&mut window, &mut process_id) };
        match result {
            0 => Ok(None),
            1 => {
                let pid = i32::try_from(process_id)
                    .map_err(|_| io::Error::other("Přetékající foreground PID"))?;
                Ok(Some((window as i64, pid)))
            }
            _ => Err(io::Error::other("Neplatné foreground identity")),
        }
    }

    fn cpu_percent(
        &self,
        warmed: bool,
        idle: u64,
        previous_idle: u64,
        total: u64,
        previous_total: u64,
    ) -> f64 {
        // SAFETY: Čistá numerická politika nepřebírá ukazatele.
        unsafe { (self.sample_cpu)(u8::from(warmed), idle, previous_idle, total, previous_total) }
    }

    fn process_cpu(&self, delta_ticks: i64, elapsed_ticks: i64, processors: i32) -> f64 {
        // SAFETY: Čistá numerická politika nepřebírá ukazatele.
        unsafe { (self.process_cpu)(delta_ticks, elapsed_ticks, processors) }
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "Argumenty odpovídají NativeCore sample ABI."
    )]
    fn cpu_comparable(
        &self,
        previous_readable: bool,
        previous_ticks: i64,
        now_ticks: i64,
        previous_total: u64,
        total: u64,
        previous_idle: u64,
        idle: u64,
    ) -> io::Result<bool> {
        // SAFETY: Čistá politika přijímá pouze hodnoty a žádné ukazatele.
        let result = unsafe {
            (self.sample_cpu_comparable)(
                u8::from(previous_readable),
                previous_ticks,
                now_ticks,
                previous_total,
                total,
                previous_idle,
                idle,
            )
        };
        match result {
            0 => Ok(false),
            1 => Ok(true),
            _ => Err(io::Error::other("Neplatné CPU comparability verdikt")),
        }
    }

    fn used_memory_mb(&self, total: u64, available: u64) -> io::Result<Option<f64>> {
        let mut value = f64::NAN;
        // SAFETY: Výstupní ukazatel směřuje na platnou lokální f64.
        let result = unsafe { (self.used_memory)(total, available, &mut value) };
        match result {
            0 => Ok(None),
            1 => Ok(Some(value)),
            _ => Err(io::Error::other("Neplatné used-memory verdikt")),
        }
    }

    fn fresh_temperature(
        &self,
        now_ticks: i64,
        updated_ticks: i64,
        temperature: Option<f64>,
    ) -> io::Result<Option<f64>> {
        let mut value = f64::NAN;
        // SAFETY: Výstupní ukazatel směřuje na platnou lokální f64.
        let result = unsafe {
            (self.sample_temperature)(
                now_ticks,
                updated_ticks,
                u8::from(temperature.is_some()),
                temperature.unwrap_or(f64::NAN),
                &mut value,
            )
        };
        match result {
            0 => Ok(None),
            1 => Ok(Some(value)),
            _ => Err(io::Error::other("Neplatné temperature freshness verdikt")),
        }
    }

    fn reason_text(&self, table: u32, code: i32) -> io::Result<String> {
        let mut length = 0_u32;
        // SAFETY: length ukazuje na platný výstup; null output s nulovou kapacitou je size query.
        let result =
            unsafe { (self.reason_text)(table, code, std::ptr::null_mut(), 0, &mut length) };
        if result != 1 || length as usize > MAX_REASON_TEXT {
            return Err(io::Error::other("NativeCore nevrátil platný reason text"));
        }
        if length == 0 {
            return Ok(String::new());
        }
        let mut output = vec![0_u16; length as usize];
        let mut written = 0_u32;
        // SAFETY: output obsahuje length writable u16 slotů a written je platný výstup.
        let result =
            unsafe { (self.reason_text)(table, code, output.as_mut_ptr(), length, &mut written) };
        if result != 1 || written != length {
            return Err(io::Error::other("NativeCore nezkopíroval reason text"));
        }
        String::from_utf16(&output).map_err(|_| io::Error::other("Reason text není validní UTF-16"))
    }

    fn performance_reason(&self, code: i32) -> String {
        self.reason_text(1, code)
            .ok()
            .filter(|text| !text.is_empty())
            .unwrap_or_else(|| EVIDENCE_UNAVAILABLE.to_owned())
    }

    fn coverage_reason(&self, code: i32) -> String {
        self.reason_text(2, code)
            .ok()
            .filter(|text| !text.is_empty())
            .unwrap_or_else(|| ACCUMULATOR_UNAVAILABLE.to_owned())
    }

    fn run_fixed_work(&self) -> io::Result<()> {
        let mut output = 0_u32;
        // SAFETY: Výstupní ukazatel směřuje na platnou lokální u32.
        let result = unsafe { (self.fixed_work)(&mut output) };
        if result == 1 {
            Ok(())
        } else {
            Err(io::Error::other(
                "NativeCore fixed-work měření není dostupné",
            ))
        }
    }

    fn sample_blocker(&self, sample: &PerformanceSample) -> io::Result<i32> {
        // SAFETY: sample je platná repr(C) struktura po celou dobu volání.
        let result = unsafe { (self.performance_sample_blocker)(sample) };
        if (0..=6).contains(&result) {
            Ok(result)
        } else {
            Err(io::Error::other("Neplatný sample blocker"))
        }
    }

    fn window_blocker(&self, samples: &[PerformanceSample]) -> io::Result<i32> {
        // SAFETY: samples je platné pole PerformanceSample o délce count.
        let result =
            unsafe { (self.performance_window_blocker)(samples.as_ptr(), samples.len() as u32) };
        if result == 0 || (10..=14).contains(&result) {
            Ok(result)
        } else {
            Err(io::Error::other("Neplatný window blocker"))
        }
    }

    fn window_median(&self, samples: &[PerformanceSample], metric: u32) -> io::Result<f64> {
        let mut value = f64::NAN;
        // SAFETY: samples i výstupní median žijí po celou dobu volání.
        let result = unsafe {
            (self.performance_window_median)(
                samples.as_ptr(),
                samples.len() as u32,
                metric,
                &mut value,
            )
        };
        if result == 1 && value.is_finite() {
            Ok(value)
        } else {
            Err(io::Error::other("Neplatný window median"))
        }
    }

    fn compare(
        &self,
        baseline: &[PerformanceSample],
        candidate: &[PerformanceSample],
        reference: &[PerformanceSample],
    ) -> io::Result<(i32, f64)> {
        let mut improvement = 0.0_f64;
        // SAFETY: Všechna pole a výstupní improvement žijí po celou dobu volání.
        let result = unsafe {
            (self.performance_compare)(
                baseline.as_ptr(),
                baseline.len() as u32,
                candidate.as_ptr(),
                candidate.len() as u32,
                reference.as_ptr(),
                reference.len() as u32,
                &mut improvement,
            )
        };
        let valid = result == 0 || (10..=16).contains(&result) || (21..=30).contains(&result);
        if !valid || (result == 0 && !improvement.is_finite()) {
            return Err(io::Error::other("Neplatný A/B/A compare verdikt"));
        }
        Ok((result, if result == 0 { improvement } else { 0.0 }))
    }

    fn comparable_preflight(
        &self,
        first: &PerformanceSample,
        second: &PerformanceSample,
    ) -> io::Result<bool> {
        // SAFETY: Obě vzorková struktura a jejich UTF-16 buffer žijí po celé volání.
        let result = unsafe { (self.epp_preflight)(first, 1, second, 1, 1) };
        match result {
            0 => Ok(false),
            1 => Ok(true),
            _ => Err(io::Error::other("Neplatný preflight verdikt")),
        }
    }

    fn preflight_gap_valid(&self, first: i64, now: i64, frequency: i64) -> bool {
        // SAFETY: Čistá monotonic politika nepřebírá ukazatele.
        unsafe { (self.epp_opportunity_timing)(0, first, now, frequency, 1, 1, 0, 0) == 1 }
    }

    fn preflight_due(&self, deadline: i64, now: i64) -> bool {
        // SAFETY: Čistá monotonic politika nepřebírá ukazatele.
        unsafe { (self.epp_opportunity_timing)(1, deadline, now, 0, 1, 1, 0, 0) == 1 }
    }

    fn preflight_deadline(&self, current: i64, frequency: i64, seconds: i64) -> i64 {
        // SAFETY: Čistá monotonic politika nepřebírá ukazatele.
        unsafe {
            (self.epp_preflight_deadline)(
                current,
                frequency,
                seconds.saturating_mul(TICKS_PER_SECOND),
            )
        }
    }

    fn preflight_retry_delay(&self, sample: &Sample) -> io::Result<i64> {
        let text = utf16(&sample.reason);
        // SAFETY: text žije po celé volání a délka nezahrnuje terminátor.
        let result = unsafe {
            (self.epp_preflight_delay)(
                u8::from(sample.valid),
                sample.cpu,
                text.as_ptr(),
                text_length(&text),
            )
        };
        match result {
            5 => Ok(5),
            60 => Ok(60),
            _ => Err(io::Error::other("Neplatný preflight retry delay")),
        }
    }

    fn opportunity(&self, flags: u32, cpu: f64, temperature: Option<f64>) -> i32 {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        unsafe { (self.epp_opportunity)(0, flags, cpu, temperature.unwrap_or(0.0)) }
    }

    fn opportunity_gate(&self, flags: u32, cpu: f64, temperature: Option<f64>) -> i32 {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        unsafe { (self.epp_opportunity)(1, flags, cpu, temperature.unwrap_or(0.0)) }
    }

    fn evidence(&self, query: u32, value: &str) -> i32 {
        let text = utf16(value);
        // SAFETY: text žije po celé volání a délka nezahrnuje terminátor.
        unsafe { (self.epp_evidence)(query, text.as_ptr(), text_length(&text)) }
    }

    fn trial_timeout(&self, started: i64, now: i64, frequency: i64) -> bool {
        // SAFETY: Čistá monotonic politika nepřebírá ukazatele.
        unsafe { (self.epp_timing)(0, started, now, frequency) == 1 }
    }

    fn sample_due(&self, previous: i64, now: i64, frequency: i64) -> i32 {
        // SAFETY: Čistá monotonic politika nepřebírá ukazatele.
        unsafe { (self.epp_timing)(1, previous, now, frequency) }
    }

    fn activate(&self, statistical: bool, thermal: bool, persisted: bool) -> bool {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        unsafe {
            (self.epp_activate)(
                u8::from(statistical),
                u8::from(thermal),
                u8::from(persisted),
            ) == 1
        }
    }

    fn thermal_guard(&self, baseline: f64, candidate: f64, reference: f64) -> bool {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        unsafe { (self.epp_thermal)(baseline, candidate, reference) == 1 }
    }

    fn cooldown_active(&self, checked: i64, now: i64, evidence: &str) -> io::Result<bool> {
        let text = utf16(evidence);
        // SAFETY: text žije po celé volání a délka nezahrnuje terminátor.
        let result = unsafe { (self.epp_time)(1, checked, now, text.as_ptr(), text_length(&text)) };
        match result {
            0 => Ok(false),
            1 => Ok(true),
            _ => Err(io::Error::other("Neplatný EPP cooldown verdikt")),
        }
    }

    fn early_abort(
        &self,
        phase: &str,
        baseline: usize,
        candidate: usize,
        reference: usize,
        reason: &str,
    ) -> bool {
        let phase = utf16(phase);
        let reason = utf16(reason);
        // SAFETY: Oba UTF-16 buffer žijí po celé volání; délky jsou jejich skutečné délky.
        unsafe {
            (self.epp_early_abort)(
                phase.as_ptr(),
                text_length(&phase),
                baseline as i32,
                candidate as i32,
                reference as i32,
                reason.as_ptr(),
                text_length(&reason),
            ) == 1
        }
    }

    fn approval_prerequisites(
        &self,
        state: &SavedEppState,
        plan: &str,
        build: i32,
        now: i64,
    ) -> io::Result<bool> {
        let saved_plan = utf16(&state.plan);
        let current_plan = utf16(plan);
        let cpu = utf16(&state.cpu_identity);
        let value = EppApproval {
            plan: saved_plan.as_ptr(),
            current_plan: current_plan.as_ptr(),
            cpu: cpu.as_ptr(),
            plan_len: text_length(&saved_plan),
            current_plan_len: text_length(&current_plan),
            cpu_len: text_length(&cpu),
            epp: state.epp,
            build: state.windows_build,
            current_build: build,
            checked: state.checked_utc.ticks(),
            now,
        };
        // SAFETY: value i všechny tři UTF-16 buffer žijí po celé dobu volání.
        let result = unsafe { (self.epp_approval)(&value) };
        match result {
            0 => Ok(false),
            1 => Ok(true),
            _ => Err(io::Error::other("Neplatný EPP approval verdikt")),
        }
    }

    fn identity_verified(&self, state: &SavedEppState, current: &str) -> io::Result<bool> {
        let cpu = utf16(&state.cpu_identity);
        let current = utf16(current);
        let evidence = utf16(&state.evidence);
        // SAFETY: Všechny tři UTF-16 buffer žijí po celou dobu volání.
        let result = unsafe {
            (self.epp_identity)(
                cpu.as_ptr(),
                text_length(&cpu),
                current.as_ptr(),
                text_length(&current),
                evidence.as_ptr(),
                text_length(&evidence),
            )
        };
        match result {
            0 => Ok(false),
            1 => Ok(true),
            _ => Err(io::Error::other("Neplatný EPP identity verdikt")),
        }
    }

    fn foreground_comparable(
        &self,
        before: (i64, i32),
        after: (i64, i32),
        found: bool,
        name: &str,
        cpu: f64,
    ) -> io::Result<bool> {
        let name = utf16(name);
        // SAFETY: name žije po celé volání; HWND jsou hodnotové handly.
        let result = unsafe {
            (self.epp_foreground_comparable)(
                before.0,
                before.1,
                after.0,
                after.1,
                u8::from(found),
                name.as_ptr(),
                cpu,
            )
        };
        match result {
            0 => Ok(false),
            1 => Ok(true),
            _ => Err(io::Error::other(
                "Neplatný foreground comparability verdikt",
            )),
        }
    }

    fn window_can_retry(
        &self,
        blocker: &str,
        phase_retries: u8,
        trial_retries: u8,
    ) -> io::Result<bool> {
        let blocker: Vec<u16> = blocker.encode_utf16().chain(Some(0)).collect();
        // SAFETY: blocker je NUL-ukončený UTF-16 buffer a žije po celé volání.
        let result = unsafe {
            (self.epp_window_can_retry)(
                blocker.as_ptr(),
                i32::from(phase_retries),
                i32::from(trial_retries),
            )
        };
        match result {
            0 => Ok(false),
            1 => Ok(true),
            _ => Err(io::Error::other("Neplatný window retry verdikt")),
        }
    }
}

#[derive(Clone, Debug)]
struct SystemIdentity {
    cpu_name: String,
    windows_build: i32,
}

impl SystemIdentity {
    fn read(functions: &Functions) -> io::Result<Self> {
        // SAFETY: Null output s nulovou kapacitou je definovaný size query.
        let required = unsafe { (functions.read_system_identity)(std::ptr::null_mut(), 0) };
        if required >= 0 || required == i32::MIN || required < -64 * 1024 {
            return Err(io::Error::other(
                "NativeCore nevrátil velikost system identity",
            ));
        }
        let capacity = required.unsigned_abs();
        if capacity > MAX_SNAPSHOT_BYTES as u32 {
            return Err(io::Error::other("System identity překračuje limit"));
        }
        let capacity = capacity as usize;
        let mut buffer = vec![0_u8; capacity];
        // SAFETY: buffer obsahuje capacity writable bajtů po celou dobu volání.
        let written =
            unsafe { (functions.read_system_identity)(buffer.as_mut_ptr(), capacity as u32) };
        if written < 0 || written as usize >= capacity {
            return Err(io::Error::other("NativeCore nezkopíroval system identity"));
        }
        let text = std::str::from_utf8(&buffer[..written as usize])
            .map_err(|_| io::Error::other("System identity není UTF-8"))?;
        let fields: Vec<&str> = text.split('\t').collect();
        if fields.len() != 5
            || fields
                .iter()
                .any(|field| field.trim().is_empty() || field.contains(['\r', '\n', '\0']))
        {
            return Err(io::Error::other("System identity má neplatná pole"));
        }
        let windows_build = fields[1]
            .parse::<i32>()
            .map_err(|_| io::Error::other("Neplatný Windows build"))?;
        if windows_build <= 0 {
            return Err(io::Error::other("Neplatný Windows build"));
        }
        Ok(Self {
            cpu_name: fields[4].to_owned(),
            windows_build,
        })
    }

    fn cpu_identity(&self, processors: i32) -> String {
        format!("{}|{processors}", self.cpu_name.trim().to_uppercase())
    }
}

fn logical_processor_count() -> io::Result<i32> {
    // SAFETY: ALL_PROCESSOR_GROUPS je definovaná skupina; API nepřebírá ukazatele.
    let count = unsafe { GetActiveProcessorCount(ALL_PROCESSOR_GROUPS) };
    if count == 0 {
        return Err(io::Error::other("Windows nevrátil žádný aktivní procesor"));
    }
    i32::try_from(count).map_err(|_| io::Error::other("Přetékající počet procesorů"))
}

fn utf16(value: &str) -> Vec<u16> {
    value.encode_utf16().collect()
}

fn text_length(value: &[u16]) -> i32 {
    i32::try_from(value.len()).unwrap_or(i32::MAX)
}

fn invalid_data(message: &str) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, message)
}

fn read_utf8_snapshot(mut invoke: impl FnMut(*mut u8, usize) -> isize) -> io::Result<String> {
    let mut capacity = 64 * 1024_usize;
    let mut buffer = vec![0_u8; capacity];
    let written = invoke(buffer.as_mut_ptr(), capacity);
    if written >= 0 {
        let written = written as usize;
        if written > capacity {
            return Err(invalid_data("NativeCore snapshot překračuje buffer"));
        }
        return String::from_utf8(buffer[..written].to_vec())
            .map_err(|_| invalid_data("NativeCore snapshot není UTF-8"));
    }
    let required = invoke(std::ptr::null_mut(), 0);
    if required >= 0 || required == -1 {
        return Err(io::Error::other("NativeCore snapshot není dostupná"));
    }
    capacity = required.unsigned_abs();
    if capacity == 0 {
        return Ok(String::new());
    }
    if capacity > MAX_SNAPSHOT_BYTES {
        return Err(invalid_data("NativeCore snapshot překračuje limit"));
    }
    buffer.resize(capacity, 0);
    let written = invoke(buffer.as_mut_ptr(), capacity);
    if written < 0 || written as usize > capacity {
        return Err(invalid_data("NativeCore snapshot nevrátila platná data"));
    }
    String::from_utf8(buffer[..written as usize].to_vec())
        .map_err(|_| invalid_data("NativeCore snapshot není UTF-8"))
}

struct ProcessHistory {
    handle: isize,
    functions: Functions,
}

impl ProcessHistory {
    fn new(functions: Functions) -> io::Result<Self> {
        // SAFETY: Export vytváří vlastněný native handle bez argumentů.
        let handle = unsafe { (functions.history_create)() };
        if handle <= 0 {
            return Err(io::Error::other(
                "NativeCore nevytvořil process CPU historii",
            ));
        }
        Ok(Self { handle, functions })
    }

    fn snapshot(&mut self) -> io::Result<(Vec<RawProcessRow>, u64)> {
        let mut preparation_id = 0_u64;
        let handle = self.handle;
        let snapshot = self.functions.history_snapshot;
        let text = read_utf8_snapshot(|buffer, capacity| {
            // SAFETY: handle vlastní tato instance; buffer a preparation ID žijí po celé volání.
            unsafe { snapshot(handle, buffer, capacity, &mut preparation_id) }
        })?;
        if preparation_id == 0 {
            return Err(io::Error::other("Process CPU snapshot nemá preparation ID"));
        }
        Ok((parse_process_snapshot(&text)?, preparation_id))
    }

    fn commit(&mut self, preparation_id: u64, retained: &[u8], row_count: usize) -> io::Result<()> {
        if preparation_id == 0
            || retained.len() != row_count.div_ceil(8)
            || row_count > u32::MAX as usize
        {
            return Err(invalid_data("Neplatný process CPU commit"));
        }
        // SAFETY: handle vlastní tato instance; retained je platný buffer přesné délky.
        let result = unsafe {
            (self.functions.history_commit)(
                self.handle,
                preparation_id,
                retained.as_ptr(),
                retained.len() as u32,
                row_count as u32,
            )
        };
        if result == 1 {
            Ok(())
        } else {
            Err(io::Error::other("NativeCore odmítl process CPU commit"))
        }
    }
}

impl Drop for ProcessHistory {
    fn drop(&mut self) {
        // SAFETY: Handle vlastní tato instance a je uvolněn právě jednou.
        unsafe { (self.functions.history_destroy)(self.handle) };
    }
}

struct Accumulator {
    handle: isize,
    functions: Functions,
}

impl Accumulator {
    fn new(functions: Functions) -> io::Result<Self> {
        // SAFETY: Export vytváří vlastněný native handle bez argumentů.
        let handle = unsafe { (functions.accumulator_create)() };
        if handle.is_null() {
            return Err(io::Error::other(
                "NativeCore nevytvořil process accumulator",
            ));
        }
        Ok(Self {
            handle: handle as isize,
            functions,
        })
    }

    fn pointer(&self) -> *mut c_void {
        self.handle as *mut c_void
    }

    fn reset(&mut self) -> io::Result<()> {
        // SAFETY: Handle vlastní tato instance.
        let result = unsafe { (self.functions.accumulator_reset)(self.pointer()) };
        if result == 1 {
            Ok(())
        } else {
            Err(io::Error::other("NativeCore odmítl reset accumulatoru"))
        }
    }

    fn add(&mut self, pid: i32, name: &str, cpu: f64, observed: bool) -> io::Result<()> {
        let name = utf16(name);
        // SAFETY: Handle vlastní tato instance a name žije po celé dobu volání.
        let result = unsafe {
            (self.functions.accumulator_add)(
                self.pointer(),
                pid,
                name.as_ptr(),
                name.len() as u32,
                cpu,
                u8::from(observed),
            )
        };
        if result == 1 {
            Ok(())
        } else {
            Err(io::Error::other(
                "NativeCore odmítl process accumulator záznam",
            ))
        }
    }

    fn total(&mut self) -> io::Result<f64> {
        let mut total = f64::NAN;
        // SAFETY: Handle vlastní tato instance a total ukazuje na platnou lokální f64.
        let result = unsafe { (self.functions.accumulator_total)(self.pointer(), &mut total) };
        if result == 1 {
            Ok(total)
        } else {
            Err(io::Error::other("NativeCore nevrátil accumulator total"))
        }
    }
}

impl Drop for Accumulator {
    fn drop(&mut self) {
        // SAFETY: Handle vlastní tato instance a je uvolněn právě jednou.
        unsafe { (self.functions.accumulator_destroy)(self.pointer()) };
    }
}

struct DeniedCpuCache {
    handle: isize,
    functions: Functions,
}

impl DeniedCpuCache {
    fn new(functions: Functions) -> io::Result<Self> {
        // SAFETY: Export vytváří vlastněný native handle bez argumentů.
        let handle = unsafe { (functions.denied_create)() };
        if handle.is_null() {
            return Err(io::Error::other("NativeCore nevytvořil denied CPU cache"));
        }
        Ok(Self {
            handle: handle as isize,
            functions,
        })
    }

    fn pointer(&self) -> *mut c_void {
        self.handle as *mut c_void
    }

    fn begin_cycle(&mut self, now_ticks: i64) -> io::Result<()> {
        // SAFETY: Handle vlastní tato instance.
        let result = unsafe { (self.functions.denied_begin)(self.pointer(), now_ticks) };
        if result == 1 {
            Ok(())
        } else {
            Err(io::Error::other("NativeCore odmítl denied CPU cycle"))
        }
    }

    fn should_skip(&mut self, pid: i32, name: &str, foreground_pid: i32) -> io::Result<bool> {
        // SAFETY: Handle vlastní tato instance.
        let state = unsafe { (self.functions.denied_probe)(self.pointer(), pid, foreground_pid) };
        match state {
            0 => Ok(false),
            1 => {
                let name = utf16(name);
                // SAFETY: Handle vlastní tato instance a name žije po celé dobu volání.
                let result = unsafe {
                    (self.functions.denied_confirm)(
                        self.pointer(),
                        pid,
                        name.as_ptr(),
                        name.len() as u32,
                    )
                };
                match result {
                    0 => Ok(false),
                    1 => Ok(true),
                    _ => Err(io::Error::other("Neplatný denied CPU name verdict")),
                }
            }
            _ => Err(io::Error::other("Neplatný denied CPU probe verdict")),
        }
    }
}

impl Drop for DeniedCpuCache {
    fn drop(&mut self) {
        // SAFETY: Handle vlastní tato instance a je uvolněn právě jednou.
        unsafe { (self.functions.denied_destroy)(self.pointer()) };
    }
}

#[derive(Clone, Debug)]
struct Sample {
    ticks: i64,
    cpu: f64,
    memory: f64,
    delay: f64,
    fixed_work: f64,
    foreground: f64,
    temperature: Option<f64>,
    workload: String,
    valid: bool,
    reason: String,
}

impl Sample {
    fn invalid(ticks: i64, cpu: f64, memory: f64, reason: impl Into<String>) -> Self {
        Self {
            ticks,
            cpu,
            memory,
            delay: f64::NAN,
            fixed_work: f64::NAN,
            foreground: f64::NAN,
            temperature: None,
            workload: String::new(),
            valid: false,
            reason: reason.into(),
        }
    }
}

struct FfiSample {
    value: PerformanceSample,
    // Drží UTF-16 buffer živý po celou dobu FFI volání ukazatelem v `value`.
    _workload: Vec<u16>,
}

impl FfiSample {
    fn new(sample: &Sample) -> Self {
        let workload = utf16(&sample.workload);
        let value = PerformanceSample {
            ticks: sample.ticks,
            cpu: sample.cpu,
            memory: sample.memory,
            delay: sample.delay,
            fixed_work: sample.fixed_work,
            foreground: sample.foreground,
            temperature: sample.temperature.unwrap_or(0.0),
            workload: workload.as_ptr(),
            workload_len: workload.len() as u32,
            valid: u8::from(sample.valid),
            temperature_present: u8::from(sample.temperature.is_some()),
        };
        Self {
            value,
            _workload: workload,
        }
    }
}

fn ffi_window(samples: &[Sample]) -> Vec<FfiSample> {
    samples.iter().map(FfiSample::new).collect()
}

fn ffi_values(samples: &[FfiSample]) -> Vec<PerformanceSample> {
    samples.iter().map(|sample| sample.value).collect()
}

struct Probe {
    functions: Functions,
    history: ProcessHistory,
    accumulator: Accumulator,
    denied: DeniedCpuCache,
    processors: i32,
    previous_idle: u64,
    previous_total: u64,
    previous_ticks: i64,
    previous_cpu_readable: bool,
    fixed_work_warmed: bool,
}

impl Probe {
    fn new(functions: Functions, processors: i32) -> io::Result<Self> {
        Ok(Self {
            history: ProcessHistory::new(functions)?,
            accumulator: Accumulator::new(functions)?,
            denied: DeniedCpuCache::new(functions)?,
            functions,
            processors,
            previous_idle: 0,
            previous_total: 0,
            previous_ticks: 0,
            previous_cpu_readable: false,
            fixed_work_warmed: false,
        })
    }

    fn sample(&mut self, cancellation: &CancellationToken) -> SampleOutcome {
        if cancellation.is_cancelled() {
            return SampleOutcome::Cancelled;
        }
        match self.sample_core(cancellation) {
            Ok(sample) => SampleOutcome::Sample(sample),
            Err(error)
                if error.kind() == io::ErrorKind::Interrupted || cancellation.is_cancelled() =>
            {
                SampleOutcome::Cancelled
            }
            Err(_) => SampleOutcome::Failed,
        }
    }

    fn sample_core(&mut self, cancellation: &CancellationToken) -> io::Result<Sample> {
        let now_ticks = DotNetDateTime::utc_now().ticks();
        let times = self.functions.read_system_times();
        let native_cpu_readable = times.is_ok();
        let (idle, kernel, user) = times.unwrap_or((0, 0, 0));
        let total = kernel.saturating_add(user);
        let warmed = native_cpu_readable
            && self.functions.cpu_comparable(
                self.previous_cpu_readable,
                self.previous_ticks,
                now_ticks,
                self.previous_total,
                total,
                self.previous_idle,
                idle,
            )?;
        let elapsed_ticks = now_ticks.saturating_sub(self.previous_ticks);
        let cpu = self.functions.cpu_percent(
            warmed,
            idle,
            self.previous_idle,
            total,
            self.previous_total,
        );
        self.previous_idle = idle;
        self.previous_total = total;
        self.previous_ticks = now_ticks;
        self.previous_cpu_readable = native_cpu_readable;

        let memory_read = self.functions.read_physical_memory();
        let (memory_readable, used_memory) = match memory_read {
            Ok((total, available)) => (
                true,
                self.functions
                    .used_memory_mb(total, available)
                    .unwrap_or(None),
            ),
            Err(_) => (false, None),
        };
        let memory = used_memory.unwrap_or(f64::NAN);
        let memory_valid = used_memory.is_some();
        let foreground_before = self.functions.read_foreground()?.unwrap_or((0, 0));

        let (rows, preparation_id) = match self.history.snapshot() {
            Ok(value) => value,
            Err(_) => {
                return Ok(Sample::invalid(
                    now_ticks,
                    cpu,
                    memory,
                    "NativeCore process CPU snapshot unavailable",
                ));
            }
        };
        let foreground_name = rows
            .iter()
            .find(|row| foreground_before.1 > 0 && row.pid == foreground_before.1)
            .map(|row| row.name.clone())
            .filter(|name| !name.trim().is_empty());
        let foreground_found = foreground_name.is_some();
        let foreground_name = foreground_name.unwrap_or_default();
        let mut retained = vec![0_u8; rows.len().div_ceil(8)];
        let mut foreground_cpu = 0.0_f64;
        let mut accumulator_valid = self.accumulator.reset().is_ok();
        self.denied.begin_cycle(now_ticks)?;

        for (index, row) in rows.iter().enumerate() {
            if cancellation.is_cancelled() {
                return Err(io::Error::new(
                    io::ErrorKind::Interrupted,
                    "EPP sampler canceled",
                ));
            }
            if self
                .denied
                .should_skip(row.pid, &row.name, foreground_before.1)?
            {
                continue;
            }
            if row.status & 2 == 0 {
                continue;
            }
            retained[index / 8] |= 1_u8 << (index % 8);
            let current = (row.cpu_ticks.min(i64::MAX as u64)) as i64;
            if row.previous_cpu_ticks < 0 || current <= row.previous_cpu_ticks {
                continue;
            }
            let process_cpu = self.functions.process_cpu(
                current - row.previous_cpu_ticks,
                elapsed_ticks,
                self.processors,
            );
            if accumulator_valid {
                let name = utf16(&row.name);
                // SAFETY: name je platný UTF-16 buffer po celou dobu čistého query.
                let observed = unsafe {
                    (self.functions.candidate_query)(
                        3,
                        name.as_ptr(),
                        name.len() as u32,
                        std::ptr::null(),
                        0,
                    )
                } == 1;
                if self
                    .accumulator
                    .add(row.pid, &row.name, process_cpu, observed)
                    .is_err()
                {
                    accumulator_valid = false;
                }
            }
            if foreground_found && names_equal(&row.name, &foreground_name) {
                foreground_cpu += process_cpu;
            }
        }

        let accumulator_total = if accumulator_valid {
            self.accumulator.total().ok()
        } else {
            None
        };
        accumulator_valid = accumulator_valid && accumulator_total.is_some();
        if self
            .history
            .commit(preparation_id, &retained, rows.len())
            .is_err()
        {
            return Ok(Sample::invalid(
                now_ticks,
                cpu,
                memory,
                "NativeCore process CPU history commit unavailable",
            ));
        }
        let foreground_after_enumeration = self.functions.read_foreground()?.unwrap_or((0, 0));
        let total_cpu = accumulator_total.unwrap_or(f64::NAN);
        // SAFETY: Čistá coverage politika nepřebírá ukazatele.
        let coverage = unsafe {
            (self.functions.sample_coverage)(
                u8::from(warmed),
                u8::from(native_cpu_readable),
                u8::from(memory_readable),
                u8::from(memory_valid),
                u8::from(accumulator_valid),
                cpu,
                total_cpu,
            )
        };
        if !(0..=4).contains(&coverage) {
            return Err(io::Error::other("Neplatný sample coverage verdict"));
        }
        if coverage != 0 {
            return Ok(Sample::invalid(
                now_ticks,
                cpu,
                memory,
                self.functions.coverage_reason(coverage),
            ));
        }

        let schedule_started = Instant::now();
        match cancellation.wait_or_timeout(Duration::from_millis(20)) {
            WaitOutcome::Cancelled => {
                return Err(io::Error::new(
                    io::ErrorKind::Interrupted,
                    "EPP scheduler probe canceled",
                ));
            }
            WaitOutcome::TimedOut => {}
        }
        let delay = (schedule_started.elapsed().as_secs_f64() * 1000.0 - 20.0).max(0.0);
        let work_started = Instant::now();
        self.functions.run_fixed_work()?;
        let fixed_work = work_started.elapsed().as_secs_f64() * 1000.0;
        let mut valid = true;
        let mut reason = String::new();
        if !self.fixed_work_warmed {
            self.fixed_work_warmed = true;
            valid = false;
            reason = "Fixed-work measurement requires warm-up".to_owned();
        }

        let foreground_after_probe = self.functions.read_foreground()?.unwrap_or((0, 0));
        let foreground_comparable = self.functions.foreground_comparable(
            foreground_before,
            foreground_after_enumeration,
            foreground_found,
            &foreground_name,
            foreground_cpu,
        )? && self.functions.foreground_comparable(
            foreground_before,
            foreground_after_probe,
            foreground_found,
            &foreground_name,
            foreground_cpu,
        )?;
        if !foreground_comparable {
            valid = false;
            reason = "Foreground process/window or CPU evidence changed".to_owned();
        }
        let workload = if foreground_comparable {
            format!("{}:{}", foreground_before.1, foreground_name)
        } else {
            String::new()
        };
        let temperature = read_runtime_temperature()
            .and_then(|status| {
                self.functions
                    .fresh_temperature(now_ticks, status.updated_utc.ticks(), status.temperature_c)
                    .ok()
            })
            .flatten();

        Ok(Sample {
            ticks: now_ticks,
            cpu,
            memory,
            delay,
            fixed_work,
            foreground: if foreground_comparable {
                foreground_cpu
            } else {
                f64::NAN
            },
            temperature,
            workload,
            valid,
            reason,
        })
    }
}

enum SampleOutcome {
    Sample(Sample),
    Cancelled,
    Failed,
}

fn names_equal(left: &str, right: &str) -> bool {
    left.eq_ignore_ascii_case(right)
        || left
            .chars()
            .flat_map(char::to_lowercase)
            .eq(right.chars().flat_map(char::to_lowercase))
}

fn read_runtime_temperature() -> Option<AdaptivePowerRuntimeStatus> {
    let file = File::open(paths::adaptive_power_runtime_path()).ok()?;
    let mut bytes = Vec::new();
    file.take(MAX_STORE_BYTES + 1)
        .read_to_end(&mut bytes)
        .ok()?;
    if bytes.len() as u64 > MAX_STORE_BYTES {
        return None;
    }
    serde_json::from_slice(&bytes).ok()
}

struct ExperimentLease {
    handle: isize,
}

impl ExperimentLease {
    fn acquire() -> io::Result<Self> {
        let path = paths::local_app_data_root().join("ai-experiment-global.lock");
        if let Some(parent) = path.parent() {
            fs::create_dir_all(parent)?;
        }
        let wide: Vec<u16> = path.as_os_str().encode_wide().chain(Some(0)).collect();
        // SAFETY: wide je null-terminated UTF-16; share mode None drží exkluzivní lease po celý trial.
        let handle = unsafe {
            CreateFileW(
                PCWSTR(wide.as_ptr()),
                (GENERIC_READ | GENERIC_WRITE).0,
                FILE_SHARE_NONE,
                None,
                OPEN_ALWAYS,
                FILE_FLAGS_AND_ATTRIBUTES(FILE_ATTRIBUTE_NORMAL.0),
                None,
            )
        }
        .map_err(|_| io::Error::last_os_error())?;
        if handle.is_invalid() {
            return Err(io::Error::last_os_error());
        }
        Ok(Self {
            handle: handle.0 as isize,
        })
    }

    fn raw_handle(&self) -> HANDLE {
        HANDLE(self.handle as *mut c_void)
    }

    fn is_valid(&self) -> bool {
        let mut flags = 0_u32;
        // SAFETY: handle vlastní tato instance a flags je platný místní výstup.
        unsafe { GetHandleInformation(self.raw_handle(), &mut flags) }.is_ok()
    }
}

impl Drop for ExperimentLease {
    fn drop(&mut self) {
        // SAFETY: Handle vlastní tato instance a je zavřen právě jednou.
        let _ = unsafe { CloseHandle(self.raw_handle()) };
    }
}

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
enum Phase {
    A1,
    B,
    A2,
}

impl Phase {
    const fn as_str(self) -> &'static str {
        match self {
            Self::A1 => "A1",
            Self::B => "B",
            Self::A2 => "A2",
        }
    }

    const fn target(self) -> i32 {
        match self {
            Self::B => CANDIDATE_EPP,
            Self::A1 | Self::A2 => REFERENCE_EPP,
        }
    }
}

/// Reversible A/B/A EPP learning. Tento modul pouze vrací cíl EPP; skutečné
/// powercfg mutace provádí výhradně existující mutační cesta NativeCore.
pub(crate) struct AdaptivePowerEppTuner {
    _core: Arc<NativeCore>,
    functions: Option<Functions>,
    identity: Option<SystemIdentity>,
    probe: Option<Probe>,
    cpu_identity: String,
    loaded: bool,
    saved: SavedEppState,
    current_plan: String,
    phase: Option<Phase>,
    plan: String,
    trial_started: i64,
    last_sample: i64,
    invalid_samples: u8,
    gate_blips: u8,
    phase_window_retries: u8,
    trial_window_retries: u8,
    baseline: Vec<Sample>,
    candidate: Vec<Sample>,
    reference: Vec<Sample>,
    preflight_first: Option<Sample>,
    preflight_first_stamp: i64,
    preflight_retry_at: i64,
    lease: Option<ExperimentLease>,
    opportunity: String,
}

impl AdaptivePowerEppTuner {
    pub(crate) fn new(core: Arc<NativeCore>) -> Self {
        let processors = logical_processor_count().unwrap_or(0);
        let initialized = (|| {
            let functions = Functions::load(&core)?;
            let identity = SystemIdentity::read(&functions)?;
            if processors <= 0 {
                return Err(io::Error::other("Chybí počet logických procesorů"));
            }
            let probe = Probe::new(functions, processors)?;
            Ok::<_, io::Error>((functions, identity, probe))
        })();
        let (functions, identity, probe) = match initialized {
            Ok(value) => (Some(value.0), Some(value.1), Some(value.2)),
            Err(_) => (None, None, None),
        };
        let cpu_identity = identity
            .as_ref()
            .map(|value| value.cpu_identity(processors))
            .unwrap_or_default();
        Self {
            _core: core,
            functions,
            identity,
            probe,
            cpu_identity,
            loaded: false,
            saved: SavedEppState::default(),
            current_plan: String::new(),
            phase: None,
            plan: String::new(),
            trial_started: 0,
            last_sample: 0,
            invalid_samples: 0,
            gate_blips: 0,
            phase_window_retries: 0,
            trial_window_retries: 0,
            baseline: Vec::new(),
            candidate: Vec::new(),
            reference: Vec::new(),
            preflight_first: None,
            preflight_first_stamp: 0,
            preflight_retry_at: 0,
            lease: None,
            opportunity: "EPP učení: zatím nevyhodnoceno".to_owned(),
        }
    }

    pub(crate) fn opportunity_status(&self) -> &str {
        &self.opportunity
    }

    pub(crate) fn stable_balanced_window(
        &self,
        desired_balanced: bool,
        actual_balanced: bool,
        transition_stamp: i64,
        now_stamp: i64,
        frequency: i64,
    ) -> bool {
        self.functions.is_some_and(|functions| {
            // SAFETY: Čistá monotonic politika nepřebírá ukazatele.
            unsafe {
                (functions.epp_opportunity_timing)(
                    2,
                    transition_stamp,
                    now_stamp,
                    frequency,
                    u8::from(desired_balanced),
                    u8::from(actual_balanced),
                    0,
                    0,
                ) == 1
            }
        })
    }

    pub(crate) fn status_text(&self) -> String {
        let Some(functions) = self.functions else {
            return "EPP: výchozí režim".to_owned();
        };
        if let Some(phase) = self.phase {
            return format!("EPP A/B/A: {}", phase.as_str());
        }
        let now = DotNetDateTime::utc_now().ticks();
        if self.is_approved(functions, &self.current_plan, now) {
            return "EPP A/B/A: zlepšení ověřeno".to_owned();
        }
        if functions.evidence(5, &self.saved.evidence) == 1 {
            return "EPP A/B/A: přerušeno, automatické opakování s prodlevou".to_owned();
        }
        if functions.evidence(1, &self.saved.evidence) == 1 {
            return "EPP A/B/A: neporovnatelné zatížení, opakování po zklidnění".to_owned();
        }
        "EPP: výchozí režim".to_owned()
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "Argumenty odpovídají C# TickAsync ABI."
    )]
    pub(crate) fn tick(
        &mut self,
        enabled: bool,
        balanced_mode: bool,
        game_active: bool,
        real_idle: bool,
        cpu_percent: f64,
        temperature_c: Option<f64>,
        plan: Option<&str>,
        active_epp: i32,
        stable_balanced_mode: bool,
        cancellation: &CancellationToken,
    ) -> i32 {
        let Some(functions) = self.functions else {
            self.opportunity = "EPP učení: nativní vyhodnocení není dostupné".to_owned();
            self.end_trial();
            return REFERENCE_EPP;
        };
        self.load_once();
        let current_plan = plan.unwrap_or_default();
        self.current_plan = current_plan.to_owned();
        let now_utc = DotNetDateTime::utc_now().ticks();
        let cooldown_active = self.cooldown_active(functions, now_utc);
        let plan_active = !current_plan.trim().is_empty();
        let flags = opportunity_flags(
            enabled,
            balanced_mode,
            game_active,
            real_idle,
            plan_active,
            stable_balanced_mode,
            cooldown_active,
            self.phase.is_some(),
            temperature_c,
        );
        self.opportunity =
            describe_opportunity(functions.opportunity(flags, cpu_percent, temperature_c));

        if cancellation.is_cancelled() {
            self.preflight_first = None;
            self.abort_trial(functions, "canceled");
            return REFERENCE_EPP;
        }
        if functions.opportunity_gate(flags, cpu_percent, temperature_c) != 1 {
            self.preflight_first = None;
            if self.phase.is_some() && self.gate_blips < MAX_GATE_BLIPS {
                // Krátké přepnutí režimu nebo výstřel CPU jsou na tomto stroji
                // běžné; bez tolerance by pokus potřeboval ~110 s naprosto
                // nerušené práce. Vzorky se sbírají jen při průchodu bránou,
                // takže i tak všech osmnáct pochází ze srovnatelného okna.
                self.gate_blips = self.gate_blips.saturating_add(1);
                return REFERENCE_EPP;
            }
            self.abort_trial(functions, "workload/mode/temperature changed");
            return REFERENCE_EPP;
        }

        let windows_build = self
            .identity
            .as_ref()
            .map_or(0, |identity| identity.windows_build);
        if self.phase.is_none() && self.is_approved(functions, current_plan, now_utc) {
            self.preflight_first = None;
            self.opportunity = "EPP učení: dříve ověřený kandidát EPP 12 je aktivní".to_owned();
            return CANDIDATE_EPP;
        }
        if self.phase.is_none() && cooldown_active {
            self.preflight_first = None;
            return REFERENCE_EPP;
        }
        if self.phase.is_none() && !stable_balanced_mode {
            self.preflight_first = None;
            return REFERENCE_EPP;
        }

        let frequency = match qpc_frequency() {
            Ok(value) if value > 0 => value,
            _ => {
                self.abort_trial(functions, "failure");
                return REFERENCE_EPP;
            }
        };
        let monotonic_now = match qpc_now() {
            Ok(value) if value > 0 => value,
            _ => {
                self.abort_trial(functions, "failure");
                return REFERENCE_EPP;
            }
        };

        if self.phase.is_none() {
            if active_epp != REFERENCE_EPP {
                return REFERENCE_EPP;
            }
            if !functions.preflight_due(self.preflight_retry_at, monotonic_now) {
                self.opportunity = "EPP učení: čeká na opakované stabilní vzorky práce".to_owned();
                return REFERENCE_EPP;
            }
            let preflight = match self.take_sample(cancellation) {
                SampleOutcome::Sample(sample) => sample,
                SampleOutcome::Cancelled => {
                    self.preflight_first = None;
                    return REFERENCE_EPP;
                }
                SampleOutcome::Failed => {
                    self.preflight_first = None;
                    self.preflight_retry_at =
                        functions.preflight_deadline(monotonic_now, frequency, 60);
                    self.opportunity = "EPP učení: pasivní kontrola selhala, odloženo".to_owned();
                    return REFERENCE_EPP;
                }
            };
            let preflight_stamp = match qpc_now() {
                Ok(value) if value > 0 => value,
                _ => {
                    self.preflight_first = None;
                    self.preflight_retry_at =
                        functions.preflight_deadline(monotonic_now, frequency, 60);
                    self.opportunity = "EPP učení: pasivní kontrola selhala, odloženo".to_owned();
                    return REFERENCE_EPP;
                }
            };
            if functions.evidence(4, &preflight.reason) == 1 {
                self.preflight_retry_at =
                    functions.preflight_deadline(preflight_stamp, frequency, 5);
                return REFERENCE_EPP;
            }
            if self.sample_blocker(functions, &preflight).unwrap_or(1) != 0 {
                self.preflight_first = None;
                let retry_delay = functions.preflight_retry_delay(&preflight).unwrap_or(60);
                self.preflight_retry_at =
                    functions.preflight_deadline(preflight_stamp, frequency, retry_delay);
                self.opportunity = if retry_delay == 5 {
                    "EPP učení: obnovuje nativní CPU čítače před dalším měřením".to_owned()
                } else {
                    "EPP učení: vzorky práce nejsou porovnatelné, odloženo".to_owned()
                };
                return REFERENCE_EPP;
            }
            if self.preflight_first.is_none() {
                self.preflight_first = Some(preflight);
                self.preflight_first_stamp = preflight_stamp;
                self.preflight_retry_at =
                    functions.preflight_deadline(preflight_stamp, frequency, 5);
                self.opportunity = "EPP učení: ověřuje stabilnost práce před A/B/A".to_owned();
                return REFERENCE_EPP;
            }
            let first = self
                .preflight_first
                .as_ref()
                .expect("preflight first existence checked");
            let first_ffi = FfiSample::new(first);
            let second_ffi = FfiSample::new(&preflight);
            let comparable = functions.preflight_gap_valid(
                self.preflight_first_stamp,
                preflight_stamp,
                frequency,
            ) && functions
                .comparable_preflight(&first_ffi.value, &second_ffi.value)
                .unwrap_or(false);
            if !comparable {
                self.preflight_first = None;
                self.preflight_retry_at =
                    functions.preflight_deadline(preflight_stamp, frequency, 60);
                self.opportunity = "EPP učení: změna práce nebo kolísání, odloženo".to_owned();
                return REFERENCE_EPP;
            }
            self.preflight_first = None;
            let lease = match ExperimentLease::acquire() {
                Ok(value) => value,
                Err(_) => return REFERENCE_EPP,
            };
            self.lease = Some(lease);
            self.phase = Some(Phase::A1);
            self.plan = current_plan.to_owned();
            // Musíme použít čas načtený výše ve stejném ticku. Politika
            // pokusu považuje jakýkoli rozdíl mimo `previous <= now <= previous
            // + 360 s` za timeout, takže vlastní novější čtení hodin zde dalo
            // `trial_started > now` a první kontrola trial ukončila s nulovým
            // počtem vzorků. Učení EPP tak nikdy nedoběhlo, i když byl stroj
            // naprosto stabilní.
            self.trial_started = monotonic_now;
            self.last_sample = 0;
            self.invalid_samples = 0;
            self.gate_blips = 0;
            self.phase_window_retries = 0;
            self.trial_window_retries = 0;
            self.baseline.clear();
            self.candidate.clear();
            self.reference.clear();
        }

        let phase = self.phase.expect("trial phase initialized");
        if !plans_equal(current_plan, &self.plan)
            || functions.trial_timeout(self.trial_started, monotonic_now, frequency)
            || !self.lease.as_ref().is_some_and(ExperimentLease::is_valid)
        {
            self.abort_trial(functions, "plan changed, trial timed out or lease lost");
            return REFERENCE_EPP;
        }

        let target = phase.target();
        if active_epp != target {
            return target;
        }
        match functions.sample_due(self.last_sample, monotonic_now, frequency) {
            0 => return target,
            1 => {}
            _ => {
                self.abort_trial(functions, "failure");
                return REFERENCE_EPP;
            }
        }

        let sample = match self.take_sample(cancellation) {
            SampleOutcome::Sample(sample) => sample,
            SampleOutcome::Cancelled => {
                self.abort_trial(functions, "canceled");
                return REFERENCE_EPP;
            }
            SampleOutcome::Failed => {
                self.abort_trial(functions, "failure");
                return REFERENCE_EPP;
            }
        };
        let sample_stamp = match qpc_now() {
            Ok(value) if value > 0 => value,
            _ => {
                self.abort_trial(functions, "failure");
                return REFERENCE_EPP;
            }
        };
        self.last_sample = sample_stamp;
        if functions.evidence(4, &sample.reason) == 1 {
            return target;
        }
        if self.sample_blocker(functions, &sample).unwrap_or(1) != 0 {
            self.invalid_samples = self.invalid_samples.saturating_add(1);
            if self.invalid_samples >= MAX_INVALID_SAMPLES {
                self.abort_trial(functions, "samples not comparable");
                return REFERENCE_EPP;
            }
            return target;
        }

        self.window_mut(phase).push(sample);
        if self.window(phase).len() < SAMPLES_PER_WINDOW {
            return target;
        }
        let owned_window = ffi_window(self.window(phase));
        let window = ffi_values(&owned_window);
        let blocker = match functions.window_blocker(&window) {
            Ok(0) => None,
            Ok(code) => Some(functions.performance_reason(code)),
            Err(_) => Some(EVIDENCE_UNAVAILABLE.to_owned()),
        };
        if let Some(blocker) = blocker {
            if functions
                .window_can_retry(
                    &blocker,
                    self.phase_window_retries,
                    self.trial_window_retries,
                )
                .unwrap_or(false)
            {
                self.phase_window_retries = self.phase_window_retries.saturating_add(1);
                self.trial_window_retries = self.trial_window_retries.saturating_add(1);
                self.window_mut(phase).clear();
                self.invalid_samples = 0;
                return target;
            }
            self.abort_trial(functions, &format!("noisy or incomplete window: {blocker}"));
            return REFERENCE_EPP;
        }

        self.phase_window_retries = 0;
        if phase == Phase::A1 {
            self.phase = Some(Phase::B);
            return CANDIDATE_EPP;
        }
        if phase == Phase::B {
            self.phase = Some(Phase::A2);
            return REFERENCE_EPP;
        }

        let baseline_owned = ffi_window(&self.baseline);
        let candidate_owned = ffi_window(&self.candidate);
        let reference_owned = ffi_window(&self.reference);
        let baseline = ffi_values(&baseline_owned);
        let candidate = ffi_values(&candidate_owned);
        let reference = ffi_values(&reference_owned);
        let (reason, improvement) = functions
            .compare(&baseline, &candidate, &reference)
            .unwrap_or((-1, 0.0));
        let accepted = reason == 0;
        let verdict_reason = if accepted {
            format!(
                "A/B/A fixed-work improvement {improvement:.1}% with stable workload; memory/scheduler guards passed"
            )
        } else if reason == -1 {
            EVIDENCE_UNAVAILABLE.to_owned()
        } else {
            functions.performance_reason(reason)
        };
        let thermal = functions
            .window_median(&baseline, 4)
            .ok()
            .zip(functions.window_median(&candidate, 4).ok())
            .zip(functions.window_median(&reference, 4).ok())
            .is_some_and(|((a, b), r)| functions.thermal_guard(a, b, r));

        if accepted && thermal {
            if cancellation.is_cancelled() {
                self.abort_trial(functions, "canceled");
                return REFERENCE_EPP;
            }
            let approved = SavedEppState {
                plan: self.plan.clone(),
                windows_build,
                epp: CANDIDATE_EPP,
                checked_utc: DotNetDateTime::utc_now(),
                evidence: verdict_reason.clone(),
                cpu_identity: self.cpu_identity.clone(),
            };
            let persisted = self.store(&approved);
            let verified = functions
                .identity_verified(&approved, &self.cpu_identity)
                .unwrap_or(false);
            if !functions.activate(true, true, persisted) || !verified {
                let failure = SavedEppState {
                    plan: self.plan.clone(),
                    windows_build,
                    epp: REFERENCE_EPP,
                    checked_utc: DotNetDateTime::utc_now(),
                    evidence: "Trial interrupted: evidence persistence failure".to_owned(),
                    cpu_identity: String::new(),
                };
                let _ = self.store(&failure);
                self.saved = failure;
                self.end_trial();
                return REFERENCE_EPP;
            }
            self.saved = approved;
            self.end_trial();
            return CANDIDATE_EPP;
        }

        let inconclusive = !accepted && functions.evidence(0, &verdict_reason) == 1;
        let saved = SavedEppState {
            plan: self.plan.clone(),
            windows_build,
            epp: REFERENCE_EPP,
            checked_utc: DotNetDateTime::utc_now(),
            evidence: if inconclusive {
                format!("Trial inconclusive: {verdict_reason}")
            } else if accepted {
                "candidate thermal regression".to_owned()
            } else {
                verdict_reason
            },
            cpu_identity: String::new(),
        };
        let _ = self.store(&saved);
        self.saved = saved;
        self.end_trial();
        REFERENCE_EPP
    }

    fn take_sample(&mut self, cancellation: &CancellationToken) -> SampleOutcome {
        self.probe
            .as_mut()
            .expect("initialized tuner owns a probe")
            .sample(cancellation)
    }

    fn sample_blocker(&self, functions: Functions, sample: &Sample) -> io::Result<i32> {
        let sample = FfiSample::new(sample);
        functions.sample_blocker(&sample.value)
    }

    fn window(&self, phase: Phase) -> &[Sample] {
        match phase {
            Phase::A1 => &self.baseline,
            Phase::B => &self.candidate,
            Phase::A2 => &self.reference,
        }
    }

    fn window_mut(&mut self, phase: Phase) -> &mut Vec<Sample> {
        match phase {
            Phase::A1 => &mut self.baseline,
            Phase::B => &mut self.candidate,
            Phase::A2 => &mut self.reference,
        }
    }

    fn load_once(&mut self) {
        if self.loaded {
            return;
        }
        self.loaded = true;
        let Ok(file) = File::open(store_path()) else {
            return;
        };
        let mut bytes = Vec::new();
        if file
            .take(MAX_STORE_BYTES + 1)
            .read_to_end(&mut bytes)
            .is_err()
            || bytes.len() as u64 > MAX_STORE_BYTES
        {
            return;
        }
        if let Ok(saved) = serde_json::from_slice::<SavedEppState>(&bytes) {
            self.saved = saved;
        }
    }

    fn store(&self, state: &SavedEppState) -> bool {
        let Ok(json) = serde_json::to_vec(state) else {
            return false;
        };
        let Ok(json) = String::from_utf8(json) else {
            return false;
        };
        write_text_atomic(&store_path(), &json).is_ok()
    }

    fn cooldown_active(&self, functions: Functions, now: i64) -> bool {
        functions
            .cooldown_active(self.saved.checked_utc.ticks(), now, &self.saved.evidence)
            .unwrap_or(true)
    }

    fn is_approved(&self, functions: Functions, plan: &str, now: i64) -> bool {
        self.identity.is_some()
            && functions
                .approval_prerequisites(
                    &self.saved,
                    plan,
                    self.identity
                        .as_ref()
                        .map_or(0, |value| value.windows_build),
                    now,
                )
                .unwrap_or(false)
            && functions
                .identity_verified(&self.saved, &self.cpu_identity)
                .unwrap_or(false)
    }

    fn abort_trial(&mut self, functions: Functions, reason: &str) {
        let Some(phase) = self.phase else {
            return;
        };
        let early = functions.early_abort(
            phase.as_str(),
            self.baseline.len(),
            self.candidate.len(),
            self.reference.len(),
            reason,
        );
        let evidence = format!(
            "{}{reason}",
            if early {
                "Trial interrupted early: "
            } else {
                "Trial interrupted: "
            }
        );
        let saved = SavedEppState {
            plan: self.plan.clone(),
            windows_build: self
                .identity
                .as_ref()
                .map_or(0, |value| value.windows_build),
            epp: REFERENCE_EPP,
            checked_utc: DotNetDateTime::utc_now(),
            evidence,
            cpu_identity: String::new(),
        };
        let _ = self.store(&saved);
        self.saved = saved;
        self.end_trial();
    }

    fn end_trial(&mut self) {
        if self.phase.is_some() && self.saved.checked_utc == DotNetDateTime::MIN_VALUE {
            let incomplete = SavedEppState {
                plan: String::new(),
                windows_build: 0,
                epp: REFERENCE_EPP,
                checked_utc: DotNetDateTime::utc_now(),
                evidence: "trial incomplete".to_owned(),
                cpu_identity: String::new(),
            };
            let _ = self.store(&incomplete);
            self.saved = incomplete;
        }
        self.phase = None;
        self.trial_started = 0;
        self.last_sample = 0;
        self.invalid_samples = 0;
        self.gate_blips = 0;
        self.phase_window_retries = 0;
        self.trial_window_retries = 0;
        self.baseline.clear();
        self.candidate.clear();
        self.reference.clear();
        self.plan.clear();
        self.preflight_first = None;
        self.preflight_first_stamp = 0;
        self.lease = None;
    }
}

fn store_path() -> PathBuf {
    paths::program_data_root().join("ai-verified-epp.json")
}

#[expect(
    clippy::too_many_arguments,
    reason = "Příznaky odpovídají EPP opportunity policy."
)]
fn opportunity_flags(
    enabled: bool,
    balanced: bool,
    game: bool,
    idle: bool,
    scheme: bool,
    stable: bool,
    cooldown: bool,
    trial: bool,
    temperature: Option<f64>,
) -> u32 {
    u32::from(enabled)
        | (u32::from(balanced) << 1)
        | (u32::from(game) << 2)
        | (u32::from(idle) << 3)
        | (u32::from(scheme) << 4)
        | (u32::from(stable) << 5)
        | (u32::from(cooldown) << 6)
        | (u32::from(trial) << 7)
        | (u32::from(temperature.is_some()) << 8)
}

fn describe_opportunity(code: i32) -> String {
    match code {
        0 => "EPP učení: připraveno k vratnému A/B/A měření",
        1 => "EPP učení: plán Optimizeru není aktivní",
        2 => "EPP učení: AI Smart nebo ochrana prostředků nedovoluje měření",
        3 => "EPP učení: probíhá hra, měření chráněno",
        4 => "EPP učení: vyčkává na režim Balanced; Performance je aktivní",
        5 => "EPP učení: chybí aktivní srovnatelná práce",
        6 => "EPP učení: aktuální CPU není v měřitelném rozsahu 3–35 %",
        7 => "EPP učení: čeká na bezpečné měření teploty",
        8 => "EPP učení: probíhá vratné A/B/A měření",
        9 => "EPP učení: platí omezená ochranná prodleva",
        10 => "EPP učení: ověřuje 15 sekund stabilního Balanced",
        _ => "EPP učení: nativní vyhodnocení není dostupné",
    }
    .to_owned()
}

fn plans_equal(left: &str, right: &str) -> bool {
    left.eq_ignore_ascii_case(right)
        || left
            .chars()
            .flat_map(char::to_lowercase)
            .eq(right.chars().flat_map(char::to_lowercase))
}
