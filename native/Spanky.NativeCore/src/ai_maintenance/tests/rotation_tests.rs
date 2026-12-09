use super::*;

#[test]
fn the_candidate_cursor_wraps_in_both_directions() {
    assert_eq!(index_at(0, 0, 3), 0);
    assert_eq!(index_at(2, 1, 3), 0);
    assert_eq!(index_at(0, -1, 3), 2);
    assert_eq!(index_at(-1, 0, 3), 2);
    // No candidates means no index.
    assert_eq!(index_at(4, 2, 0), 0);
    assert_eq!(spanky_ai_index_at(1, 2, 4), 3);

    assert_eq!(spanky_ai_next_cursor(0, 3), 1);
    assert_eq!(spanky_ai_next_cursor(2, 3), 0);
    assert_eq!(spanky_ai_next_cursor(5, 3), 0);
    assert_eq!(spanky_ai_next_cursor(-1, 3), 0);
    assert_eq!(spanky_ai_next_cursor(7, 0), 0);
}
#[test]
fn the_rotation_starts_at_the_cursor_and_wraps_once() {
    let mut order = [-1i32; 3];
    fill_rotation(&mut order, 1);
    assert_eq!(order, [1, 2, 0]);

    let mut order = [-1i32; 4];
    fill_rotation(&mut order, -1);
    assert_eq!(order, [3, 0, 1, 2]);
}
#[test]
fn the_failure_count_saturates_at_three() {
    assert_eq!(spanky_ai_next_failure_count(0), 1);
    assert_eq!(spanky_ai_next_failure_count(2), 3);
    assert_eq!(spanky_ai_next_failure_count(3), 3);
    assert_eq!(spanky_ai_next_failure_count(99), 3);
    assert_eq!(spanky_ai_next_failure_count(-4), 1);
}
#[test]
fn the_retry_cooldown_grows_with_the_failure_count() {
    assert_eq!(spanky_ai_retry_cooldown_ticks(0), 12 * 3600 * TPS);
    assert_eq!(spanky_ai_retry_cooldown_ticks(1), 12 * 3600 * TPS);
    assert_eq!(spanky_ai_retry_cooldown_ticks(2), 2 * 24 * 3600 * TPS);
    assert_eq!(spanky_ai_retry_cooldown_ticks(3), 7 * 24 * 3600 * TPS);
    assert_eq!(spanky_ai_retry_cooldown_ticks(10), 7 * 24 * 3600 * TPS);
}
#[test]
fn an_external_restore_counts_a_rollback_and_saturates() {
    assert_eq!(spanky_ai_rollbacks_after_restore(0, 0), 0);
    assert_eq!(spanky_ai_rollbacks_after_restore(2, 0), 2);
    assert_eq!(spanky_ai_rollbacks_after_restore(-3, 0), 0);
    assert_eq!(spanky_ai_rollbacks_after_restore(2, 1), 3);
    assert_eq!(spanky_ai_rollbacks_after_restore(i32::MAX, 1), i32::MAX);
}
#[test]
fn the_restore_cooldown_depends_on_the_rollback_count() {
    assert_eq!(spanky_ai_restore_cooldown_ticks(9, 0), 10 * 60 * TPS);
    assert_eq!(spanky_ai_restore_cooldown_ticks(0, 1), 30 * 60 * TPS);
    assert_eq!(spanky_ai_restore_cooldown_ticks(1, 1), 30 * 60 * TPS);
    assert_eq!(spanky_ai_restore_cooldown_ticks(2, 1), 6 * 3600 * TPS);
}
#[test]
fn a_sample_mean_must_sit_between_its_own_extremes() {
    assert!(sample_mean_consistent(150.0, 2, 100.0, 200.0));
    assert!(sample_mean_consistent(150.0, 3, 100.0, 200.0));
    // A mean outside what the extremes allow is a broken sample.
    assert!(!sample_mean_consistent(149.0, 2, 100.0, 200.0));
    assert!(!sample_mean_consistent(201.0, 2, 100.0, 200.0));
    // One sample, a zero minimum or a reversed range is not consistent either.
    assert!(!sample_mean_consistent(150.0, 1, 100.0, 200.0));
    assert!(!sample_mean_consistent(150.0, 2, 0.0, 200.0));
    assert!(!sample_mean_consistent(150.0, 2, 200.0, 100.0));
}
