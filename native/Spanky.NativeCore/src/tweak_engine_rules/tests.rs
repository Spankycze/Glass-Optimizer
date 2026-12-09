use super::codes::*;
use super::decisions::*;
use super::exports::*;

fn to_utf16z(s: &str) -> Vec<u16> {
    s.encode_utf16().chain(std::iter::once(0)).collect()
}

#[test]
fn preflight_unsupported_message_detection_is_case_insensitive_with_czech_diacritics() {
    let m1 = to_utf16z("Vyžaduje novější WINDOWS BUILD 22621");
    let m2 = to_utf16z("Missing hardware scope for this GPU");
    let m3 = to_utf16z("Provider NENÍ dostupný v tomto systému");
    let m4 = to_utf16z("Compatibility check failed");
    let m5 = to_utf16z("Přístup odepřen");

    assert_eq!(
        spanky_tweak_engine_is_unsupported_preflight_message(m1.as_ptr()),
        1
    );
    assert_eq!(
        spanky_tweak_engine_is_unsupported_preflight_message(m2.as_ptr()),
        1
    );
    assert_eq!(
        spanky_tweak_engine_is_unsupported_preflight_message(m3.as_ptr()),
        1
    );
    assert_eq!(
        spanky_tweak_engine_is_unsupported_preflight_message(m4.as_ptr()),
        1
    );
    assert_eq!(
        spanky_tweak_engine_is_unsupported_preflight_message(m5.as_ptr()),
        0
    );
    assert_eq!(
        spanky_tweak_engine_is_unsupported_preflight_message(std::ptr::null()),
        0
    );
}

#[test]
fn verify_outcome_and_tx_final_status_transitions_cover_all_branches() {
    let mut out = TweakVerifyTransitionOutput {
        execution_state: -1,
        status_kind: -1,
        action: -1,
        sync_pending_to_actual: -1,
    };
    assert_eq!(
        spanky_tweak_engine_classify_verify_outcome(1, 0, 1, 1, &mut out),
        0
    );
    assert_eq!(
        out,
        TweakVerifyTransitionOutput {
            execution_state: EXEC_STATE_APPLIED,
            status_kind: VERIFY_STATUS_VERIFIED,
            action: VERIFY_ACTION_VERIFIED_CONTINUE,
            sync_pending_to_actual: 1,
        }
    );

    assert_eq!(
        spanky_tweak_engine_classify_verify_outcome(0, 1, 0, 1, &mut out),
        0
    );
    assert_eq!(
        out,
        TweakVerifyTransitionOutput {
            execution_state: EXEC_STATE_REQUIRES_RESTART,
            status_kind: VERIFY_STATUS_PENDING_RESTART,
            action: VERIFY_ACTION_DEFERRED_RESTART_CONTINUE,
            sync_pending_to_actual: 0,
        }
    );

    assert_eq!(
        spanky_tweak_engine_classify_verify_outcome(0, 0, 0, 1, &mut out),
        0
    );
    assert_eq!(
        out,
        TweakVerifyTransitionOutput {
            execution_state: EXEC_STATE_FAILED,
            status_kind: VERIFY_STATUS_UNVERIFIED,
            action: VERIFY_ACTION_ROLLBACK_AND_BREAK,
            sync_pending_to_actual: 0,
        }
    );

    let mut summary = -1;
    assert_eq!(
        spanky_tweak_engine_classify_tx_final_status(1, 0, 0, 1, 0, &mut summary),
        TX_STATUS_FAILED
    );
    assert_eq!(summary, TX_SUMMARY_AUDIT_WARNINGS);

    assert_eq!(
        spanky_tweak_engine_classify_tx_final_status(0, 0, 0, 1, 0, &mut summary),
        TX_STATUS_COMMITTED
    );
    assert_eq!(summary, TX_SUMMARY_VERIFIED_APPLY);

    assert_eq!(
        spanky_tweak_engine_classify_tx_final_status(0, 1, 1, 1, 0, &mut summary),
        TX_STATUS_ROLLED_BACK
    );
    assert_eq!(summary, TX_SUMMARY_ERRORS);

    assert_eq!(
        spanky_tweak_engine_classify_tx_final_status(0, 1, 1, 0, 0, &mut summary),
        TX_STATUS_ROLLBACK_FAILED
    );
    assert_eq!(
        spanky_tweak_engine_classify_tx_final_status(0, 1, 0, 1, 1, &mut summary),
        TX_STATUS_PENDING_RESTART
    );
}

#[test]
fn restore_batch_validation_detects_duplicates_conflicts_and_missing_revert() {
    let mut failed_idx = -1;
    let valid = "tweak.a\t1\t-2147483646\tSOFTWARE\\Test\\\tValA\t1\ntweak.b\t1\t-2147483646\tSOFTWARE\\Test\tValB\t1\n";
    assert_eq!(
        spanky_tweak_engine_validate_restore_batch_utf8(
            valid.as_bytes().as_ptr(),
            valid.len(),
            &mut failed_idx
        ),
        RESTORE_BATCH_OK
    );
    assert_eq!(failed_idx, -1);

    // Duplicate ID (case-insensitive)
    let dup_id = "tweak.a\t0\t0\t\t\t1\nTWEAK.A\t0\t0\t\t\t1\n";
    assert_eq!(
        spanky_tweak_engine_validate_restore_batch_utf8(
            dup_id.as_bytes().as_ptr(),
            dup_id.len(),
            &mut failed_idx
        ),
        RESTORE_BATCH_ERR_DUPLICATE_OR_EMPTY_ID
    );
    assert_eq!(failed_idx, 1);

    // Duplicate registry target with trailing backslash normalization
    let dup_reg = "tweak.a\t1\t-2147483646\tSOFTWARE\\Test\\\\\tValA\t1\ntweak.b\t1\t-2147483646\tsoftware\\test\tvala\t1\n";
    assert_eq!(
        spanky_tweak_engine_validate_restore_batch_utf8(
            dup_reg.as_bytes().as_ptr(),
            dup_reg.len(),
            &mut failed_idx
        ),
        RESTORE_BATCH_ERR_DUPLICATE_REGISTRY_TARGET
    );
    assert_eq!(failed_idx, 1);

    // Missing revert on second row
    let no_revert = "tweak.a\t0\t0\t\t\t1\ntweak.b\t0\t0\t\t\t0\n";
    assert_eq!(
        spanky_tweak_engine_validate_restore_batch_utf8(
            no_revert.as_bytes().as_ptr(),
            no_revert.len(),
            &mut failed_idx
        ),
        RESTORE_BATCH_ERR_MISSING_REVERT
    );
    assert_eq!(failed_idx, 1);
}

#[test]
fn restore_intent_drift_history_and_post_state_rules_match_contract() {
    assert_eq!(
        spanky_tweak_engine_restore_intent_is_current(0, 1, 1, 0, 0, 1, 1),
        1
    );
    assert_eq!(
        spanky_tweak_engine_restore_intent_is_current(1, 1, 1, 0, 0, 1, 1),
        0
    );
    assert_eq!(
        spanky_tweak_engine_restore_drift_detected(1, 0, 1, 1, 1, 1),
        1
    );
    assert_eq!(
        spanky_tweak_engine_restore_drift_detected(0, 0, 1, 1, 1, 1),
        0
    );
    assert_eq!(
        spanky_tweak_engine_should_include_current_in_rollback(1, 0, 0),
        0
    );
    assert_eq!(
        spanky_tweak_engine_should_include_current_in_rollback(1, 1, 0),
        1
    );
    assert_eq!(
        spanky_tweak_engine_should_include_current_in_rollback(0, 0, 0),
        1
    );

    let smoke = to_utf16z("Smoke");
    let gaming = to_utf16z("Gaming");
    assert_eq!(
        spanky_tweak_engine_should_record_batch_history(0, 0, 2, smoke.as_ptr()),
        0
    );
    assert_eq!(
        spanky_tweak_engine_should_record_batch_history(0, 0, 2, gaming.as_ptr()),
        1
    );
    assert_eq!(
        spanky_tweak_engine_should_record_batch_history(0, 1, 2, gaming.as_ptr()),
        0
    );

    assert_eq!(
        spanky_tweak_engine_classify_restore_post_state(0, 1, 0, 1),
        EXEC_STATE_APPLIED | RESTORE_POST_USER_RESTAGED_FLAG
    );
    assert_eq!(
        spanky_tweak_engine_classify_restore_post_state(1, 0, 1, 1),
        EXEC_STATE_REQUIRES_RESTART
    );
}

#[test]
fn a_restore_batch_accepts_well_formed_rows_and_skips_blank_lines() {
    let ok = "a\t1\t0\tHKLM\\Software\\X\tValue\t1\n\nb\t0\t0\t\t\t1\n";
    assert_eq!(validate_restore_batch(ok), Ok(()));
    assert_eq!(validate_restore_batch(""), Ok(()));
}

#[test]
fn a_restore_batch_refuses_bad_columns_and_flags() {
    assert_eq!(
        validate_restore_batch("a\t1\t0\tHKLM\\S\tValue"),
        Err((-1, -1))
    );
    assert_eq!(
        validate_restore_batch("a\t1\t0\tHKLM\\S\tValue\t1\textra"),
        Err((-1, -1))
    );
    assert_eq!(
        validate_restore_batch("a\t2\t0\tHKLM\\S\tValue\t1"),
        Err((-1, -1))
    );
    assert_eq!(
        validate_restore_batch("a\t1\t0\tHKLM\\S\tValue\tano"),
        Err((-1, -1))
    );
}

#[test]
fn a_restore_batch_refuses_duplicate_and_empty_ids() {
    let duplicate = "A\t0\t0\t\t\t1\na\t0\t0\t\t\t1";
    assert_eq!(
        validate_restore_batch(duplicate),
        Err((RESTORE_BATCH_ERR_DUPLICATE_OR_EMPTY_ID, 1))
    );
    let empty = "   \t0\t0\t\t\t1";
    assert_eq!(
        validate_restore_batch(empty),
        Err((RESTORE_BATCH_ERR_DUPLICATE_OR_EMPTY_ID, 0))
    );
}

#[test]
fn a_restore_batch_refuses_the_same_registry_target_and_a_missing_revert() {
    let same_target =
        "a\t1\t0\tHKLM\\Software\\X\\\tValue\t1\nb\t1\t0\thklm\\software\\x\tvalue\t1";
    assert_eq!(
        validate_restore_batch(same_target),
        Err((RESTORE_BATCH_ERR_DUPLICATE_REGISTRY_TARGET, 1))
    );
    let no_revert = "a\t0\t0\t\t\t0";
    assert_eq!(
        validate_restore_batch(no_revert),
        Err((RESTORE_BATCH_ERR_MISSING_REVERT, 0))
    );
}
