use super::*;

fn to_utf16z(s: &str) -> Vec<u16> {
    s.encode_utf16().chain(std::iter::once(0)).collect()
}

#[test]
fn command_parallelism_clamps_expected_range_and_rejects_negative() {
    assert_eq!(spanky_tweak_core_command_parallelism(-1), -1);
    assert_eq!(spanky_tweak_core_command_parallelism(0), 3);
    assert_eq!(spanky_tweak_core_command_parallelism(4), 3);
    assert_eq!(spanky_tweak_core_command_parallelism(8), 4);
    assert_eq!(spanky_tweak_core_command_parallelism(10), 5);
    assert_eq!(spanky_tweak_core_command_parallelism(16), 6);
    assert_eq!(spanky_tweak_core_command_parallelism(64), 6);
}

#[test]
fn detection_freshness_handles_clock_rollback_bounds_and_unloaded() {
    let now = 639_000_000_000_000_000i64;
    let max_age = 300_000_000i64; // 30s
    assert_eq!(
        spanky_tweak_core_is_detection_fresh(1, 1, now - 100_000_000, now, max_age),
        1
    );
    assert_eq!(
        spanky_tweak_core_is_detection_fresh(1, 1, now - max_age, now, max_age),
        1
    );
    assert_eq!(
        spanky_tweak_core_is_detection_fresh(1, 1, now - max_age - 1, now, max_age),
        0
    );
    // Future timestamp (wall clock rollback) must not be fresh.
    assert_eq!(
        spanky_tweak_core_is_detection_fresh(1, 1, now + 1, now, max_age),
        0
    );
    assert_eq!(spanky_tweak_core_is_detection_fresh(0, 1, now, now, max_age), 0);
    assert_eq!(spanky_tweak_core_is_detection_fresh(1, 0, now, now, max_age), 0);
    assert_eq!(spanky_tweak_core_is_detection_fresh(1, 1, now, now, -1), 0);
    assert_eq!(spanky_tweak_core_is_detection_fresh(2, 1, now, now, max_age), -1);
    assert_eq!(spanky_tweak_core_is_detection_fresh(1, 1, -1, now, max_age), -1);
}

#[test]
fn detect_transition_preserves_user_edit_and_restart_state() {
    let mut preserve = -1;
    assert_eq!(
        unsafe {
            spanky_tweak_core_classify_detect_transition(
                0,
                1,
                1,
                1,
                CORE_EXEC_REQUIRES_RESTART,
                &mut preserve,
            )
        },
        CORE_EXEC_REQUIRES_RESTART
    );
    assert_eq!(preserve, 1);

    assert_eq!(
        unsafe {
            spanky_tweak_core_classify_detect_transition(
                1,
                1,
                1,
                1,
                CORE_EXEC_APPLIED,
                &mut preserve,
            )
        },
        CORE_EXEC_APPLIED
    );
    assert_eq!(preserve, 0);

    assert_eq!(
        unsafe {
            spanky_tweak_core_classify_detect_transition(
                0,
                1,
                0,
                0,
                CORE_EXEC_REQUIRES_RESTART,
                &mut preserve,
            )
        },
        CORE_EXEC_NOT_APPLIED
    );
    assert_eq!(preserve, 0);

    assert_eq!(
        unsafe {
            spanky_tweak_core_classify_detect_transition(
                0,
                1,
                0,
                0,
                CORE_EXEC_APPLIED,
                std::ptr::null_mut(),
            )
        },
        -1
    );
}

#[test]
fn elevation_and_invalidation_classification_cover_win32_and_czech_messages() {
    assert_eq!(
        unsafe { spanky_tweak_core_is_elevation_error(1, 0, 0, std::ptr::null()) },
        1
    );
    assert_eq!(
        unsafe { spanky_tweak_core_is_elevation_error(0, 1, 5, std::ptr::null()) },
        1
    );
    assert_eq!(
        unsafe { spanky_tweak_core_is_elevation_error(0, 1, 1223, std::ptr::null()) },
        1
    );
    assert_eq!(
        unsafe { spanky_tweak_core_is_elevation_error(0, 1, 2, std::ptr::null()) },
        0
    );

    for text in [
        "Chyba UAC potvrzení",
        "Vyžaduje OPRÁVNĚNÍ SPRÁVCE pro zápis",
        "Registry: ACCESS IS DENIED",
        "PŘÍSTUP BYL ODEPŘEN při čtení klíče",
    ] {
        let wide = to_utf16z(text);
        assert_eq!(
            unsafe { spanky_tweak_core_is_elevation_error(0, 0, 0, wide.as_ptr()) },
            1,
            "expected elevation match for {text}"
        );
    }

    let benign = to_utf16z("Key not found");
    assert_eq!(
        unsafe { spanky_tweak_core_is_elevation_error(0, 0, 0, benign.as_ptr()) },
        0
    );

    assert_eq!(spanky_tweak_core_classify_invalidation(1, 1), INVALIDATE_UNSUPPORTED);
    assert_eq!(
        spanky_tweak_core_classify_invalidation(0, 1),
        INVALIDATE_REQUIRES_ELEVATION
    );
    assert_eq!(spanky_tweak_core_classify_invalidation(0, 0), INVALIDATE_FAILED);
    assert_eq!(spanky_tweak_core_classify_invalidation(2, 0), -1);
}

#[test]
fn apply_intent_rollback_retry_resync_and_worker_rules_match_contract() {
    assert_eq!(spanky_tweak_core_apply_intent_is_current(1, 0, 0, 0, 1, 1), 1);
    assert_eq!(spanky_tweak_core_apply_intent_is_current(1, 1, 0, 0, 1, 1), 0);
    assert_eq!(spanky_tweak_core_apply_intent_is_current(1, 0, 1, 1, 1, 1), 0);
    assert_eq!(spanky_tweak_core_apply_intent_is_current(1, 0, 0, 0, 0, 1), 0);

    let mut flags = 0;
    assert_eq!(
        unsafe { spanky_tweak_core_classify_rollback_outcome(1, 1, 0, 0, &mut flags) },
        CORE_EXEC_APPLIED
    );
    assert_eq!(flags, ROLLBACK_FLAG_MATCHED_PREVIOUS | ROLLBACK_FLAG_SYNC_PENDING);

    assert_eq!(
        unsafe { spanky_tweak_core_classify_rollback_outcome(0, 1, 1, 0, &mut flags) },
        CORE_EXEC_FAILED
    );
    assert_eq!(flags, 0);

    assert_eq!(spanky_tweak_core_verify_retry_delay_ms(0), 0);
    assert_eq!(spanky_tweak_core_verify_retry_delay_ms(1), 220);
    assert_eq!(spanky_tweak_core_verify_retry_delay_ms(2), 650);
    assert_eq!(spanky_tweak_core_verify_retry_delay_ms(3), 1450);
    assert_eq!(spanky_tweak_core_verify_retry_delay_ms(4), -1);
    assert_eq!(spanky_tweak_core_verify_retry_delay_ms(-1), -1);

    let cancelled = to_utf16z("restore-original-cancelled");
    let other = to_utf16z("restore-original-failed");
    assert_eq!(
        unsafe { spanky_tweak_core_classify_restore_resync(1, 1, cancelled.as_ptr()) },
        RESTORE_RESYNC_FLAG_SYNC_PENDING | RESTORE_RESYNC_FLAG_CANCELLED_STATUS
    );
    assert_eq!(
        unsafe { spanky_tweak_core_classify_restore_resync(0, 1, other.as_ptr()) },
        RESTORE_RESYNC_FLAG_USER_RESTAGED
    );

    assert_eq!(
        spanky_tweak_core_should_sync_pending_on_actual_resync(0, 1, 0),
        1
    );
    assert_eq!(
        spanky_tweak_core_should_sync_pending_on_actual_resync(1, 1, 1),
        1
    );
    assert_eq!(
        spanky_tweak_core_should_sync_pending_on_actual_resync(1, 0, 1),
        0
    );

    assert_eq!(spanky_tweak_core_should_use_elevated_worker(1, 0, 0), 1);
    assert_eq!(spanky_tweak_core_should_use_elevated_worker(1, 1, 0), 0);
    assert_eq!(spanky_tweak_core_should_use_elevated_worker(1, 0, 1), 0);
    assert_eq!(spanky_tweak_core_should_use_elevated_worker(0, 0, 0), 0);
}
