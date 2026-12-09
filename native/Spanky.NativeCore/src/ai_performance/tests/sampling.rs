use super::super::sampling::{
    spanky_ai_process_cpu, spanky_ai_sample_coverage, spanky_ai_sample_cpu,
    spanky_ai_sample_cpu_comparable, spanky_ai_sample_temperature, spanky_ai_sample_used_memory_mb,
};
use super::super::TICKS_PER_SECOND;
use super::TEN_SECONDS;

const MINUTE: i64 = 60 * TICKS_PER_SECOND;

#[test]
fn sample_cpu_and_process_cpu_report_nan_for_unwarmed_counters() {
    assert_eq!(spanky_ai_sample_cpu(1, 25, 0, 100, 0), 75.0);
    assert!(spanky_ai_sample_cpu(0, 25, 0, 100, 0).is_nan());
    assert!(spanky_ai_sample_cpu(1, 25, 0, 100, 100).is_nan());
    assert_eq!(
        spanky_ai_process_cpu(10 * TICKS_PER_SECOND, 10 * TICKS_PER_SECOND, 8),
        12.5
    );
    assert!(spanky_ai_process_cpu(0, 10 * TICKS_PER_SECOND, 8).is_nan());
    assert!(spanky_ai_process_cpu(10, 10, 0).is_nan());
}

#[test]
fn sample_coverage_orders_its_gates() {
    assert_eq!(spanky_ai_sample_coverage(1, 1, 1, 1, 1, 10.0, 10.0), 0);
    assert_eq!(spanky_ai_sample_coverage(0, 1, 1, 1, 1, 10.0, 10.0), 1);
    assert_eq!(spanky_ai_sample_coverage(1, 1, 0, 1, 1, 10.0, 10.0), 2);
    assert_eq!(spanky_ai_sample_coverage(1, 1, 1, 1, 1, 10.0, 2.0), 3);
    assert_eq!(spanky_ai_sample_coverage(1, 1, 1, 1, 0, 10.0, 10.0), 4);
    assert_eq!(spanky_ai_sample_coverage(2, 1, 1, 1, 1, 10.0, 10.0), -1);
}

#[test]
fn cpu_comparison_requires_a_fresh_monotonic_window() {
    assert_eq!(
        spanky_ai_sample_cpu_comparable(1, 1_000, 2_000, 1_000, 2_000, 100, 200),
        1
    );
    assert_eq!(
        spanky_ai_sample_cpu_comparable(1, 1_000, 1_000 + MINUTE + 1, 1_000, 2_000, 100, 200),
        0
    );
    assert_eq!(
        spanky_ai_sample_cpu_comparable(1, 1_000, 2_000, 1_000, 2_000, 200, 100),
        0
    );
    assert_eq!(
        spanky_ai_sample_cpu_comparable(2, 1_000, 2_000, 1_000, 2_000, 100, 200),
        -1
    );
}

#[test]
fn used_memory_reports_mebibytes_and_rejects_inconsistent_pairs() {
    let mut output = 0.0;
    assert_eq!(
        unsafe { spanky_ai_sample_used_memory_mb(4096 * 1_048_576, 2048 * 1_048_576, &mut output) },
        1
    );
    assert_eq!(output, 2048.0);
    assert_eq!(
        unsafe { spanky_ai_sample_used_memory_mb(4, 8, &mut output) },
        0
    );
    assert!(output.is_nan());
    assert_eq!(
        unsafe { spanky_ai_sample_used_memory_mb(8, 4, std::ptr::null_mut()) },
        -1
    );
}

#[test]
fn temperature_expires_after_thirty_seconds() {
    let mut output = 0.0;
    assert_eq!(
        unsafe { spanky_ai_sample_temperature(2 * TEN_SECONDS, 0, 1, 55.0, &mut output) },
        1
    );
    assert_eq!(output, 55.0);
    assert_eq!(
        unsafe { spanky_ai_sample_temperature(40 * TEN_SECONDS, 0, 1, 55.0, &mut output) },
        0
    );
    assert!(output.is_nan());
    assert_eq!(
        unsafe { spanky_ai_sample_temperature(1_000, 1_000, 0, 55.0, &mut output) },
        0
    );
    assert_eq!(
        unsafe { spanky_ai_sample_temperature(1_000, 1_000, 2, 55.0, &mut output) },
        -1
    );
}
