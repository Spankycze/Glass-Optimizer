use super::super::samples::{
    sample_blocker, spanky_ai_performance_window_blocker, window_blocker, window_blocker_prefix,
};
use super::super::{PerformanceSample, MAX_SAMPLES, TICKS_PER_SECOND};
use super::{sample, units, window_at};

#[test]
fn sample_blocker_reports_each_gate_in_order() {
    let workload = units("game");
    let valid = sample(&workload, 0, 10.0, 20.0);
    assert_eq!(sample_blocker(&valid), 0);

    let mut broken = sample(&workload, 0, 10.0, 20.0);
    broken.valid = 0;
    assert_eq!(sample_blocker(&broken), 1);

    broken = sample(&workload, 0, 10.0, 20.0);
    broken.workload_len = 0;
    assert_eq!(sample_blocker(&broken), 2);

    broken = sample(&workload, 0, 10.0, f64::NAN);
    assert_eq!(sample_blocker(&broken), 3);

    broken = sample(&workload, 0, f64::NAN, 20.0);
    assert_eq!(sample_blocker(&broken), 3);

    broken = sample(&workload, 0, 10.0, 40.0);
    assert_eq!(sample_blocker(&broken), 4);

    broken = sample(&workload, 0, 10.0, 20.0);
    broken.temperature_present = 0;
    assert_eq!(sample_blocker(&broken), 5);

    broken = sample(&workload, 0, 10.0, 20.0);
    broken.temperature = -11.0;
    assert_eq!(sample_blocker(&broken), 5);

    broken = sample(&workload, 0, 10.0, 20.0);
    broken.temperature = 75.0;
    assert_eq!(sample_blocker(&broken), 6);

    broken = sample(&workload, 0, 10.0, 20.0);
    broken.delay = -1.0;
    assert_eq!(sample_blocker(&broken), 3);

    // The low end of the CPU range is a refusal too, not only the high one.
    broken = sample(&workload, 0, 10.0, 0.4);
    assert_eq!(sample_blocker(&broken), 4);

    broken = sample(&workload, 0, 10.0, 20.0);
    broken.temperature = 126.0;
    assert_eq!(sample_blocker(&broken), 5);
}

#[test]
fn window_blocker_reports_length_span_validity_cadence_and_workload() {
    let workload = units("game");
    let short = window_at(&workload, 0, 5, 10.0, 20.0);
    assert_eq!(unsafe { window_blocker(&short) }, 10);

    let narrow: Vec<PerformanceSample> = (0..6)
        .map(|index| sample(&workload, index * 4 * TICKS_PER_SECOND, 10.0, 20.0))
        .collect();
    assert_eq!(unsafe { window_blocker(&narrow) }, 10);

    let mut invalid = window_at(&workload, 0, 6, 10.0, 20.0);
    invalid[2].memory = 0.0;
    assert_eq!(unsafe { window_blocker(&invalid) }, 11);

    let mut wide = window_at(&workload, 0, 6, 10.0, 20.0);
    wide[3].ticks += 40 * TICKS_PER_SECOND;
    assert_eq!(unsafe { window_blocker(&wide) }, 12);

    let mut changed = window_at(&workload, 0, 6, 10.0, 20.0);
    let other = units("browser");
    changed[4].workload = other.as_ptr();
    changed[4].workload_len = other.len() as u32;
    assert_eq!(unsafe { window_blocker(&changed) }, 13);
}

#[test]
fn window_blocker_rejects_a_noisy_fixed_work_window() {
    let workload = units("game");
    let mut window = window_at(&workload, 0, 6, 10.0, 20.0);
    for (index, sample) in window.iter_mut().enumerate() {
        sample.fixed_work = if index % 2 == 0 { 10.0 } else { 12.0 };
    }
    assert_eq!(unsafe { window_blocker(&window) }, 14);
    assert_ne!(unsafe { window_blocker_prefix(&window) }, 14);
}

#[test]
fn performance_window_blocker_guards_the_ffi_boundary() {
    let workload = units("game");
    let window = window_at(&workload, 0, 6, 10.0, 20.0);
    assert_eq!(
        unsafe { spanky_ai_performance_window_blocker(window.as_ptr(), 6) },
        0
    );
    assert_eq!(
        unsafe { spanky_ai_performance_window_blocker(std::ptr::null(), 1) },
        -1
    );
    assert_eq!(
        unsafe { spanky_ai_performance_window_blocker(window.as_ptr(), MAX_SAMPLES as u32 + 1) },
        -1
    );

    let mut untrusted = window_at(&workload, 0, 6, 10.0, 20.0);
    untrusted[0].ticks = -1;
    assert_eq!(
        unsafe { spanky_ai_performance_window_blocker(untrusted.as_ptr(), 6) },
        -1
    );
}
