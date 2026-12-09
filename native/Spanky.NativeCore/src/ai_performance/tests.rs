use super::sampling::*;
use super::statistics::*;
use super::*;
use std::cmp::Ordering;

static WORKLOAD: [u16; 3] = [b'a' as u16, b'b' as u16, b'c' as u16];
static OTHER_WORKLOAD: [u16; 3] = [b'a' as u16, b'b' as u16, b'd' as u16];
static EMPTY_WORKLOAD: [u16; 0] = [];

fn sample(ticks: i64, workload: &'static [u16]) -> PerformanceSample {
    PerformanceSample {
        ticks,
        cpu: 10.0,
        memory: 500.0,
        delay: 0.0,
        fixed_work: 100.0,
        foreground: 5.0,
        temperature: 50.0,
        workload: workload.as_ptr(),
        workload_len: workload.len() as u32,
        valid: 1,
        temperature_present: 1,
    }
}

/// Six samples ten seconds apart, all acceptable.
fn clean_window() -> Vec<PerformanceSample> {
    (0..6)
        .map(|index| sample(index * 10 * TICKS_PER_SECOND, &WORKLOAD))
        .collect()
}

#[test]
fn the_published_sample_size_stays_pinned() {
    // Managed RustNativeCore.AiPerformanceEvidence mirrors this layout.
    assert_eq!(std::mem::size_of::<PerformanceSample>(), 72);
}

#[test]
fn datetimes_stay_inside_the_dotnet_range() {
    assert!(valid_datetime_ticks(0));
    assert!(valid_datetime_ticks(MAX_DATETIME_TICKS));
    assert!(!valid_datetime_ticks(-1));
    assert!(!valid_datetime_ticks(MAX_DATETIME_TICKS + 1));
}

#[test]
fn a_sample_is_blocked_by_the_first_thing_that_is_wrong() {
    let mut s = sample(0, &WORKLOAD);
    assert_eq!(sample_blocker(&s), 0);

    s.valid = 0;
    assert_eq!(sample_blocker(&s), 1);

    let s = sample(0, &EMPTY_WORKLOAD);
    assert_eq!(sample_blocker(&s), 2);

    for broken in [
        PerformanceSample {
            cpu: f64::NAN,
            ..sample(0, &WORKLOAD)
        },
        PerformanceSample {
            memory: 0.0,
            ..sample(0, &WORKLOAD)
        },
        PerformanceSample {
            delay: -0.1,
            ..sample(0, &WORKLOAD)
        },
        PerformanceSample {
            fixed_work: 0.0,
            ..sample(0, &WORKLOAD)
        },
        PerformanceSample {
            foreground: 0.05,
            ..sample(0, &WORKLOAD)
        },
    ] {
        assert_eq!(sample_blocker(&broken), 3);
    }

    // The CPU window is narrower than a percentage.
    assert_eq!(
        sample_blocker(&PerformanceSample {
            cpu: 0.4,
            ..sample(0, &WORKLOAD)
        }),
        4
    );
    assert_eq!(
        sample_blocker(&PerformanceSample {
            cpu: 35.1,
            ..sample(0, &WORKLOAD)
        }),
        4
    );

    assert_eq!(
        sample_blocker(&PerformanceSample {
            temperature_present: 0,
            ..sample(0, &WORKLOAD)
        }),
        5
    );
    assert_eq!(
        sample_blocker(&PerformanceSample {
            temperature: 125.1,
            ..sample(0, &WORKLOAD)
        }),
        5
    );
    // A hot machine is blocked even though the reading itself is valid.
    assert_eq!(
        sample_blocker(&PerformanceSample {
            temperature: 75.0,
            ..sample(0, &WORKLOAD)
        }),
        6
    );
}

#[test]
fn nan_sorts_before_every_number() {
    assert_eq!(number_order(&f64::NAN, &f64::NAN), Ordering::Equal);
    assert_eq!(number_order(&f64::NAN, &1.0), Ordering::Less);
    assert_eq!(number_order(&1.0, &f64::NAN), Ordering::Greater);
    assert_eq!(number_order(&1.0, &2.0), Ordering::Less);
    assert_eq!(number_order(&2.0, &1.0), Ordering::Greater);
    assert_eq!(number_order(&1.0, &1.0), Ordering::Equal);
}

#[test]
fn the_median_handles_odd_even_and_empty_windows() {
    assert!(median(&mut []).is_nan());
    assert_eq!(median(&mut [3.0, 1.0, 2.0]), 2.0);
    assert_eq!(median(&mut [4.0, 1.0, 3.0, 2.0]), 2.5);
    // A single NaN still sorts first, so it lands where the sort puts it.
    assert_eq!(median(&mut [1.0, f64::NAN, 3.0]), 1.0);
}

#[test]
fn the_median_absolute_deviation_uses_the_median_of_the_distances() {
    let (med, mad) = median_mad(&mut [1.0, 2.0, 3.0, 4.0, 5.0]);
    assert_eq!(med, 3.0);
    assert_eq!(mad, 1.0);

    let (med, mad) = median_mad(&mut [7.0, 7.0, 7.0]);
    assert_eq!((med, mad), (7.0, 0.0));
}

#[test]
fn the_window_statistics_read_the_named_metric() {
    let mut window = clean_window();
    window[0].cpu = 4.0;
    window[5].cpu = 6.0;
    // Index 1 is the CPU metric; the rest stay at their default.
    let (med, _) = statistics(&window, 1);
    assert_eq!(med, 10.0);

    // The same answer for a window past the stack buffer.
    let large: Vec<PerformanceSample> = (0..40).map(|index| sample(index, &WORKLOAD)).collect();
    let (med, mad) = statistics(&large, 0);
    assert_eq!((med, mad), (100.0, 0.0));
}

#[test]
fn a_window_is_noisy_when_its_work_varies() {
    assert!(!noisy(&clean_window()));

    let mut wild = clean_window();
    for (index, sample) in wild.iter_mut().enumerate() {
        sample.fixed_work = 100.0 * (index as f64 + 1.0);
    }
    assert!(noisy(&wild));
}

#[test]
fn workloads_compare_by_length_and_content() {
    let a = sample(0, &WORKLOAD);
    let b = sample(0, &WORKLOAD);
    let c = sample(0, &OTHER_WORKLOAD);
    let empty_a = sample(0, &EMPTY_WORKLOAD);
    let empty_b = sample(0, &EMPTY_WORKLOAD);

    // SAFETY: every workload pointer refers to a live static array.
    unsafe {
        assert!(workload_equal(&a, &b));
        assert!(!workload_equal(&a, &c));
        assert!(workload_equal(&empty_a, &empty_b));
        assert!(!workload_equal(&a, &empty_a));
    }
}

#[test]
fn a_clean_window_passes_every_blocker() {
    let window = clean_window();
    // SAFETY: the samples carry live workload pointers.
    unsafe {
        assert_eq!(window_blocker_prefix(&window), 0);
        assert_eq!(window_blocker(&window), 0);
    }
}

#[test]
fn a_window_needs_six_samples_over_twenty_five_seconds() {
    let short: Vec<PerformanceSample> = (0..5)
        .map(|index| sample(index * 10 * TICKS_PER_SECOND, &WORKLOAD))
        .collect();
    // SAFETY: the samples carry live workload pointers.
    unsafe {
        assert_eq!(window_blocker_prefix(&short), 10);
    }

    let mut tight = clean_window();
    for (index, sample) in tight.iter_mut().enumerate() {
        sample.ticks = index as i64 * TICKS_PER_SECOND;
    }
    // SAFETY: the samples carry live workload pointers.
    unsafe {
        assert_eq!(window_blocker_prefix(&tight), 10);
    }
}

#[test]
fn a_blocked_or_uneven_sample_stops_the_window() {
    let mut blocked = clean_window();
    blocked[3].valid = 0;
    // SAFETY: the samples carry live workload pointers.
    unsafe {
        assert_eq!(window_blocker_prefix(&blocked), 11);
    }

    // One gap that is too short, one that is too long.
    let mut uneven = clean_window();
    uneven[4].ticks = uneven[3].ticks + 4 * TICKS_PER_SECOND;
    uneven[5].ticks = uneven[4].ticks + 46 * TICKS_PER_SECOND;
    // SAFETY: the samples carry live workload pointers.
    unsafe {
        assert_eq!(window_blocker_prefix(&uneven), 12);
    }
}

#[test]
fn a_window_that_changed_workload_is_not_comparable() {
    let mut window = clean_window();
    window[2].workload = OTHER_WORKLOAD.as_ptr();
    // SAFETY: the samples carry live workload pointers.
    unsafe {
        assert_eq!(window_blocker_prefix(&window), 13);
    }
}

#[test]
fn a_noisy_window_is_the_last_blocker() {
    let mut window = clean_window();
    for (index, sample) in window.iter_mut().enumerate() {
        sample.fixed_work = 100.0 * (index as f64 + 1.0);
    }
    // SAFETY: the samples carry live workload pointers.
    unsafe {
        assert_eq!(window_blocker(&window), 14);
    }
}
