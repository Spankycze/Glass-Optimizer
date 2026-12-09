use super::*;

const TICKS_PER_SECOND: i64 = 10_000_000;

/// Every gate reads a NUL-terminated UTF-16 buffer, so the terminator is part
/// of the fixture and never of the compared text.
fn units(value: &str) -> Vec<u16> {
    value.encode_utf16().chain(std::iter::once(0)).collect()
}

fn can_retry(blocker: &[u16], phase_retries: i32, trial_retries: i32) -> i32 {
    unsafe { spanky_ai_epp_window_can_retry(blocker.as_ptr(), phase_retries, trial_retries) }
}

#[test]
fn smart_learning_interval_uses_the_measured_and_cached_cadences() {
    assert_eq!(smart_learning_interval(0, 3), 5 * TICKS_PER_SECOND);
    assert_eq!(smart_learning_interval(0, 4), 5 * TICKS_PER_SECOND);
    assert_eq!(smart_learning_interval(0, 2), 8 * TICKS_PER_SECOND);
    assert_eq!(smart_learning_interval(0, 1), 10 * TICKS_PER_SECOND);
    assert_eq!(smart_learning_interval(0, 0), 10 * TICKS_PER_SECOND);
    assert_eq!(smart_learning_interval(1, 4), 300 * TICKS_PER_SECOND);
    assert_eq!(smart_learning_interval(1, 1), 60 * TICKS_PER_SECOND);
    assert_eq!(smart_learning_interval(1, 2), 60 * TICKS_PER_SECOND);
    assert_eq!(smart_learning_interval(1, 3), 120 * TICKS_PER_SECOND);
    // 8b2a1d6: the retired query operation answers no interval at all, so the
    // caller fails closed instead of learning on an invented cadence.
    assert_eq!(smart_learning_interval(2, 4), -1);
    assert_eq!(smart_learning_interval(u32::MAX, 0), -1);
}

#[test]
fn smart_learning_is_due_on_the_first_sample_and_the_elapsed_interval() {
    // No previous tick means nothing to subtract from, so the first sample runs.
    assert_eq!(spanky_ai_smart_learning_due(0, 1, 0, 2, 2, 1_000), 1);
    let last = 1_000;
    let eight = 8 * TICKS_PER_SECOND;
    assert_eq!(
        spanky_ai_smart_learning_due(0, 1, last, 2, 2, last + eight - 1),
        0
    );
    assert_eq!(
        spanky_ai_smart_learning_due(0, 1, last, 2, 2, last + eight),
        1
    );
}

#[test]
fn smart_learning_is_due_at_once_when_the_measured_workload_changes() {
    // A learned window belongs to one workload: a different workload needs a
    // fresh measurement even inside the interval, the same one must wait.
    let last = 5 * TICKS_PER_SECOND;
    assert_eq!(spanky_ai_smart_learning_due(0, 1, last, 1, 2, last + 1), 1);
    assert_eq!(spanky_ai_smart_learning_due(0, 1, last, 2, 2, last + 1), 0);
    // The cached query reads the workload, so a change alone is not enough.
    let cached_last = 20 * TICKS_PER_SECOND;
    assert_eq!(
        spanky_ai_smart_learning_due(1, 1, cached_last, 1, 2, cached_last + 1),
        0
    );
}

#[test]
fn smart_learning_cached_query_waits_for_a_dirty_interval_or_a_clock_reset() {
    let last = 20 * TICKS_PER_SECOND;
    let five_minutes = 300 * TICKS_PER_SECOND;
    // A clean cache (dirty 0) never relearns inside the cached cadence.
    assert_eq!(
        spanky_ai_smart_learning_due(1, 0, last, 4, 4, last + five_minutes),
        0
    );
    assert_eq!(
        spanky_ai_smart_learning_due(1, 1, last, 4, 4, last + five_minutes - 1),
        0
    );
    assert_eq!(
        spanky_ai_smart_learning_due(1, 1, last, 4, 4, last + five_minutes),
        1
    );
    // A clock that moved backwards is treated as a reset, not as a long wait.
    assert_eq!(spanky_ai_smart_learning_due(1, 1, last, 4, 4, last - 1), 1);
}

#[test]
fn smart_learning_rejects_an_unknown_query_or_dirty_flag() {
    assert_eq!(spanky_ai_smart_learning_due(2, 1, 0, 0, 0, 1_000), -1);
    assert_eq!(spanky_ai_smart_learning_due(0, 2, 0, 0, 0, 1_000), -1);
    assert_eq!(spanky_ai_smart_learning_due(1, 2, 0, 0, 0, 1_000), -1);
}

#[test]
fn epp_window_retries_only_the_noise_and_workload_change_blockers() {
    for reason in [
        "Measurements too noisy",
        "Insufficient observation window",
        "Duplicate/out-of-order/gapped measurements",
        // 4c8ff5b: an app switch inside the window ruins the window, not the
        // whole trial; thermal, invalid-sample and plan-change reasons stay
        // non-retryable.
        "Workload changed within window",
    ] {
        assert_eq!(can_retry(&units(reason), 0, 0), 1, "{reason}");
    }
    for reason in [
        "Thermal throttling",
        "Invalid samples",
        "Plan changed",
        "workload changed within window",
        "Workload changed within window ",
    ] {
        assert_eq!(can_retry(&units(reason), 0, 0), 0, "{reason}");
    }
}

#[test]
fn epp_window_retry_stops_at_the_phase_and_trial_budgets() {
    let reason = units("Workload changed within window");
    assert_eq!(can_retry(&reason, 1, 0), 1);
    assert_eq!(can_retry(&reason, 0, 2), 1);
    assert_eq!(can_retry(&reason, 2, 0), 0);
    assert_eq!(can_retry(&reason, -1, 0), 0);
    assert_eq!(can_retry(&reason, 0, 3), 0);
    assert_eq!(can_retry(&reason, 0, -1), 0);
}

#[test]
fn epp_window_retry_refuses_a_blocker_it_cannot_read() {
    assert_eq!(
        unsafe { spanky_ai_epp_window_can_retry(std::ptr::null(), 0, 0) },
        0
    );
    let known = units("Workload changed within window");
    let unaligned = (known.as_ptr() as *const u8).wrapping_add(1) as *const u16;
    assert_eq!(
        unsafe { spanky_ai_epp_window_can_retry(unaligned, 0, 0) },
        0
    );
    // A known prefix that runs past the cap has no terminator and is refused.
    let capped: Vec<u16> = "Measurements too noisy"
        .encode_utf16()
        .chain(std::iter::repeat(b'a' as u16))
        .take(MAX_TEXT_UNITS)
        .collect();
    assert_eq!(can_retry(&capped, 0, 0), 0);
    // A lone high surrogate cannot be rendered as text, so it never matches.
    let lone_surrogate = [0xd800u16, 0];
    assert_eq!(can_retry(&lone_surrogate, 0, 0), 0);
}

#[test]
fn tweak_elapsed_gate_needs_a_readable_clock_and_positive_frequency() {
    let frequency = 100 * TICKS_PER_SECOND;
    let since = 1_000;
    assert_eq!(
        spanky_ai_tweak_has_elapsed(since, since + frequency, frequency, 1.0),
        1
    );
    assert_eq!(
        spanky_ai_tweak_has_elapsed(since, since + frequency - 1, frequency, 1.0),
        0
    );
    assert_eq!(spanky_ai_tweak_has_elapsed(since, since, frequency, 5.0), 0);
    assert_eq!(spanky_ai_tweak_has_elapsed(0, since, frequency, 0.0), 0);
    assert_eq!(spanky_ai_tweak_has_elapsed(-1, since, frequency, 0.0), 0);
    assert_eq!(
        spanky_ai_tweak_has_elapsed(since, since - 1, frequency, 0.0),
        0
    );
    assert_eq!(
        spanky_ai_tweak_has_elapsed(since, since + frequency, 0, 0.0),
        0
    );
    assert_eq!(
        spanky_ai_tweak_has_elapsed(since, since + frequency, -1, 0.0),
        0
    );
    assert_eq!(
        spanky_ai_tweak_has_elapsed(since, since + frequency, frequency, -0.1),
        0
    );
}

#[test]
fn tweak_queue_gate_allows_the_first_entry_and_then_needs_five_seconds() {
    let frequency = 100 * TICKS_PER_SECOND;
    assert_eq!(spanky_ai_tweak_may_queue(0, 1, frequency), 1);
    assert_eq!(spanky_ai_tweak_may_queue(0, 0, frequency), 0);
    assert_eq!(spanky_ai_tweak_may_queue(0, 1, 0), 0);
    let last = 1_000;
    let five = 5 * frequency;
    assert_eq!(
        spanky_ai_tweak_may_queue(last, last + five - 1, frequency),
        0
    );
    assert_eq!(spanky_ai_tweak_may_queue(last, last + five, frequency), 1);
}

#[test]
fn logical_core_streak_counts_only_a_busy_core_under_a_calm_total() {
    assert_eq!(spanky_ai_logical_core_next_streak(0, 92.0, 74.9), 1);
    assert_eq!(spanky_ai_logical_core_next_streak(1, 100.0, 0.0), 2);
    assert_eq!(spanky_ai_logical_core_next_streak(2, 99.0, 10.0), 3);
    assert_eq!(spanky_ai_logical_core_next_streak(3, 99.0, 10.0), 3);
    // A stale or negative counter restarts the streak instead of continuing it.
    assert_eq!(spanky_ai_logical_core_next_streak(-7, 95.0, 10.0), 1);
}

#[test]
fn logical_core_streak_discards_missing_and_impossible_samples() {
    // df0455a: an absent or corrupt peak is NaN, which is not a busy core.
    for (peak, overall) in [
        (f64::NAN, 10.0),
        (95.0, f64::NAN),
        (f64::INFINITY, 10.0),
        (95.0, f64::INFINITY),
        (91.9, 10.0),
        (100.1, 10.0),
        (95.0, -0.1),
        (95.0, 75.0),
    ] {
        assert_eq!(
            spanky_ai_logical_core_next_streak(2, peak, overall),
            0,
            "peak {peak} overall {overall}"
        );
    }
}

#[test]
fn logical_core_is_sustained_only_from_three_samples() {
    assert_eq!(spanky_ai_logical_core_is_sustained(2), 0);
    assert_eq!(spanky_ai_logical_core_is_sustained(3), 1);
    assert_eq!(spanky_ai_logical_core_is_sustained(-1), 0);
}
