use std::ffi::c_void;

use std::io::{self};

use std::time::{Duration, Instant};


use crate::adaptive_power_types::{parse_process_snapshot, PerformanceSample, RawProcessRow};

use crate::cancel::{CancellationToken, WaitOutcome};

use crate::time::DotNetDateTime;


use super::*;


pub(crate) struct ProcessHistory {
    pub(crate) handle: isize,
    pub(crate) functions: Functions,
}

pub(crate) struct Accumulator {
    pub(crate) handle: isize,
    pub(crate) functions: Functions,
}

pub(crate) struct DeniedCpuCache {
    pub(crate) handle: isize,
    pub(crate) functions: Functions,
}

#[derive(Clone, Debug)]
pub(crate) struct Sample {
    pub(crate) ticks: i64,
    pub(crate) cpu: f64,
    pub(crate) memory: f64,
    pub(crate) delay: f64,
    pub(crate) fixed_work: f64,
    pub(crate) foreground: f64,
    pub(crate) temperature: Option<f64>,
    pub(crate) workload: String,
    pub(crate) valid: bool,
    pub(crate) reason: String,
}

pub(crate) struct FfiSample {
    pub(crate) value: PerformanceSample,
    // Drží UTF-16 buffer živý po celou dobu FFI volání ukazatelem v `value`.
    pub(crate) _workload: Vec<u16>,
}

pub(crate) struct Probe {
    pub(crate) functions: Functions,
    pub(crate) history: ProcessHistory,
    pub(crate) accumulator: Accumulator,
    pub(crate) denied: DeniedCpuCache,
    pub(crate) processors: i32,
    pub(crate) previous_idle: u64,
    pub(crate) previous_total: u64,
    pub(crate) previous_ticks: i64,
    pub(crate) previous_cpu_readable: bool,
    pub(crate) fixed_work_warmed: bool,
}

pub(crate) enum SampleOutcome {
    Sample(Sample),
    Cancelled,
    Failed,
}

mod part1;
mod part2;

#[allow(unused_imports)]
pub(crate) use part1::{ffi_values, ffi_window};
