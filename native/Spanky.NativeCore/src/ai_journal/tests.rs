use super::evidence::JournalEvidence;
use super::hold::spanky_ai_hold_release;
use super::query::spanky_ai_journal_query;
use super::recovery::{spanky_ai_owned_state, spanky_ai_recovery_state};
use super::trial::spanky_ai_trial_time;

fn units(text: &str) -> Vec<u16> {
    text.encode_utf16().collect()
}

fn row(kind: &[u16], mutation: &[u16]) -> JournalEvidence {
    JournalEvidence {
        kind: kind.as_ptr(),
        mutation: mutation.as_ptr(),
        phase: std::ptr::null(),
        kind_len: kind.len() as i32,
        mutation_len: mutation.len() as i32,
        phase_len: 0,
        original_start: 0,
        managed: 1,
        sleeping: 1,
        verification_present: 1,
        original_task_enabled: 0,
    }
}

struct HoldCase {
    mode: u32,
    verified: u8,
    changed: i64,
    changed_present: u8,
    next: i64,
    next_present: u8,
    now: i64,
}

fn hold(row: &JournalEvidence, case: &HoldCase) -> i32 {
    unsafe {
        spanky_ai_hold_release(
            case.mode,
            row,
            case.verified,
            case.changed,
            case.changed_present,
            case.next,
            case.next_present,
            case.now,
        )
    }
}

fn query(row: &JournalEvidence, mode: u32, filter: &[u16]) -> i32 {
    query_len(row, mode, filter, filter.len() as i32)
}

fn query_len(row: &JournalEvidence, mode: u32, filter: &[u16], filter_len: i32) -> i32 {
    unsafe { spanky_ai_journal_query(row, mode, filter.as_ptr(), filter_len) }
}

const NOW: i64 = 639_000_000_000_000_000;

fn case(mode: u32, verified: u8, changed: i64, changed_present: u8) -> HoldCase {
    HoldCase {
        mode,
        verified,
        changed,
        changed_present,
        next: 0,
        next_present: 0,
        now: NOW,
    }
}

#[test]
fn hold_release_rejects_bad_arguments_before_touching_state() {
    let service = units("service");
    let empty: Vec<u16> = Vec::new();
    let state = row(&service, &empty);
    assert_eq!(hold(&state, &case(2, 1, NOW, 1)), -1);
    assert_eq!(hold(&state, &case(1, 2, NOW, 1)), -1);
    assert_eq!(hold(&state, &case(1, 1, -1, 1)), -1);
    let mut bad_next = case(1, 1, NOW, 1);
    bad_next.next_present = 2;
    assert_eq!(hold(&state, &bad_next), -1);
    let mut bad_now = case(1, 1, NOW, 1);
    bad_now.now = -5;
    assert_eq!(hold(&state, &bad_now), -1);
    let null = unsafe { spanky_ai_hold_release(1, std::ptr::null(), 1, NOW, 1, 0, 0, NOW) };
    assert_eq!(null, -1);
}

#[test]
fn hold_release_requires_matching_kind_and_ai_ownership() {
    let service = units("service");
    let task = units("task");
    let empty: Vec<u16> = Vec::new();
    let service_row = row(&service, &empty);
    assert_eq!(hold(&service_row, &case(0, 1, NOW, 1)), 0);
    let mut unmanaged = row(&service, &empty);
    unmanaged.managed = 0;
    assert_eq!(hold(&unmanaged, &case(1, 1, NOW, 1)), 0);
    let mut sleeping_off = row(&service, &empty);
    sleeping_off.sleeping = 0;
    assert_eq!(hold(&sleeping_off, &case(1, 1, NOW, 1)), 0);
    let mut missing_kind = row(&task, &empty);
    missing_kind.kind_len = -1;
    assert_eq!(hold(&missing_kind, &case(1, 1, NOW, 1)), -2);
}

#[test]
fn hold_release_uses_per_mode_maximum_hold_window() {
    let service = units("service");
    let task = units("task");
    let empty: Vec<u16> = Vec::new();
    let service_row = row(&service, &empty);
    let task_row = row(&task, &empty);
    assert_eq!(hold(&service_row, &case(1, 1, NOW - 215_999_999_999, 1)), 0);
    assert_eq!(hold(&service_row, &case(1, 1, NOW - 216_000_000_000, 1)), 2);
    assert_eq!(hold(&task_row, &case(0, 1, NOW - 100_000_000_000, 0)), 2);
    assert_eq!(hold(&task_row, &case(0, 1, NOW - 71_999_999_999, 1)), 0);
    assert_eq!(hold(&service_row, &case(1, 1, NOW + 1, 1)), 2);
    assert_eq!(hold(&service_row, &case(1, 0, NOW, 1)), 0);
}

#[test]
fn hold_release_defers_to_schedule_due_only_for_tasks() {
    let task = units("task");
    let service = units("service");
    let empty: Vec<u16> = Vec::new();
    let task_row = row(&task, &empty);
    let service_row = row(&service, &empty);
    let mut due = case(0, 1, NOW, 1);
    due.next = NOW + 18_000_000_000;
    due.next_present = 1;
    assert_eq!(hold(&task_row, &due), 1);
    due.next = NOW + 18_000_000_001;
    assert_eq!(hold(&task_row, &due), 0);
    assert_eq!(hold(&task_row, &case(0, 1, NOW, 1)), 0);
    let mut service_due = case(1, 1, NOW, 1);
    service_due.next = NOW;
    service_due.next_present = 1;
    assert_eq!(hold(&service_row, &service_due), 0);
}

#[test]
fn journal_query_reports_corrupt_evidence_and_bad_modes() {
    let service = units("service");
    let quiet = units(" ");
    let mut corrupt = row(&service, &quiet);
    corrupt.kind_len = -1;
    assert_eq!(query(&corrupt, 1, &[]), -2);
    assert_eq!(query(&corrupt, 8, &[]), -2);
    assert_eq!(query(&corrupt, 3, &[]), 0);
    let valid = row(&service, &quiet);
    assert_eq!(query(&valid, 9, &[]), -1);
    let null = unsafe { spanky_ai_journal_query(std::ptr::null(), 0, std::ptr::null(), 0) };
    assert_eq!(null, -1);
}

#[test]
fn journal_query_rule_table_matches_every_mode() {
    let service = units("service");
    let pending = units("managed");
    let quiet = units(" ");
    let trial_row = row(&service, &quiet);
    assert_eq!(query(&trial_row, 0, &[]), 1);
    assert_eq!(query(&trial_row, 8, &[]), 1);
    assert_eq!(query(&trial_row, 1, &[]), 1);
    assert_eq!(query(&trial_row, 2, &[]), 1);
    assert_eq!(query(&trial_row, 4, &[]), 1);
    assert_eq!(query(&trial_row, 3, &[]), 0);
    assert_eq!(query(&trial_row, 6, &[]), 0);
    assert_eq!(query(&trial_row, 7, &[]), 0);

    let mut unverified = row(&service, &pending);
    unverified.verification_present = 0;
    unverified.managed = 0;
    assert_eq!(query(&unverified, 0, &[]), 0);
    assert_eq!(query(&unverified, 1, &[]), 1);
    assert_eq!(query(&unverified, 3, &[]), 1);
    assert_eq!(query(&unverified, 7, &[]), 1);
    assert_eq!(query(&unverified, 6, &[]), 0);
}

#[test]
fn journal_query_filter_mode_compares_kind_and_null_kind_flag() {
    let service = units("service");
    let filter = units("service");
    let other = units("task");
    let quiet = units(" ");
    let state = row(&service, &quiet);
    assert_eq!(query(&state, 5, &filter), 1);
    assert_eq!(query(&state, 5, &other), 0);

    let mut no_kind = row(&service, &quiet);
    no_kind.kind_len = -1;
    assert_eq!(query(&no_kind, 5, &[]), 0);
    assert_eq!(query(&no_kind, 5, &filter), 0);
    assert_eq!(query_len(&no_kind, 5, &[], -1), 1);

    let mut unmanaged = row(&service, &quiet);
    unmanaged.managed = 0;
    assert_eq!(query(&unmanaged, 5, &filter), 0);
}

fn owned(mode: u32, original: i32, actual: i32, phase: &[u16]) -> i32 {
    unsafe { spanky_ai_owned_state(mode, original, actual, phase.as_ptr(), phase.len() as i32) }
}

#[test]
fn owned_state_retain_rule_accepts_demand_start_and_phase_swap() {
    let reference = units("ReferenceA");
    let other = units("Idle");
    assert_eq!(owned(0, 2, 3, &other), 1);
    assert_eq!(owned(0, 2, 2, &reference), 1);
    assert_eq!(owned(0, 2, 3, &reference), 0);
    assert_eq!(owned(0, 2, 2, &other), 0);
    assert_eq!(owned(0, 3, 3, &other), 1);
    assert_eq!(owned(0, 1, 1, &other), 0);
    assert_eq!(owned(6, 2, 3, &other), -1);
    let null = unsafe { spanky_ai_owned_state(0, 2, 3, std::ptr::null(), 2) };
    assert_eq!(null, -1);
}

#[test]
fn owned_state_phase_rules_follow_reference_and_candidate() {
    let reference = units("ReferenceA");
    let candidate = units("CandidateB");
    let other = units("Idle");
    assert_eq!(owned(1, 1, 1, &reference), 1);
    assert_eq!(owned(1, 1, 0, &candidate), 1);
    assert_eq!(owned(1, 1, 1, &other), 0);
    assert_eq!(owned(2, 3, 4, &reference), 1);
    assert_eq!(owned(2, 3, 3, &reference), 0);
    assert_eq!(owned(3, 3, 3, &other), 1);
    assert_eq!(owned(3, 3, 4, &other), 0);
    assert_eq!(owned(4, 1, 1, &reference), 1);
    assert_eq!(owned(4, 1, 1, &candidate), 1);
    assert_eq!(owned(4, 1, 1, &other), 0);
    assert_eq!(owned(5, 1, 1, &reference), 1);
    assert_eq!(owned(5, 1, 0, &candidate), 1);
    assert_eq!(owned(5, 1, 0, &reference), 0);
}

#[test]
fn trial_time_rejects_bad_arguments_and_off_clock_kinds() {
    let now = 639_000_000_000_000_000;
    assert_eq!(spanky_ai_trial_time(now, 3, now, 1, now, 1, 1), -1);
    assert_eq!(spanky_ai_trial_time(now, 1, now, 1, now, 3, 1), -1);
    assert_eq!(spanky_ai_trial_time(-1, 1, now, 1, now, 1, 1), -1);
    assert_eq!(spanky_ai_trial_time(now, 1, now, 1, now, 0, 1), 1);
    assert_eq!(spanky_ai_trial_time(now, 255, now, 1, now, 1, 1), 1);
    assert_eq!(spanky_ai_trial_time(now, 1, now, 1, now - 1, 1, 1), 1);
}

#[test]
fn trial_time_reports_count_and_last_stamp_reasons() {
    let now = 639_000_000_000_000_000;
    assert_eq!(spanky_ai_trial_time(now, 1, now, 1, now, 1, 4), 2);
    assert_eq!(spanky_ai_trial_time(now, 1, now, 255, now, 1, 1), 3);
    assert_eq!(spanky_ai_trial_time(now, 1, now, 1, now, 1, 0), 4);
    assert_eq!(spanky_ai_trial_time(now, 1, now, 0, now, 1, 1), 7);
    assert_eq!(spanky_ai_trial_time(now, 1, now + 1, 1, now, 1, 1), 7);
    assert_eq!(
        spanky_ai_trial_time(now - 5_000_000_000, 1, now - 4_000_000_000, 1, now, 1, 1),
        8
    );
}

#[test]
fn trial_time_accepts_fresh_and_unknown_last_stamp_windows() {
    let now = 639_000_000_000_000_000;
    assert_eq!(
        spanky_ai_trial_time(now - 1_000_000_000, 1, now - 500_000_000, 1, now, 1, 1),
        0
    );
    assert_eq!(
        spanky_ai_trial_time(now - 2_000_000_000, 1, now, 255, now, 1, 0),
        0
    );
    assert_eq!(
        spanky_ai_trial_time(now - 4_000_000_000, 1, now, 255, now, 1, 0),
        6
    );
    assert_eq!(
        spanky_ai_trial_time(now - 19_000_000_000, 1, now - 18_000_000_000, 1, now, 1, 1),
        5
    );
}

#[test]
fn recovery_state_retain_mode_tracks_running_and_demand_restart() {
    assert_eq!(spanky_ai_recovery_state(0, 2, 2, 1), 1);
    assert_eq!(spanky_ai_recovery_state(0, 2, 2, 0), 2);
    assert_eq!(spanky_ai_recovery_state(0, 2, 3, 1), 2);
    assert_eq!(spanky_ai_recovery_state(0, 3, 3, 1), 1);
    assert_eq!(spanky_ai_recovery_state(0, 3, 2, 1), 0);
    assert_eq!(spanky_ai_recovery_state(0, 1, 1, 1), 0);
    assert_eq!(spanky_ai_recovery_state(0, 2, 2, 2), -1);
    assert_eq!(spanky_ai_recovery_state(9, 2, 2, 1), -1);
}

#[test]
fn recovery_state_sleeping_modes_map_actual_start() {
    assert_eq!(spanky_ai_recovery_state(1, 3, 3, 1), 1);
    assert_eq!(spanky_ai_recovery_state(1, 3, 4, 1), 2);
    assert_eq!(spanky_ai_recovery_state(1, 3, 2, 1), 0);
    assert_eq!(spanky_ai_recovery_state(1, 2, 3, 1), 0);
    assert_eq!(spanky_ai_recovery_state(2, 1, 1, 1), 1);
    assert_eq!(spanky_ai_recovery_state(2, 1, 0, 1), 2);
    assert_eq!(spanky_ai_recovery_state(2, 1, 2, 1), -1);
    assert_eq!(spanky_ai_recovery_state(2, 0, 0, 1), 0);
}
