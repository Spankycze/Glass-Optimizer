use std::ffi::c_void;

use crate::adaptive_power_types::{EppApproval, PerformanceSample};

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

mod load;
mod metrics;
mod performance;
mod policy;
mod reason;
mod verdicts;
