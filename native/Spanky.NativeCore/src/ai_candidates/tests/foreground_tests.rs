use super::super::foreground::*;

fn snapshot(
    observed: i64,
    window: i64,
    round_trip: f64,
    pid: i32,
    present: u8,
    round_trip_present: u8,
) -> ForegroundResponseSnapshot {
    ForegroundResponseSnapshot {
        observed_ticks: observed,
        window_handle: window,
        round_trip_ms: round_trip,
        foreground_pid: pid,
        present,
        round_trip_present,
    }
}

fn window(
    total: f64,
    minimum: f64,
    maximum: f64,
    handle: i64,
    count: i32,
) -> ForegroundResponseWindow {
    ForegroundResponseWindow {
        total_ms: total,
        minimum_ms: minimum,
        maximum_ms: maximum,
        last_updated_ticks: 0,
        window_handle: handle,
        count,
    }
}

fn response_window(
    total: f64,
    minimum: f64,
    maximum: f64,
    last_updated: i64,
    handle: i64,
    count: i32,
) -> ForegroundResponseWindow {
    ForegroundResponseWindow {
        total_ms: total,
        minimum_ms: minimum,
        maximum_ms: maximum,
        last_updated_ticks: last_updated,
        window_handle: handle,
        count,
    }
}

#[test]
fn foreground_response_dates_stay_inside_the_dotnet_range() {
    assert!(foreground_response_date(0));
    assert!(foreground_response_date(3_155_378_975_999_999_999));
    assert!(!foreground_response_date(3_155_378_976_000_000_000));
    assert!(!foreground_response_date(-1));
}

#[test]
fn the_response_window_average_and_stability() {
    assert!(foreground_response_average(&window(0.0, 0.0, 0.0, 1, 0)).is_nan());
    assert_eq!(
        foreground_response_average(&window(20.0, 10.0, 10.0, 1, 2)),
        10.0
    );

    // One sample is not a stable window, and neither is a zero handle.
    assert!(!foreground_response_stable(&window(10.0, 10.0, 10.0, 1, 1)));
    assert!(!foreground_response_stable(&window(20.0, 10.0, 10.0, 0, 2)));
    // Ten milliseconds of spread against a 10 ms average is stable.
    assert!(foreground_response_stable(&window(30.0, 10.0, 20.0, 1, 2)));
    // A spread wider than the larger of 12 ms and 1.5× the average is not.
    assert!(!foreground_response_stable(&window(20.0, 0.0, 30.0, 1, 2)));
}

#[test]
fn a_regression_needs_a_significant_slowdown() {
    let baseline = window(20.0, 10.0, 10.0, 1, 2);
    // 20 ms against a 10 ms baseline is inside 10 + max(15, 20).
    assert!(!foreground_response_regressed(
        &baseline,
        &window(40.0, 20.0, 20.0, 1, 2)
    ));
    // 31 ms is not.
    assert!(foreground_response_regressed(
        &baseline,
        &window(62.0, 31.0, 31.0, 1, 2)
    ));
    // A baseline without samples cannot regress.
    assert!(!foreground_response_regressed(
        &window(0.0, 0.0, 0.0, 1, 0),
        &window(100.0, 50.0, 50.0, 1, 2)
    ));
}

#[test]
fn a_recent_sample_must_sit_inside_its_phase_and_window() {
    let phase = 1_000_000_000;
    let now = phase + 500_000_000;
    let sample = snapshot(phase + 1_000, 42, 5.0, 7, 1, 1);

    assert!(foreground_response_recent(&sample, 7, phase, now));
    // Another process, or a sample from before the phase, is not recent.
    assert!(!foreground_response_recent(&sample, 8, phase, now));
    assert!(!foreground_response_recent(&sample, 7, phase + 2_000, now));
    // A sample older than 65 seconds is stale even inside the phase.
    assert!(!foreground_response_recent(
        &sample,
        7,
        phase,
        phase + 651_000_000
    ));
    // An absent sample is never recent.
    assert!(!foreground_response_recent(
        &snapshot(phase + 1_000, 42, 5.0, 7, 0, 1),
        7,
        phase,
        now
    ));
}

#[test]
fn a_fresh_sample_also_needs_a_bounded_round_trip() {
    let phase = 1_000_000_000;
    let now = phase + 500_000_000;

    assert!(foreground_response_fresh(
        &snapshot(phase + 1_000, 42, 5.0, 7, 1, 1),
        7,
        phase,
        now
    ));
    // A missing round trip, or one outside the bound, is not fresh.
    assert!(!foreground_response_fresh(
        &snapshot(phase + 1_000, 42, 5.0, 7, 1, 0),
        7,
        phase,
        now
    ));
    assert!(!foreground_response_fresh(
        &snapshot(phase + 1_000, 42, 80.5, 7, 1, 1),
        7,
        phase,
        now
    ));
    assert!(!foreground_response_fresh(
        &snapshot(phase + 1_000, 0, 5.0, 7, 1, 1),
        7,
        phase,
        now
    ));
}

#[test]
fn the_sample_queries_answer_fresh_switched_and_invalid() {
    let phase = 1_000_000_000;
    let now = phase + 500_000_000;
    let sample = snapshot(phase + 1_000, 42, 5.0, 7, 1, 1);

    // SAFETY: the sample outlives every call and the reason buffer is empty.
    unsafe {
        assert_eq!(
            spanky_ai_foreground_response_sample(
                0,
                &sample,
                7,
                42,
                phase,
                now,
                std::ptr::null(),
                0
            ),
            1
        );
        // Query 2 reports a window that changed under the caller.
        assert_eq!(
            spanky_ai_foreground_response_sample(
                2,
                &sample,
                7,
                99,
                phase,
                now,
                std::ptr::null(),
                0
            ),
            1
        );
        assert_eq!(
            spanky_ai_foreground_response_sample(
                2,
                &sample,
                7,
                42,
                phase,
                now,
                std::ptr::null(),
                0
            ),
            0
        );
        // An unknown query and a null sample are refusals.
        assert_eq!(
            spanky_ai_foreground_response_sample(
                4,
                &sample,
                7,
                42,
                phase,
                now,
                std::ptr::null(),
                0
            ),
            -1
        );
        assert_eq!(
            spanky_ai_foreground_response_sample(
                0,
                std::ptr::null(),
                7,
                42,
                phase,
                now,
                std::ptr::null(),
                0
            ),
            -1
        );
    }
}

#[test]
fn foreground_response_add_folds_a_continued_sample() {
    let now = 500_000_000_000;
    let phase_since = now - 10_000_000;
    let empty = response_window(0.0, 0.0, 0.0, 0, 0, 0);
    let first = snapshot(now - 5_000_000, 42, 10.0, 7, 1, 1);
    let mut output = empty;

    // SAFETY: every pointer refers to a live local of the right type.
    let status = unsafe {
        spanky_ai_foreground_response_add(&empty, &first, 7, phase_since, now, &mut output)
    };
    assert_eq!(status, 1);
    assert_eq!(output.count, 1);
    assert_eq!(output.total_ms, 10.0);
    assert_eq!(output.minimum_ms, 10.0);
    assert_eq!(output.maximum_ms, 10.0);
    assert_eq!(output.last_updated_ticks, now - 5_000_000);
    assert_eq!(output.window_handle, 42);

    let second = snapshot(now - 4_000_000, 42, 30.0, 7, 1, 1);
    let mut folded = output;
    // SAFETY: as above; the folded window is read and written as locals.
    let status = unsafe {
        spanky_ai_foreground_response_add(&output, &second, 7, phase_since, now, &mut folded)
    };
    assert_eq!(status, 1);
    assert_eq!(folded.count, 2);
    assert_eq!(folded.total_ms, 40.0);
    assert_eq!(folded.minimum_ms, 10.0);
    assert_eq!(folded.maximum_ms, 30.0);
}

#[test]
fn foreground_response_add_refuses_unusable_and_skips_unrelated_samples() {
    let now = 500_000_000_000;
    let phase_since = now - 10_000_000;
    let empty = response_window(0.0, 0.0, 0.0, 0, 0, 0);
    let fresh = snapshot(now - 5_000_000, 42, 10.0, 7, 1, 1);
    let mut output = empty;

    // SAFETY: null pointers are refused before any dereference; the live
    // windows and samples below outlive the calls.
    unsafe {
        assert_eq!(
            spanky_ai_foreground_response_add(
                std::ptr::null(),
                &fresh,
                7,
                phase_since,
                now,
                &mut output
            ),
            -1
        );
        // A snapshot flag outside 0/1 is not a valid ABI shape.
        let mut broken = fresh;
        broken.present = 2;
        assert_eq!(
            spanky_ai_foreground_response_add(&empty, &broken, 7, phase_since, now, &mut output),
            -1
        );
        // Another process, an equal tick and a new window are skipped.
        assert_eq!(
            spanky_ai_foreground_response_add(&empty, &fresh, 8, phase_since, now, &mut output),
            0
        );
        let same_tick = response_window(10.0, 10.0, 10.0, now - 5_000_000, 42, 1);
        assert_eq!(
            spanky_ai_foreground_response_add(&same_tick, &fresh, 7, phase_since, now, &mut output),
            0
        );
        let switched = response_window(10.0, 10.0, 10.0, now - 6_000_000, 99, 1);
        assert_eq!(
            spanky_ai_foreground_response_add(&switched, &fresh, 7, phase_since, now, &mut output),
            0
        );
        // The same window more than 1_000_000_000 ticks later is a new window.
        let far = response_window(10.0, 10.0, 10.0, now - 1_100_000_000, 42, 1);
        assert_eq!(
            spanky_ai_foreground_response_add(&far, &fresh, 7, phase_since, now, &mut output),
            0
        );
    }
    assert_eq!(output.count, 0);
}
