use super::sampling::PerformanceSample;
use std::cmp::Ordering;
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

pub(super) fn noisy(window: &[PerformanceSample]) -> bool {
    let (fixed, fixed_mad) = statistics(window, 0);
    let (cpu, cpu_mad) = statistics(window, 3);
    fixed_mad > fixed * 0.08 || cpu_mad > 0.5_f64.max(cpu * 0.15)
}
