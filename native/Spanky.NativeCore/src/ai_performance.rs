//! AI performance A/B/A evidence: sample/window validity, robust statistics, the
//! fixed-work verdict and the EPP trial guards. C# owns collection and scheduling.
//! ABI: #[repr(C)] records, f64/i64/i32/u8 only, DateTime ticks (Kind ignored).

mod compare;
mod epp;
mod epp_evidence;
mod samples;
mod sampling;
mod statistics;
#[cfg(test)]
mod tests;

const MAX_SAMPLES: usize = 4096;
const TICKS_PER_SECOND: i64 = 10_000_000;
const MAX_DATETIME_TICKS: i64 = 3_155_378_975_999_999_999;

#[repr(C)]
pub struct PerformanceSample {
    ticks: i64,
    cpu: f64,
    memory: f64,
    delay: f64,
    fixed_work: f64,
    foreground: f64,
    temperature: f64,
    workload: *const u16,
    workload_len: u32,
    valid: u8,
    temperature_present: u8,
}

// Managed RustNativeCore.AiPerformanceEvidence mirrors this layout field by field.
const _: () = assert!(std::mem::size_of::<PerformanceSample>() == 72);

#[repr(C)]
pub struct EppApproval {
    plan: *const u16,
    current_plan: *const u16,
    cpu: *const u16,
    plan_len: i32,
    current_plan_len: i32,
    cpu_len: i32,
    epp: i32,
    build: i32,
    current_build: i32,
    checked: i64,
    now: i64,
}

// Managed RustNativeCore.EppApproval mirrors this layout field by field.
const _: () = assert!(std::mem::size_of::<EppApproval>() == 64);
