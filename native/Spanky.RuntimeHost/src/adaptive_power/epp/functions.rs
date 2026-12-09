use std::ffi::c_void;
use std::io;

use crate::adaptive_power_types::{EppApproval, PerformanceSample, SavedEppState};
use crate::native::{NativeCore, MIN_ABI};
use crate::time::TICKS_PER_SECOND;

use super::samples::Sample;
use super::{text_length, utf16, ACCUMULATOR_UNAVAILABLE, EVIDENCE_UNAVAILABLE, MAX_REASON_TEXT};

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
pub(super) struct Functions {
    pub(super) sample_cpu: SampleCpu,
    pub(super) process_cpu: ProcessCpu,
    pub(super) sample_coverage: SampleCoverage,
    pub(super) sample_cpu_comparable: SampleCpuComparable,
    pub(super) used_memory: UsedMemory,
    pub(super) sample_temperature: SampleTemperature,
    pub(super) reason_text: ReasonText,
    pub(super) fixed_work: FixedWork,
    pub(super) read_physical_memory: ReadPhysicalMemory,
    pub(super) read_system_times: ReadSystemTimes,
    pub(super) read_foreground: ReadForeground,
    pub(super) read_system_identity: ReadSystemIdentity,
    pub(super) history_create: HistoryCreate,
    pub(super) history_destroy: HistoryDestroy,
    pub(super) history_snapshot: HistorySnapshot,
    pub(super) history_commit: HistoryCommit,
    pub(super) accumulator_create: OpaqueCreate,
    pub(super) accumulator_destroy: OpaqueDestroy,
    pub(super) accumulator_reset: AccumulatorReset,
    pub(super) accumulator_add: AccumulatorAdd,
    pub(super) accumulator_total: AccumulatorTotal,
    pub(super) candidate_query: CandidateQuery,
    pub(super) denied_create: OpaqueCreate,
    pub(super) denied_destroy: OpaqueDestroy,
    pub(super) denied_begin: DeniedBegin,
    pub(super) denied_probe: DeniedProbe,
    pub(super) denied_confirm: DeniedConfirm,
    pub(super) performance_sample_blocker: PerformanceSampleBlocker,
    pub(super) performance_window_blocker: PerformanceWindowBlocker,
    pub(super) performance_window_median: PerformanceWindowMedian,
    pub(super) performance_compare: PerformanceCompare,
    pub(super) epp_preflight: EppPreflight,
    pub(super) epp_opportunity_timing: EppOpportunityTiming,
    pub(super) epp_preflight_deadline: EppPreflightDeadline,
    pub(super) epp_preflight_delay: EppPreflightDelay,
    pub(super) epp_opportunity: EppOpportunity,
    pub(super) epp_evidence: EppEvidence,
    pub(super) epp_timing: EppTiming,
    pub(super) epp_activate: EppActivate,
    pub(super) epp_thermal: EppThermal,
    pub(super) epp_time: EppTime,
    pub(super) epp_early_abort: EppEarlyAbort,
    pub(super) epp_approval: EppApprovalCheck,
    pub(super) epp_identity: EppIdentity,
    pub(super) epp_foreground_comparable: EppForegroundComparable,
    pub(super) epp_window_can_retry: EppWindowCanRetry,
}

impl Functions {
    pub(super) fn load(core: &NativeCore) -> io::Result<Self> {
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

    pub(super) fn read_system_times(&self) -> io::Result<(u64, u64, u64)> {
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

    pub(super) fn read_physical_memory(&self) -> io::Result<(u64, u64)> {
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

    pub(super) fn read_foreground(&self) -> io::Result<Option<(i64, i32)>> {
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

    pub(super) fn cpu_percent(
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

    pub(super) fn process_cpu(&self, delta_ticks: i64, elapsed_ticks: i64, processors: i32) -> f64 {
        // SAFETY: Čistá numerická politika nepřebírá ukazatele.
        unsafe { (self.process_cpu)(delta_ticks, elapsed_ticks, processors) }
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "Argumenty odpovídají NativeCore sample ABI."
    )]
    pub(super) fn cpu_comparable(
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

    pub(super) fn used_memory_mb(&self, total: u64, available: u64) -> io::Result<Option<f64>> {
        let mut value = f64::NAN;
        // SAFETY: Výstupní ukazatel směřuje na platnou lokální f64.
        let result = unsafe { (self.used_memory)(total, available, &mut value) };
        match result {
            0 => Ok(None),
            1 => Ok(Some(value)),
            _ => Err(io::Error::other("Neplatné used-memory verdikt")),
        }
    }

    pub(super) fn fresh_temperature(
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

    pub(super) fn reason_text(&self, table: u32, code: i32) -> io::Result<String> {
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

    pub(super) fn performance_reason(&self, code: i32) -> String {
        self.reason_text(1, code)
            .ok()
            .filter(|text| !text.is_empty())
            .unwrap_or_else(|| EVIDENCE_UNAVAILABLE.to_owned())
    }

    pub(super) fn coverage_reason(&self, code: i32) -> String {
        self.reason_text(2, code)
            .ok()
            .filter(|text| !text.is_empty())
            .unwrap_or_else(|| ACCUMULATOR_UNAVAILABLE.to_owned())
    }

    pub(super) fn run_fixed_work(&self) -> io::Result<()> {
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

    pub(super) fn sample_blocker(&self, sample: &PerformanceSample) -> io::Result<i32> {
        // SAFETY: sample je platná repr(C) struktura po celou dobu volání.
        let result = unsafe { (self.performance_sample_blocker)(sample) };
        if (0..=6).contains(&result) {
            Ok(result)
        } else {
            Err(io::Error::other("Neplatný sample blocker"))
        }
    }

    pub(super) fn window_blocker(&self, samples: &[PerformanceSample]) -> io::Result<i32> {
        // SAFETY: samples je platné pole PerformanceSample o délce count.
        let result =
            unsafe { (self.performance_window_blocker)(samples.as_ptr(), samples.len() as u32) };
        if result == 0 || (10..=14).contains(&result) {
            Ok(result)
        } else {
            Err(io::Error::other("Neplatný window blocker"))
        }
    }

    pub(super) fn window_median(
        &self,
        samples: &[PerformanceSample],
        metric: u32,
    ) -> io::Result<f64> {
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

    pub(super) fn compare(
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

    pub(super) fn comparable_preflight(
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

    pub(super) fn preflight_gap_valid(&self, first: i64, now: i64, frequency: i64) -> bool {
        // SAFETY: Čistá monotonic politika nepřebírá ukazatele.
        unsafe { (self.epp_opportunity_timing)(0, first, now, frequency, 1, 1, 0, 0) == 1 }
    }

    pub(super) fn preflight_due(&self, deadline: i64, now: i64) -> bool {
        // SAFETY: Čistá monotonic politika nepřebírá ukazatele.
        unsafe { (self.epp_opportunity_timing)(1, deadline, now, 0, 1, 1, 0, 0) == 1 }
    }

    pub(super) fn preflight_deadline(&self, current: i64, frequency: i64, seconds: i64) -> i64 {
        // SAFETY: Čistá monotonic politika nepřebírá ukazatele.
        unsafe {
            (self.epp_preflight_deadline)(
                current,
                frequency,
                seconds.saturating_mul(TICKS_PER_SECOND),
            )
        }
    }

    pub(super) fn preflight_retry_delay(&self, sample: &Sample) -> io::Result<i64> {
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

    pub(super) fn opportunity(&self, flags: u32, cpu: f64, temperature: Option<f64>) -> i32 {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        unsafe { (self.epp_opportunity)(0, flags, cpu, temperature.unwrap_or(0.0)) }
    }

    pub(super) fn opportunity_gate(&self, flags: u32, cpu: f64, temperature: Option<f64>) -> i32 {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        unsafe { (self.epp_opportunity)(1, flags, cpu, temperature.unwrap_or(0.0)) }
    }

    pub(super) fn evidence(&self, query: u32, value: &str) -> i32 {
        let text = utf16(value);
        // SAFETY: text žije po celé volání a délka nezahrnuje terminátor.
        unsafe { (self.epp_evidence)(query, text.as_ptr(), text_length(&text)) }
    }

    pub(super) fn trial_timeout(&self, started: i64, now: i64, frequency: i64) -> bool {
        // SAFETY: Čistá monotonic politika nepřebírá ukazatele.
        unsafe { (self.epp_timing)(0, started, now, frequency) == 1 }
    }

    pub(super) fn sample_due(&self, previous: i64, now: i64, frequency: i64) -> i32 {
        // SAFETY: Čistá monotonic politika nepřebírá ukazatele.
        unsafe { (self.epp_timing)(1, previous, now, frequency) }
    }

    pub(super) fn activate(&self, statistical: bool, thermal: bool, persisted: bool) -> bool {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        unsafe {
            (self.epp_activate)(
                u8::from(statistical),
                u8::from(thermal),
                u8::from(persisted),
            ) == 1
        }
    }

    pub(super) fn thermal_guard(&self, baseline: f64, candidate: f64, reference: f64) -> bool {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        unsafe { (self.epp_thermal)(baseline, candidate, reference) == 1 }
    }

    pub(super) fn cooldown_active(
        &self,
        checked: i64,
        now: i64,
        evidence: &str,
    ) -> io::Result<bool> {
        let text = utf16(evidence);
        // SAFETY: text žije po celé volání a délka nezahrnuje terminátor.
        let result = unsafe { (self.epp_time)(1, checked, now, text.as_ptr(), text_length(&text)) };
        match result {
            0 => Ok(false),
            1 => Ok(true),
            _ => Err(io::Error::other("Neplatný EPP cooldown verdikt")),
        }
    }

    pub(super) fn early_abort(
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

    pub(super) fn approval_prerequisites(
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

    pub(super) fn identity_verified(
        &self,
        state: &SavedEppState,
        current: &str,
    ) -> io::Result<bool> {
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

    pub(super) fn foreground_comparable(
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

    pub(super) fn window_can_retry(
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
