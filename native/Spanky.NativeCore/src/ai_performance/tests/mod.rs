//! Unit tests for the A/B/A evidence path, one module per production module
//! they cover; the shared sample fixtures live here.

use super::{EppApproval, PerformanceSample, TICKS_PER_SECOND};

mod compare;
mod epp;
mod epp_evidence;
mod samples;
mod sampling;
mod statistics;

const TEN_SECONDS: i64 = 10 * TICKS_PER_SECOND;

fn units(value: &str) -> Vec<u16> {
    value.encode_utf16().collect()
}

fn sample(workload: &[u16], ticks: i64, fixed_work: f64, cpu: f64) -> PerformanceSample {
    PerformanceSample {
        ticks,
        cpu,
        memory: 1024.0,
        delay: 10.0,
        fixed_work,
        foreground: 5.0,
        temperature: 50.0,
        workload: workload.as_ptr(),
        workload_len: workload.len() as u32,
        valid: 1,
        temperature_present: 1,
    }
}

fn window_at(
    workload: &[u16],
    start: i64,
    count: usize,
    fixed_work: f64,
    cpu: f64,
) -> Vec<PerformanceSample> {
    (0..count)
        .map(|index| {
            sample(
                workload,
                start + index as i64 * TEN_SECONDS,
                fixed_work,
                cpu,
            )
        })
        .collect()
}

#[test]
fn ffi_struct_sizes_stay_pinned_to_the_managed_mirrors() {
    assert_eq!(std::mem::size_of::<PerformanceSample>(), 72);
    assert_eq!(std::mem::size_of::<EppApproval>(), 64);
}
