use std::time::Duration;

use super::sampling::SampleMetrics;
use super::status::round_to;
use crate::adaptive_power_types::ProcessSample;

fn sample(processes: i32, threads: i32) -> ProcessSample {
    ProcessSample {
        process_count: processes,
        thread_count: threads,
        ..ProcessSample::default()
    }
}

#[test]
fn round_to_keeps_half_to_even_and_passes_non_finite_values_through() {
    assert_eq!(round_to(2.5, 0), 2.0);
    assert_eq!(round_to(3.5, 0), 4.0);
    assert_eq!(round_to(1.25, 1), 1.2);
    assert_eq!(round_to(1.35, 1), 1.4);
    assert_eq!(round_to(12.3456, 2), 12.35);
    assert_eq!(round_to(-2.5, 0), -2.0);
    assert!(round_to(f64::NAN, 1).is_nan());
    assert_eq!(round_to(f64::INFINITY, 1), f64::INFINITY);
    assert_eq!(round_to(f64::NEG_INFINITY, 1), f64::NEG_INFINITY);
}

#[test]
fn sample_metrics_accumulate_peaks_and_means() {
    let mut metrics = SampleMetrics {
        cache_reuses: 3,
        ..SampleMetrics::default()
    };
    metrics.add(&sample(4, 10), Duration::from_millis(2));
    metrics.add(&sample(8, 30), Duration::from_millis(6));

    assert_eq!(metrics.scans, 2);
    assert_eq!(metrics.process_total, 12);
    assert_eq!(metrics.thread_total, 40);
    assert_eq!(metrics.max_processes, 8);
    assert_eq!(metrics.max_threads, 30);
    assert_eq!(metrics.elapsed_ms_total, 8.0);
    assert_eq!(metrics.max_elapsed_ms, 6.0);
}

#[test]
fn the_summary_reports_means_flags_and_resets_the_metrics() {
    let mut metrics = SampleMetrics {
        cache_reuses: 5,
        ..SampleMetrics::default()
    };
    metrics.add(&sample(4, 10), Duration::from_millis(2));
    metrics.add(&sample(8, 30), Duration::from_millis(4));

    let verified = metrics.take_summary(true, true);
    assert!(
        verified.starts_with("Sběr procesů 2× (cache 5×)"),
        "{verified}"
    );
    assert!(verified.contains("průměr 3.00 ms"), "{verified}");
    assert!(
        verified.contains("vlákna průměr 20.0, max 30"),
        "{verified}"
    );
    assert!(verified.contains("procesů průměr 6.0, max 8"), "{verified}");
    assert!(verified.contains("CPU okno ověřené"), "{verified}");
    assert!(verified.contains("pokrytí dostatečné"), "{verified}");

    // Souhrn resetuje akumulátor pro další okno.
    assert_eq!(metrics.scans, 0);
    assert_eq!(metrics.cache_reuses, 0);
    assert_eq!(metrics.process_total, 0);
    assert_eq!(metrics.elapsed_ms_total, 0.0);

    metrics.add(&sample(2, 4), Duration::from_millis(10));
    let unverified = metrics.take_summary(false, false);
    assert!(unverified.contains("CPU okno nový základ"), "{unverified}");
    assert!(unverified.contains("pokrytí neúplné"), "{unverified}");
}

#[test]
fn an_empty_window_still_reports_one_scan() {
    let mut metrics = SampleMetrics::default();
    let summary = metrics.take_summary(false, false);
    assert!(summary.starts_with("Sběr procesů 1×"), "{summary}");
    assert!(summary.contains("průměr 0.00 ms"), "{summary}");
}
