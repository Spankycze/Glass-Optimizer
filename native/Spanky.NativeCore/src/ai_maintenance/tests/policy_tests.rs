use super::*;

#[test]
fn the_published_struct_sizes_stay_pinned() {
    // The managed side mirrors these layouts field by field.
    assert_eq!(std::mem::size_of::<AiItemEvidence>(), 128);
    assert_eq!(std::mem::size_of::<AiFeedbackResult>(), 72);
}
#[test]
fn a_null_kind_has_no_timestamp() {
    assert_eq!(nullable_dt(5, KIND_NULL), None);
    assert_eq!(nullable_dt(5, KIND_UTC), Some((5, KIND_UTC)));
    // Any other kind is still a timestamp; only 255 means "absent".
    assert_eq!(nullable_dt(0, 2), Some((0, 2)));
}
#[test]
fn service_and_task_kinds_are_matched_case_insensitively() {
    assert!(is_service(&units("service")));
    assert!(is_service(&units("SERVICE")));
    assert!(!is_service(&units("services")));
    assert!(is_task(&units("Task")));
    assert!(!is_task(&units("task ")));
}
#[test]
fn an_exact_prefix_is_case_sensitive_and_the_ordinal_one_is_not() {
    assert!(exact_prefix(&units("Sledování [x]"), "Sledování ["));
    assert!(!exact_prefix(&units("SLEDOVÁNÍ [x]"), "Sledování ["));
    assert!(!exact_prefix(&units("Sled"), "Sledování ["));

    assert!(ordinal_starts_with_units(
        &units("ai learned protection"),
        "AI learned protection"
    ));
    assert!(!ordinal_starts_with_units(
        &units("ai learned"),
        "AI learned protection"
    ));
}
#[test]
fn trimming_removes_whitespace_from_both_ends() {
    let value = units("  text\t");
    assert_eq!(trim_units(&value), &units("text")[..]);
    assert_eq!(trim_units(&units("   ")), &[] as &[u16]);
}
#[test]
fn cpu_loads_and_proofs_must_be_finite_and_in_range() {
    assert!(valid_cpu_load(0.0));
    assert!(valid_cpu_load(100.0));
    assert!(!valid_cpu_load(-0.1));
    assert!(!valid_cpu_load(100.1));
    assert!(!valid_cpu_load(f64::NAN));

    // A quiet load with a percentage behind it.
    assert!(credible_cpu_proof(0.5, 50.0));
    assert!(!credible_cpu_proof(0.0, 50.0));
    assert!(!credible_cpu_proof(MAX_QUIET_LOAD + 0.1, 50.0));
    assert!(!credible_cpu_proof(0.5, f64::NAN));
    assert!(!credible_cpu_proof(f64::INFINITY, 50.0));
}
#[test]
fn ram_evidence_must_be_measurable_and_historical() {
    assert!(credible_ram(Some(MIN_OBSERVED_DIFF)));
    assert!(credible_ram(Some(MAX_HISTORICAL_RAM)));
    assert!(!credible_ram(Some(MIN_OBSERVED_DIFF - 0.1)));
    assert!(!credible_ram(Some(MAX_HISTORICAL_RAM + 1.0)));
    assert!(!credible_ram(None));
    assert!(!credible_ram(Some(f64::NAN)));

    assert!(ram_value_valid(1.0));
    assert!(!ram_value_valid(0.0));
    assert!(!ram_value_valid(-1.0));
    assert!(!ram_value_valid(f64::INFINITY));

    assert!(ram_range_valid(1, 100.0, 1, 200.0));
    assert!(!ram_range_valid(0, 100.0, 1, 200.0));
    assert!(!ram_range_valid(1, 100.0, 0, 200.0));
    assert!(!ram_range_valid(1, 200.0, 1, 100.0));
}
#[test]
fn a_smoothness_sample_is_fresh_only_inside_its_window() {
    let now = 100 * TPS;
    assert!(smoothness_fresh(now - TPS, KIND_UTC, now, KIND_UTC, TPS));
    // A limit of zero still accepts an identical timestamp.
    assert!(smoothness_fresh(now, KIND_UTC, now, KIND_UTC, 0));
    // Anything else is stale, absent or out of order.
    assert!(!smoothness_fresh(now, KIND_UTC, now, KIND_UTC, -1));
    assert!(!smoothness_fresh(0, KIND_UTC, now, KIND_UTC, TPS));
    assert!(!smoothness_fresh(now + 1, KIND_UTC, now, KIND_UTC, TPS));
    assert!(!smoothness_fresh(
        now - 2 * TPS,
        KIND_UTC,
        now,
        KIND_UTC,
        TPS
    ));
    assert!(!smoothness_fresh(now - TPS, 2, now, KIND_UTC, TPS));
    assert!(!smoothness_fresh(now - TPS, KIND_UTC, now, 2, TPS));
}
#[test]
fn a_blocked_reason_is_classified_by_its_exact_wording() {
    assert_eq!(classify_blocked(&units("   ")), CAT_NONE);
    assert_eq!(classify_blocked(&units("not installed")), CAT_UNAVAILABLE);
    assert_eq!(
        classify_blocked(&units(" not installed/unreadable ")),
        CAT_UNREADABLE
    );
    assert_eq!(
        classify_blocked(&units("task status unreadable")),
        CAT_UNREADABLE
    );
    assert_eq!(
        classify_blocked(&units("service status unreadable")),
        CAT_UNREADABLE
    );
    assert_eq!(classify_blocked(&units("something else")), CAT_OTHER);
}
#[test]
fn protection_reasons_land_in_the_protected_category() {
    for reason in [
        "critical denylist",
        "running dependent service",
        "confirmed recent device use; service trial deferred",
        "service nelze bezpečně zastavit",
        "opakovaně obnoveno systémem",
        "AI learned protection: foo",
        "AI learned protection",
        "task is active or scheduled: Foo",
        "manual recovery required",
        "ruční obnova nutná",
    ] {
        assert_eq!(classify_blocked(&units(reason)), CAT_PROTECTED, "{reason}");
    }

    // The learned prefix needs a word boundary behind it.
    assert_eq!(
        classify_blocked(&units("AI learned protections")),
        CAT_OTHER
    );
    // The active-task prefix needs a name behind the colon.
    assert_eq!(
        classify_blocked(&units("task is active or scheduled:   ")),
        CAT_OTHER
    );
}
#[test]
fn manual_recovery_needs_a_non_blank_reason() {
    assert!(requires_manual_recovery(&units("manual recovery required")));
    assert!(requires_manual_recovery(&units("x ruční obnova nutná")));
    assert!(!requires_manual_recovery(&units("   ")));
    assert!(!requires_manual_recovery(&units("nothing to see")));
}
#[test]
fn the_observation_length_follows_the_item_kind() {
    // A missing configuration falls back to the standard observation.
    assert_eq!(observation_seconds(0, &units("service")), 120);
    assert_eq!(observation_seconds(-5, &units("task")), 90);
    assert_eq!(
        observation_seconds(STANDARD_OBSERVATION, &units("file")),
        STANDARD_OBSERVATION
    );
    // Any other configured length is used as it is.
    assert_eq!(observation_seconds(60, &units("service")), 60);
}

#[test]
fn proven_benefit_requires_clean_history_and_credible_gain() {
    let service = units("service");
    let task = units("task");
    let other = units("driver");
    let id = units("svc-1");
    let blocked_reason = units("not installed");
    let blank_id = units("   ");
    let now = 639_000_000_000_000_000;
    let item = || {
        let mut ev = tally_ev(&[], &[]);
        ev.kind = &service;
        ev.id = &id;
        ev.benefit_abs = MIN_PROVEN_BENEFIT + 0.5;
        ev.benefit_percent = 20.0;
        ev.proof = Some((now - 100, KIND_UTC));
        ev
    };
    assert!(has_recent_proven_benefit(&item(), now, KIND_UTC));

    let mut task_item = item();
    task_item.kind = &task;
    assert!(has_recent_proven_benefit(&task_item, now, KIND_UTC));

    let mut driver = item();
    driver.kind = &other;
    assert!(!has_recent_proven_benefit(&driver, now, KIND_UTC));

    let mut managed = item();
    managed.managed = true;
    assert!(!has_recent_proven_benefit(&managed, now, KIND_UTC));

    let mut sleeping = item();
    sleeping.sleeping = true;
    assert!(!has_recent_proven_benefit(&sleeping, now, KIND_UTC));

    assert!(!has_recent_proven_benefit(&item(), now, 0));

    let mut stale = item();
    stale.proof = Some((now - PROVEN_LIFETIME - 1, KIND_UTC));
    assert!(!has_recent_proven_benefit(&stale, now, KIND_UTC));

    let mut null_kind_proof = item();
    null_kind_proof.proof = Some((now - 100, KIND_NULL));
    assert!(!has_recent_proven_benefit(&null_kind_proof, now, KIND_UTC));

    let mut rolled_back = item();
    rolled_back.rollbacks = 2;
    assert!(!has_recent_proven_benefit(&rolled_back, now, KIND_UTC));

    let mut failed = item();
    failed.failed = 1;
    assert!(!has_recent_proven_benefit(&failed, now, KIND_UTC));

    let mut no_id = item();
    no_id.id = &blank_id;
    assert!(!has_recent_proven_benefit(&no_id, now, KIND_UTC));

    let mut small_gain = item();
    small_gain.benefit_abs = MIN_PROVEN_BENEFIT / 2.0;
    assert!(!has_recent_proven_benefit(&small_gain, now, KIND_UTC));

    let mut blocked_item = item();
    blocked_item.blocked = &blocked_reason;
    assert!(!has_recent_proven_benefit(&blocked_item, now, KIND_UTC));

    let mut cooling = item();
    cooling.cooldown = Some((now + 1, KIND_UTC));
    assert!(!has_recent_proven_benefit(&cooling, now, KIND_UTC));
    cooling.cooldown = Some((now - 1, KIND_UTC));
    assert!(has_recent_proven_benefit(&cooling, now, KIND_UTC));
    cooling.cooldown = Some((now - 1, KIND_NULL));
    assert!(!has_recent_proven_benefit(&cooling, now, KIND_UTC));
}

#[test]
fn proven_benefit_rejects_null_evidence_at_the_boundary() {
    let null = unsafe { spanky_ai_has_recent_proven_benefit(std::ptr::null(), 0, KIND_UTC) };
    assert_eq!(null, -1);
}
