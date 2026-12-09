//! Robust statistics over a sample window: median and median absolute deviation.

use std::cmp::Ordering;

use super::samples::samples;
use super::{PerformanceSample, MAX_SAMPLES};

pub(super) fn number_order(a: &f64, b: &f64) -> Ordering {
    match (a.is_nan(), b.is_nan()) {
        (true, true) => Ordering::Equal,
        (true, false) => Ordering::Less,
        (false, true) => Ordering::Greater,
        (false, false) => a.partial_cmp(b).unwrap_or(Ordering::Equal),
    }
}

pub(super) fn median(values: &mut [f64]) -> f64 {
    if values.is_empty() {
        return f64::NAN;
    }
    values.sort_by(number_order);
    let mid = values.len() / 2;
    if values.len().is_multiple_of(2) {
        (values[mid - 1] + values[mid]) / 2.0
    } else {
        values[mid]
    }
}

pub(super) fn median_mad(values: &mut [f64]) -> (f64, f64) {
    let med = median(values);
    for value in values.iter_mut() {
        *value = (*value - med).abs();
    }
    (med, median(values))
}

pub(super) fn metric(s: &PerformanceSample, index: usize) -> f64 {
    match index {
        0 => s.fixed_work,
        1 => s.cpu,
        2 => s.memory,
        3 => s.foreground,
        4 => s.temperature,
        5 => s.delay,
        _ => unreachable!(),
    }
}

pub(super) fn statistics(window: &[PerformanceSample], index: usize) -> (f64, f64) {
    let mut stack = [0.0; 32];
    let mut heap = Vec::new();
    let values = if window.len() <= stack.len() {
        &mut stack[..window.len()]
    } else {
        heap.resize(window.len(), 0.0);
        &mut heap
    };
    for (value, sample) in values.iter_mut().zip(window) {
        *value = metric(sample, index);
    }
    median_mad(values)
}

/// The noise a window may carry: 8 % of the fixed median and 15 % (at least
/// 0.5) of the foreground median.
pub(super) fn noisy_medians(fixed: (f64, f64), foreground: (f64, f64)) -> bool {
    fixed.1 > fixed.0 * 0.08 || foreground.1 > 0.5_f64.max(foreground.0 * 0.15)
}

pub(super) fn noisy(window: &[PerformanceSample]) -> bool {
    noisy_medians(statistics(window, 0), statistics(window, 3))
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_performance_window_median(
    window: *const PerformanceSample,
    count: u32,
    metric_index: u32,
    output: *mut f64,
) -> i32 {
    if output.is_null() || !output.is_aligned() || metric_index > 5 {
        return 0;
    }
    let Some(window) = samples(window, count) else {
        return 0;
    };
    if metric_index == 4 && window.iter().any(|s| s.temperature_present == 0) {
        return 0;
    }
    *output = statistics(window, metric_index as usize).0;
    1
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_performance_median(
    input: *const f64,
    count: u32,
    output: *mut f64,
) -> i32 {
    if output.is_null()
        || !output.is_aligned()
        || count as usize > MAX_SAMPLES
        || (count > 0 && (input.is_null() || !input.is_aligned()))
    {
        return 0;
    }
    if count == 0 {
        *output = f64::NAN;
        return 1;
    }
    let input = std::slice::from_raw_parts(input, count as usize);
    if count as usize <= 32 {
        let mut stack = [0.0; 32];
        stack[..count as usize].copy_from_slice(input);
        *output = median(&mut stack[..count as usize]);
        return 1;
    }
    let mut values = input.to_vec();
    *output = median(&mut values);
    1
}
