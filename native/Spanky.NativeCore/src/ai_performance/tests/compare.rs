use super::super::compare::{performance_result, spanky_ai_performance_compare};
use super::super::PerformanceSample;
use super::{units, window_at, TEN_SECONDS};

fn compare(
    baseline: &[PerformanceSample],
    candidate: &[PerformanceSample],
    reference: &[PerformanceSample],
) -> (i32, f64) {
    let mut improvement = -1.0;
    let result = unsafe {
        spanky_ai_performance_compare(
            baseline.as_ptr(),
            baseline.len() as u32,
            candidate.as_ptr(),
            candidate.len() as u32,
            reference.as_ptr(),
            reference.len() as u32,
            &mut improvement,
        )
    };
    (result, improvement)
}

#[test]
fn compare_accepts_a_clean_reference_window_and_reports_the_gain() {
    let workload = units("game");
    let baseline = window_at(&workload, 0, 8, 10.0, 20.0);
    let candidate = window_at(&workload, 1_000 * TEN_SECONDS, 8, 7.5, 20.0);
    let reference = window_at(&workload, 2_000 * TEN_SECONDS, 8, 10.0, 20.0);
    assert_eq!(compare(&baseline, &candidate, &reference), (0, 25.0));
}

#[test]
fn compare_dispatches_windows_above_sixteen_to_the_general_path() {
    let workload = units("game");
    let baseline = window_at(&workload, 0, 17, 10.0, 20.0);
    let candidate = window_at(&workload, 1_000 * TEN_SECONDS, 17, 7.5, 20.0);
    let reference = window_at(&workload, 2_000 * TEN_SECONDS, 17, 10.0, 20.0);
    assert_eq!(compare(&baseline, &candidate, &reference), (0, 25.0));
}

#[test]
fn compare_rejects_overlapping_windows_and_a_changed_workload() {
    let workload = units("game");
    let baseline = window_at(&workload, 0, 8, 10.0, 20.0);
    let overlapping = window_at(&workload, 5 * TEN_SECONDS, 8, 10.0, 20.0);
    let reference = window_at(&workload, 2_000 * TEN_SECONDS, 8, 10.0, 20.0);
    assert_eq!(compare(&baseline, &overlapping, &reference).0, 15);

    let candidate = window_at(&workload, 1_000 * TEN_SECONDS, 8, 10.0, 20.0);
    let other = units("browser");
    let changed = window_at(&other, 2_000 * TEN_SECONDS, 8, 10.0, 20.0);
    assert_eq!(compare(&baseline, &candidate, &changed).0, 16);
}

#[test]
fn compare_rejects_a_regressed_candidate_cpu() {
    let workload = units("game");
    let baseline = window_at(&workload, 0, 8, 10.0, 20.0);
    let mut candidate = window_at(&workload, 1_000 * TEN_SECONDS, 8, 7.5, 20.0);
    for sample in &mut candidate {
        sample.cpu = 30.0;
    }
    let reference = window_at(&workload, 2_000 * TEN_SECONDS, 8, 10.0, 20.0);
    assert_eq!(compare(&baseline, &candidate, &reference).0, 22);
}

#[test]
fn compare_rejects_a_changed_foreground_workload() {
    let workload = units("game");
    let baseline = window_at(&workload, 0, 8, 10.0, 20.0);
    let mut candidate = window_at(&workload, 1_000 * TEN_SECONDS, 8, 7.5, 20.0);
    for sample in &mut candidate {
        sample.foreground = 8.0;
    }
    let reference = window_at(&workload, 2_000 * TEN_SECONDS, 8, 10.0, 20.0);
    assert_eq!(compare(&baseline, &candidate, &reference).0, 21);
}

#[test]
fn performance_result_requires_a_ten_percent_gain_over_noise() {
    let mut stats = [[(10.0, 0.0); 6]; 3];
    stats[1][0] = (9.5, 0.0);
    let mut improvement = 0.0;
    assert_eq!(performance_result(&stats, &mut improvement), 30);
    assert_eq!(improvement, 0.0);

    stats[1][0] = (7.5, 0.0);
    assert_eq!(performance_result(&stats, &mut improvement), 0);
    assert_eq!(improvement, 25.0);
}

#[test]
fn performance_result_rejects_a_reference_that_did_not_recover() {
    let mut stats = [[(10.0, 0.0); 6]; 3];
    stats[1][0] = (7.5, 0.0);
    stats[2][0] = (12.0, 0.0);
    let mut improvement = 0.0;
    assert_eq!(performance_result(&stats, &mut improvement), 26);
}
