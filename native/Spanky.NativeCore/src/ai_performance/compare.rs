//! A/B/A fixed-work verdict: whether the candidate window is a real gain.

use super::samples::{samples, window_blocker, window_blocker_prefix, workload_equal};
use super::statistics::statistics;
use super::PerformanceSample;

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_performance_compare(
    baseline: *const PerformanceSample,
    baseline_count: u32,
    candidate: *const PerformanceSample,
    candidate_count: u32,
    reference: *const PerformanceSample,
    reference_count: u32,
    improvement: *mut f64,
) -> i32 {
    if baseline_count > 16 || candidate_count > 16 || reference_count > 16 {
        return compare_general(
            baseline,
            baseline_count,
            candidate,
            candidate_count,
            reference,
            reference_count,
            improvement,
        );
    }
    if improvement.is_null() || !improvement.is_aligned() {
        return -1;
    }
    *improvement = 0.0;
    let (Some(baseline), Some(candidate), Some(reference)) = (
        samples(baseline, baseline_count),
        samples(candidate, candidate_count),
        samples(reference, reference_count),
    ) else {
        return -1;
    };
    let mut stats = [[(0.0, 0.0); 6]; 3];
    for (w, window) in [baseline, candidate, reference].iter().enumerate() {
        let blocker = window_blocker_prefix(window);
        if blocker != 0 {
            return blocker;
        }
        let fixed = statistics(window, 0);
        let foreground = statistics(window, 3);
        if fixed.1 > fixed.0 * 0.08 || foreground.1 > 0.5_f64.max(foreground.0 * 0.15) {
            return 14;
        }
        stats[w][0] = fixed;
        stats[w][3] = foreground;
    }
    if baseline[baseline.len() - 1].ticks >= candidate[0].ticks
        || candidate[candidate.len() - 1].ticks >= reference[0].ticks
    {
        return 15;
    }
    if !workload_equal(&baseline[0], &candidate[0]) || !workload_equal(&baseline[0], &reference[0])
    {
        return 16;
    }
    for (w, window) in [baseline, candidate, reference].iter().enumerate() {
        let stat = stats[w][0];
        if !stat.0.is_finite() || !stat.1.is_finite() {
            return -1;
        }
        stats[w][1] = statistics(window, 1);
        let stat = stats[w][1];
        if !stat.0.is_finite() || !stat.1.is_finite() {
            return -1;
        }
        stats[w][2] = statistics(window, 2);
        let stat = stats[w][2];
        if !stat.0.is_finite() || !stat.1.is_finite() {
            return -1;
        }
        let stat = stats[w][3];
        if !stat.0.is_finite() || !stat.1.is_finite() {
            return -1;
        }
        stats[w][4] = statistics(window, 4);
        let stat = stats[w][4];
        if !stat.0.is_finite() || !stat.1.is_finite() {
            return -1;
        }
        stats[w][5] = statistics(window, 5);
        let stat = stats[w][5];
        if !stat.0.is_finite() || !stat.1.is_finite() {
            return -1;
        }
    }
    performance_result(&stats, &mut *improvement)
}

pub(super) fn performance_result(stats: &[[(f64, f64); 6]; 3], improvement: &mut f64) -> i32 {
    let med = |w: usize, m: usize| stats[w][m].0;
    let (a, b, r) = (med(0, 0), med(1, 0), med(2, 0));
    let (cpu_a, cpu_b, cpu_r) = (med(0, 1), med(1, 1), med(2, 1));
    let (mem_a, mem_b, mem_r) = (med(0, 2), med(1, 2), med(2, 2));
    let (fg_a, fg_b, fg_r) = (med(0, 3), med(1, 3), med(2, 3));
    if (fg_b - fg_a).abs() > 1.0_f64.max(fg_a * 0.2)
        || (fg_r - fg_a).abs() > 1.0_f64.max(fg_a * 0.2)
    {
        return 21;
    }
    if cpu_b > cpu_a + 2.0_f64.max(cpu_a * 0.15) {
        return 22;
    }
    if (cpu_r - cpu_a).abs() > 2.0_f64.max(cpu_a * 0.2) {
        return 23;
    }
    if mem_b > mem_a + 128.0_f64.max(mem_a * 0.03) {
        return 24;
    }
    if (mem_r - mem_a).abs() > 128.0_f64.max(mem_a * 0.03) {
        return 25;
    }
    if (r - a).abs() > a * 0.07 {
        return 26;
    }
    if (med(2, 4) - med(0, 4)).abs() > 3.0 || (med(1, 4) - med(0, 4)).abs() > 5.0 {
        return 27;
    }
    if med(1, 5) > med(0, 5) + 1.0_f64.max(med(0, 5) * 0.15) {
        return 28;
    }
    if (med(2, 5) - med(0, 5)).abs() > 1.0_f64.max(med(0, 5) * 0.20) {
        return 29;
    }
    let noise = stats[0][0].1.max(stats[1][0].1).max(stats[2][0].1);
    let gain = (a.min(r) - b) / a.min(r) * 100.0;
    if !gain.is_finite() {
        return -1;
    }
    if gain < 10.0 || a.min(r) - b < 0.25_f64.max(noise * 4.0) {
        return 30;
    }
    *improvement = gain;
    0
}

unsafe fn compare_general(
    baseline: *const PerformanceSample,
    baseline_count: u32,
    candidate: *const PerformanceSample,
    candidate_count: u32,
    reference: *const PerformanceSample,
    reference_count: u32,
    improvement: *mut f64,
) -> i32 {
    if improvement.is_null() || !improvement.is_aligned() {
        return -1;
    }
    *improvement = 0.0;
    let (Some(baseline), Some(candidate), Some(reference)) = (
        samples(baseline, baseline_count),
        samples(candidate, candidate_count),
        samples(reference, reference_count),
    ) else {
        return -1;
    };
    for window in [baseline, candidate, reference] {
        let blocker = window_blocker(window);
        if blocker != 0 {
            return blocker;
        }
    }
    if baseline[baseline.len() - 1].ticks >= candidate[0].ticks
        || candidate[candidate.len() - 1].ticks >= reference[0].ticks
    {
        return 15;
    }
    if !workload_equal(&baseline[0], &candidate[0]) || !workload_equal(&baseline[0], &reference[0])
    {
        return 16;
    }
    let mut stats = [[(0.0, 0.0); 6]; 3];
    for (w, window) in [baseline, candidate, reference].iter().enumerate() {
        for (m, stat) in stats[w].iter_mut().enumerate() {
            *stat = statistics(window, m);
            if !stat.0.is_finite() || !stat.1.is_finite() {
                return -1;
            }
        }
    }
    performance_result(&stats, &mut *improvement)
}
