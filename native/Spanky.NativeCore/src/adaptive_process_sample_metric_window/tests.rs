use super::*;

fn sample() -> MetricSample {
    MetricSample {
        wall_ms: 10.0,
        allocated_b: 1024,
        process_count: 4,
        thread_count: 8,
        native_name_reads: 3,
        reused_names: 1,
        native_working_set_reads: 2,
        cache_hits: 1,
        refreshed: 0,
        duplicate_candidates_skipped: 0,
        native_cpu_read_attempts: 4,
        cpu_access_denied: 1,
        suppressed_denied_cpu_reads: 3,
    }
}

#[test]
fn add_rejects_each_invalid_sample() {
    let mut window = MetricWindow::default();
    let cases: [fn(&mut MetricSample); 14] = [
        |s| s.wall_ms = f64::NAN,
        |s| s.wall_ms = f64::INFINITY,
        |s| s.wall_ms = -1.0,
        |s| s.allocated_b = -1,
        |s| s.process_count = -1,
        |s| s.thread_count = -1,
        |s| s.native_name_reads = -1,
        |s| s.reused_names = -1,
        |s| s.native_working_set_reads = -1,
        |s| s.cache_hits = -1,
        |s| s.refreshed = 2,
        |s| s.duplicate_candidates_skipped = -1,
        |s| s.native_cpu_read_attempts = -1,
        |s| s.cpu_access_denied = -1,
    ];
    for break_sample in cases {
        let mut broken = sample();
        break_sample(&mut broken);
        assert!(!window.add(broken));
    }
    let mut denied = sample();
    denied.suppressed_denied_cpu_reads = -1;
    assert!(!window.add(denied));
    assert_eq!(window.scans, 0);
}

#[test]
fn add_accumulates_bounds_and_refreshes() {
    let mut window = MetricWindow::default();
    assert!(window.add(sample()));
    let mut second = sample();
    second.wall_ms = 4.0;
    second.allocated_b = 2048;
    second.refreshed = 1;
    assert!(window.add(second));
    let snapshot = window.read();
    assert_eq!(snapshot.scans, 2);
    assert_eq!(snapshot.min_ms, 4.0);
    assert_eq!(snapshot.max_ms, 10.0);
    assert_eq!(snapshot.mean_ms, 7.0);
    assert_eq!(snapshot.max_allocated_b, 2048);
    assert_eq!(snapshot.working_set_refreshes, 1);
    assert_eq!(snapshot.reused_names, 2);
    assert_eq!(snapshot.cpu_access_denied, 2);
}

#[test]
fn empty_window_reads_default() {
    let snapshot = MetricWindow::default().read();
    assert_eq!(snapshot.scans, 0);
    assert_eq!(snapshot.mean_ms, 0.0);
    assert_eq!(snapshot.min_ms, 0.0);
}

#[test]
fn first_scan_defines_the_minimum() {
    let mut window = MetricWindow::default();
    let mut only = sample();
    only.wall_ms = 42.0;
    assert!(window.add(only));
    let snapshot = window.read();
    assert_eq!(snapshot.min_ms, 42.0);
    assert_eq!(snapshot.max_ms, 42.0);
    assert_eq!(snapshot.mean_ms, 42.0);
}
