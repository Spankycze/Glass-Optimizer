use std::ffi::c_void;

use crate::adaptive_power_types::{EppApproval, PerformanceSample};

const REFERENCE_EPP: i32 = 20;
const CANDIDATE_EPP: i32 = 12;
const SAMPLES_PER_WINDOW: usize = 6;
const MAX_INVALID_SAMPLES: u8 = 10;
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

mod functions;
mod samples;
mod system;
mod trial;
mod tuner;

pub(crate) use functions::*;
pub(crate) use samples::*;
pub(crate) use system::*;
pub(crate) use trial::*;
pub(crate) use tuner::*;

#[cfg(test)]
mod tests;
