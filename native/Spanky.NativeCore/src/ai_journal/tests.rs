use super::cloud::{spanky_ai_cloud_export_item, spanky_ai_cloud_merge_protection};
use super::evidence::JournalEvidence;
use super::hold::{
    spanky_ai_expected_mutation, spanky_ai_hold_release, spanky_ai_owned_state,
    spanky_ai_retain_experiment_lease,
};
use super::query::{spanky_ai_journal_order, spanky_ai_journal_query};
use super::recovery::{
    spanky_ai_create_intent, spanky_ai_mutation_readback, spanky_ai_recovery_state,
    spanky_ai_service_wakeup,
};
use super::tasks::{spanky_ai_schedule_due, spanky_ai_task_reapply};
use super::trial::{spanky_ai_trial_external_need, spanky_ai_trial_task, spanky_ai_trial_time};

const TICKS_PER_SECOND: i64 = 10_000_000;

fn units(value: &str) -> Vec<u16> {
    value.encode_utf16().collect()
}

fn state(kind: &[u16], mutation: &[u16], phase: &[u16]) -> JournalEvidence {
    JournalEvidence {
        kind: kind.as_ptr(),
        mutation: mutation.as_ptr(),
        phase: phase.as_ptr(),
        kind_len: kind.len() as i32,
        mutation_len: mutation.len() as i32,
        phase_len: phase.len() as i32,
        original_start: 3,
        managed: 1,
        sleeping: 1,
        verification_present: 1,
        original_task_enabled: 1,
    }
}

#[test]
fn journal_query_answers_the_trial_only_for_a_verified_managed_row() {
    let kind = units("service");
    let empty: &[u16] = &[];
    let row = state(&kind, empty, empty);
    unsafe {
        assert_eq!(spanky_ai_journal_query(&row, 0, empty.as_ptr(), 0), 1);
        // Nothing pending and nothing verified, so the pending-only modes answer no.
        assert_eq!(spanky_ai_journal_query(&row, 3, empty.as_ptr(), 0), 0);
        assert_eq!(
            spanky_ai_journal_query(&row, 5, kind.as_ptr(), kind.len() as i32),
            1
        );
        assert_eq!(spanky_ai_journal_query(&row, 9, empty.as_ptr(), 0), -1);
        assert_eq!(
            spanky_ai_journal_query(std::ptr::null(), 0, empty.as_ptr(), 0),
            -1
        );
    }
}

#[test]
fn journal_order_starts_as_identity_and_rejects_oversized_counts() {
    let ticks = [30_i64, 10, 20];
    let mut indices = [0_i32; 3];
    unsafe {
        assert_eq!(
            spanky_ai_journal_order(ticks.as_ptr(), ticks.len() as u32, indices.as_mut_ptr()),
            1
        );
    }
    assert_eq!(indices, [1, 2, 0]);
    assert_eq!(
        unsafe { spanky_ai_journal_order(ticks.as_ptr(), 65_537, indices.as_mut_ptr()) },
        0
    );
}

#[test]
fn hold_release_keeps_a_verified_hold_inside_the_window_and_releases_outside_it() {
    let kind = units("task");
    let empty: &[u16] = &[];
    let row = state(&kind, empty, empty);
    let now = 10 * TICKS_PER_SECOND;
    unsafe {
        assert_eq!(
            spanky_ai_hold_release(0, &row, 1, now - TICKS_PER_SECOND, 1, 0, 0, now),
            0
        );
        // Verified but the change was never recorded, so the hold is released.
        assert_eq!(spanky_ai_hold_release(0, &row, 1, now, 0, 0, 0, now), 2);
    }
}

#[test]
fn schedule_due_needs_a_present_deadline_and_rejects_impossible_ticks() {
    let now = 10 * TICKS_PER_SECOND;
    assert_eq!(spanky_ai_schedule_due(0, 0, now), 0);
    assert_eq!(spanky_ai_schedule_due(now, 1, now), 1);
    assert_eq!(
        spanky_ai_schedule_due(now + 3600 * TICKS_PER_SECOND, 1, now),
        0
    );
    assert_eq!(spanky_ai_schedule_due(now, 1, -1), -1);
    assert_eq!(spanky_ai_schedule_due(now, 2, now), -1);
}

#[test]
fn task_reapply_prefers_the_disabled_and_running_states_before_the_timers() {
    assert_eq!(spanky_ai_task_reapply(0, 0, 0, 0, 0, 0, 0), 1);
    assert_eq!(spanky_ai_task_reapply(1, 1, 0, 0, 0, 0, 0), 2);
    let now = 100 * TICKS_PER_SECOND;
    assert_eq!(
        spanky_ai_task_reapply(1, 0, now - TICKS_PER_SECOND, 1, 0, 0, now),
        3
    );
    assert_eq!(
        spanky_ai_task_reapply(1, 0, 0, 0, now + 3600 * TICKS_PER_SECOND, 1, now),
        0
    );
    assert_eq!(spanky_ai_task_reapply(2, 0, 0, 0, 0, 0, 0), -1);
}

#[test]
fn trial_time_accepts_a_fresh_reference_start_without_samples() {
    assert_eq!(
        spanky_ai_trial_time(0, 1, 0, 255, TICKS_PER_SECOND, 1, 0),
        0
    );
    assert_eq!(
        spanky_ai_trial_time(0, 1, 0, 255, 600 * TICKS_PER_SECOND, 1, 0),
        6
    );
    // A missing phase kind is the only record the restore path accepts as absent.
    assert_eq!(
        spanky_ai_trial_time(0, 0, 0, 255, TICKS_PER_SECOND, 1, 0),
        1
    );
    assert_eq!(
        spanky_ai_trial_time(0, 1, 0, 255, TICKS_PER_SECOND, 3, 0),
        -1
    );
}

#[test]
fn trial_phase_gates_the_task_state_against_the_reference_phase() {
    let reference = units("ReferenceA");
    let candidate = units("CandidateB");
    let unknown = units("Other");
    unsafe {
        assert_eq!(spanky_ai_trial_task(1, 0, reference.as_ptr(), 10), 0);
        assert_eq!(spanky_ai_trial_task(0, 0, candidate.as_ptr(), 10), 0);
        assert_eq!(spanky_ai_trial_task(1, 0, candidate.as_ptr(), 10), 2);
        assert_eq!(spanky_ai_trial_task(1, 0, unknown.as_ptr(), 5), 1);
        assert_eq!(spanky_ai_trial_task(2, 0, reference.as_ptr(), 10), -1);
        assert_eq!(spanky_ai_trial_external_need(candidate.as_ptr(), 10, 1), 1);
        assert_eq!(spanky_ai_trial_external_need(reference.as_ptr(), 10, 1), 0);
    }
}

#[test]
fn recovery_state_reports_owned_verified_and_released_service_states() {
    assert_eq!(spanky_ai_recovery_state(0, 3, 3, 1), 1);
    assert_eq!(spanky_ai_recovery_state(0, 3, 3, 0), 2);
    assert_eq!(spanky_ai_recovery_state(0, 1, 1, 1), 0);
    assert_eq!(spanky_ai_recovery_state(0, 3, 3, 2), -1);
    assert_eq!(spanky_ai_mutation_readback(0, 3, 3, 0), 0);
    assert_eq!(spanky_ai_mutation_readback(0, 2, 3, 0), 1);
    assert_eq!(spanky_ai_service_wakeup(0, 2, 3), 1);
    assert_eq!(spanky_ai_service_wakeup(1, 2, 2), 2);
    assert_eq!(spanky_ai_service_wakeup(2, 2, 3), 1);
    assert_eq!(spanky_ai_service_wakeup(3, 2, 3), -1);
}

#[test]
fn create_intent_names_the_service_and_task_restores_it_owns() {
    let service = units("service");
    let task = units("task");
    let driver = units("driver");
    let empty: &[u16] = &[];
    let phase = units("ReferenceA");
    unsafe {
        let row = state(&service, empty, &phase);
        assert_eq!(spanky_ai_create_intent(&row, 0), 1);
        // A reapply only survives while the row still sleeps after a verification.
        assert_eq!(spanky_ai_create_intent(&row, 1), 0);
        assert_eq!(spanky_ai_create_intent(&state(&task, empty, &phase), 0), 2);
        assert_eq!(
            spanky_ai_create_intent(&state(&driver, empty, &phase), 0),
            3
        );
        assert_eq!(spanky_ai_create_intent(std::ptr::null(), 0), -1);
    }
}

#[test]
fn owned_state_and_expected_mutation_follow_the_phase_pair() {
    let reference = units("ReferenceA");
    let candidate = units("CandidateB");
    unsafe {
        assert_eq!(spanky_ai_owned_state(0, 2, 3, candidate.as_ptr(), 10), 1);
        assert_eq!(spanky_ai_owned_state(0, 3, 3, reference.as_ptr(), 10), 1);
        assert_eq!(spanky_ai_owned_state(0, 3, 2, reference.as_ptr(), 10), 0);
        assert_eq!(spanky_ai_owned_state(6, 3, 3, reference.as_ptr(), 10), -1);
    }
    let service = units("service");
    let stop = units("service-stop");
    let none = units("none");
    unsafe {
        assert_eq!(
            spanky_ai_expected_mutation(service.as_ptr(), 7, stop.as_ptr(), 12),
            1
        );
        assert_eq!(
            spanky_ai_expected_mutation(service.as_ptr(), 7, none.as_ptr(), 4),
            0
        );
    }
    assert_eq!(spanky_ai_retain_experiment_lease(0, 0), 0);
    assert_eq!(spanky_ai_retain_experiment_lease(1, 0), 1);
    assert_eq!(spanky_ai_retain_experiment_lease(2, 0), -1);
}

#[test]
fn cloud_merge_learns_the_stricter_counters_only_from_a_valid_phase() {
    let mut rollbacks = -1;
    let mut failures = -1;
    unsafe {
        assert_eq!(
            spanky_ai_cloud_merge_protection(1, 1, 0, 0, 2, 1, &mut rollbacks, &mut failures),
            1
        );
    }
    assert_eq!((rollbacks, failures), (2, 1));
    // Nothing stricter to learn keeps the local counters untouched.
    assert_eq!(
        unsafe {
            spanky_ai_cloud_merge_protection(1, 1, 2, 1, 1, 0, &mut rollbacks, &mut failures)
        },
        0
    );
    assert_eq!(
        unsafe {
            spanky_ai_cloud_merge_protection(1, 0, 0, 0, 2, 1, &mut rollbacks, &mut failures)
        },
        0
    );
    assert_eq!(
        unsafe {
            spanky_ai_cloud_merge_protection(1, 1, 0, 0, 2, 1, std::ptr::null_mut(), &mut failures)
        },
        -1
    );
}

#[test]
fn cloud_export_admits_only_an_idle_service_row_with_samples() {
    let kind = units("service");
    let action = units("none");
    let other = units("restart");
    unsafe {
        assert_eq!(
            spanky_ai_cloud_export_item(kind.as_ptr(), 7, 5, 0, 0, 0, 0, action.as_ptr(), 4),
            0
        );
        assert_eq!(
            spanky_ai_cloud_export_item(kind.as_ptr(), 7, 5, 0, 0, 0, 0, other.as_ptr(), 7),
            1
        );
        assert_eq!(
            spanky_ai_cloud_export_item(kind.as_ptr(), 7, 0, 0, 0, 0, 0, action.as_ptr(), 4),
            1
        );
        assert_eq!(
            spanky_ai_cloud_export_item(std::ptr::null(), 7, 5, 0, 0, 0, 0, action.as_ptr(), 4),
            -1
        );
    }
}
