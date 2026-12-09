use super::*;

fn units(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(std::iter::once(0)).collect()
}

const SECOND: i64 = 10_000_000;

#[test]
fn the_learning_interval_follows_the_workload() {
    // Query 0 is the trial cadence; query 1 is the steady-state one.
    assert_eq!(smart_learning_interval(0, 3), 5 * SECOND);
    assert_eq!(smart_learning_interval(0, 4), 5 * SECOND);
    assert_eq!(smart_learning_interval(0, 2), 8 * SECOND);
    assert_eq!(smart_learning_interval(0, 1), 10 * SECOND);
    assert_eq!(smart_learning_interval(1, 4), 300 * SECOND);
    assert_eq!(smart_learning_interval(1, 1), 60 * SECOND);
    assert_eq!(smart_learning_interval(1, 2), 60 * SECOND);
    assert_eq!(smart_learning_interval(1, 3), 120 * SECOND);
    // An unknown query has no cadence at all.
    assert_eq!(smart_learning_interval(2, 0), -1);
}

#[test]
fn an_unknown_query_or_a_dirty_flag_beyond_one_is_refused() {
    assert_eq!(spanky_ai_smart_learning_due(2, 0, 0, 0, 0, 0), -1);
    assert_eq!(spanky_ai_smart_learning_due(0, 2, 0, 0, 0, 0), -1);
}

#[test]
fn the_steady_query_is_never_due_while_nothing_is_dirty() {
    assert_eq!(spanky_ai_smart_learning_due(1, 0, 1, 0, 0, i64::MAX), 0);
}

#[test]
fn a_first_learning_or_a_changed_workload_is_always_due() {
    // No previous run at all.
    assert_eq!(spanky_ai_smart_learning_due(0, 1, 0, 3, 3, SECOND), 1);
    // A trial that moved to another workload restarts its cadence.
    assert_eq!(spanky_ai_smart_learning_due(0, 1, 1, 3, 2, 1), 1);
    // A clock that went backwards counts as due rather than waiting forever.
    assert_eq!(spanky_ai_smart_learning_due(0, 1, 5 * SECOND, 2, 2, 1), 1);
}

#[test]
fn the_trial_cadence_waits_for_its_own_interval() {
    let last = 10 * SECOND;
    // One tick short of the five-second trial interval.
    assert_eq!(
        spanky_ai_smart_learning_due(0, 1, last, 3, 3, last + 5 * SECOND - 1),
        0
    );
    assert_eq!(
        spanky_ai_smart_learning_due(0, 1, last, 3, 3, last + 5 * SECOND),
        1
    );
}

#[test]
fn elapsed_time_needs_a_sane_window() {
    assert!(!has_elapsed(0, 10, SECOND, 1.0));
    assert!(!has_elapsed(10, 5, SECOND, 1.0));
    assert!(!has_elapsed(1, 10, 0, 1.0));
    assert!(!has_elapsed(1, 10, SECOND, -0.1));

    assert!(has_elapsed(1, 1 + SECOND, SECOND, 1.0));
    assert!(!has_elapsed(1, SECOND, SECOND, 1.0));
    // Half a frequency is below a one-second requirement.
    assert!(!has_elapsed(1, 1 + SECOND / 2, SECOND, 1.0));
}

#[test]
fn the_tweak_elapsed_export_mirrors_the_helper() {
    assert_eq!(spanky_ai_tweak_has_elapsed(1, 1 + SECOND, SECOND, 1.0), 1);
    assert_eq!(spanky_ai_tweak_has_elapsed(1, SECOND, SECOND, 1.0), 0);
}

#[test]
fn a_never_run_tweak_may_queue_immediately() {
    assert_eq!(spanky_ai_tweak_may_queue(0, SECOND, SECOND), 1);
    // Without a clock or a frequency there is nothing to admit.
    assert_eq!(spanky_ai_tweak_may_queue(0, 0, SECOND), 0);
    assert_eq!(spanky_ai_tweak_may_queue(0, SECOND, 0), 0);
    // Once it ran, the five-second floor applies.
    assert_eq!(spanky_ai_tweak_may_queue(1, 1 + 4 * SECOND, SECOND), 0);
    assert_eq!(spanky_ai_tweak_may_queue(1, 1 + 5 * SECOND, SECOND), 1);
}

#[test]
fn only_recoverable_blockers_and_remaining_budgets_allow_a_retry() {
    for blocker in [
        "Measurements too noisy",
        "Insufficient observation window",
        "Duplicate/out-of-order/gapped measurements",
        "Workload changed within window",
    ] {
        let text = units(blocker);
        let verdict = unsafe { spanky_ai_epp_window_can_retry(text.as_ptr(), 0, 0) };
        assert_eq!(verdict, 1, "{blocker}");
    }

    // A blocker that is not a measurement artefact ends the window.
    let other = units("Access denied");
    assert_eq!(
        unsafe { spanky_ai_epp_window_can_retry(other.as_ptr(), 0, 0) },
        0
    );
    assert_eq!(
        unsafe { spanky_ai_epp_window_can_retry(std::ptr::null(), 0, 0) },
        0
    );

    // The per-phase and per-trial budgets both cap the retries.
    let noisy = units("Measurements too noisy");
    assert_eq!(
        unsafe { spanky_ai_epp_window_can_retry(noisy.as_ptr(), 1, 2) },
        1
    );
    assert_eq!(
        unsafe { spanky_ai_epp_window_can_retry(noisy.as_ptr(), 2, 0) },
        0
    );
    assert_eq!(
        unsafe { spanky_ai_epp_window_can_retry(noisy.as_ptr(), 0, 3) },
        0
    );
    assert_eq!(
        unsafe { spanky_ai_epp_window_can_retry(noisy.as_ptr(), -1, 0) },
        0
    );
}

#[test]
fn a_pressure_streak_only_counts_a_busy_core_under_a_calm_system() {
    // A peak at or above 92 % while the system stays under 74.9 %.
    assert_eq!(spanky_ai_logical_core_next_streak(0, 95.0, 40.0), 1);
    assert_eq!(spanky_ai_logical_core_next_streak(1, 92.0, 74.9), 2);
    // The streak saturates at the required sample count.
    assert_eq!(spanky_ai_logical_core_next_streak(2, 100.0, 0.0), 3);
    assert_eq!(spanky_ai_logical_core_next_streak(9, 100.0, 0.0), 3);
    // A negative streak starts over from one.
    assert_eq!(spanky_ai_logical_core_next_streak(-5, 95.0, 40.0), 1);
}

#[test]
fn a_missing_or_contradictory_sample_breaks_the_streak() {
    assert_eq!(spanky_ai_logical_core_next_streak(2, 91.9, 40.0), 0);
    assert_eq!(spanky_ai_logical_core_next_streak(2, 100.1, 40.0), 0);
    assert_eq!(spanky_ai_logical_core_next_streak(2, 95.0, 75.0), 0);
    assert_eq!(spanky_ai_logical_core_next_streak(2, 95.0, -1.0), 0);
    // NaN is how an absent sample arrives; it is never a busy core.
    assert_eq!(spanky_ai_logical_core_next_streak(2, f64::NAN, 40.0), 0);
    assert_eq!(spanky_ai_logical_core_next_streak(2, 95.0, f64::NAN), 0);
    assert_eq!(
        spanky_ai_logical_core_next_streak(2, f64::INFINITY, 40.0),
        0
    );
}

#[test]
fn a_streak_is_sustained_only_at_the_required_count() {
    assert_eq!(spanky_ai_logical_core_is_sustained(0), 0);
    assert_eq!(spanky_ai_logical_core_is_sustained(2), 0);
    assert_eq!(spanky_ai_logical_core_is_sustained(3), 1);
    assert_eq!(spanky_ai_logical_core_is_sustained(10), 1);
}
