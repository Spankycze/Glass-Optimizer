use super::*;

#[test]
fn blocker_classification_covers_all_paths_and_rejects_invalid_flags() {
    assert_eq!(
        spanky_adaptive_power_classify_blocker(0, 0, 0, 1),
        BLOCKER_CPU_EVIDENCE_UNAVAILABLE
    );
    assert_eq!(
        spanky_adaptive_power_classify_blocker(1, 1, 0, 1),
        BLOCKER_NONE
    );
    assert_eq!(
        spanky_adaptive_power_classify_blocker(1, 0, 0, 1),
        BLOCKER_FORMAT_TOP_PROCESS
    );
    assert_eq!(
        spanky_adaptive_power_classify_blocker(1, 0, 1, 0),
        BLOCKER_FORMAT_TOP_PROCESS
    );
    assert_eq!(
        spanky_adaptive_power_classify_blocker(1, 0, 1, 1),
        BLOCKER_KEEP_EXISTING
    );
    assert_eq!(spanky_adaptive_power_classify_blocker(2, 0, 0, 0), -1);
}

#[test]
fn transition_gate_and_ownership_checks_match_runtime_rules() {
    // Balanced mode with learned EPP change triggers adaptive transition + enter
    let mask = spanky_adaptive_power_evaluate_transition_gate(
        1,
        1,
        MODE_BALANCED,
        MODE_BALANCED,
        0,
        20,
        35,
    );
    assert_eq!(
        mask,
        TRANSITION_FLAG_ADAPTIVE | TRANSITION_FLAG_SHOULD_ENTER
    );

    // Mode changing from Balanced to Performance
    let mask2 = spanky_adaptive_power_evaluate_transition_gate(
        1,
        1,
        MODE_PERFORMANCE,
        MODE_BALANCED,
        0,
        20,
        20,
    );
    assert_eq!(
        mask2,
        TRANSITION_FLAG_SHOULD_ENTER | TRANSITION_FLAG_MODE_CHANGING
    );

    // Plan inactive suppresses transition
    let mask3 = spanky_adaptive_power_evaluate_transition_gate(
        1,
        0,
        MODE_PERFORMANCE,
        MODE_BALANCED,
        1,
        20,
        35,
    );
    assert_eq!(mask3, TRANSITION_FLAG_MODE_CHANGING);

    // Invalid mode rejected
    assert_eq!(
        spanky_adaptive_power_evaluate_transition_gate(1, 1, 9, MODE_BALANCED, 0, 20, 20),
        -1
    );

    assert_eq!(
        spanky_adaptive_power_needs_ownership_check(1, 20, 20, 1, 2, 2, 0),
        0
    );
    assert_eq!(
        spanky_adaptive_power_needs_ownership_check(1, 20, 35, 1, 2, 2, 0),
        1
    );
    assert_eq!(
        spanky_adaptive_power_needs_ownership_check(0, 20, 35, 1, 2, 4, 0),
        1
    );
    assert_eq!(
        spanky_adaptive_power_needs_ownership_check(0, 20, 20, 0, 2, 2, 1),
        1
    );
}

#[test]
fn apply_readback_and_status_mode_classification_match_exact_contract() {
    // Applied and EPP matches target during mode change -> both confirmed and verified
    assert_eq!(
        spanky_adaptive_power_classify_apply_readback(1, 1, 1, 0, 1, 20, 20),
        READBACK_FLAG_TARGET_EPP_CONFIRMED | READBACK_FLAG_NATIVE_TRANSITION_VERIFIED
    );
    // Applied and EPP matches target without mode change -> confirmed only
    assert_eq!(
        spanky_adaptive_power_classify_apply_readback(1, 1, 0, 0, 1, 20, 20),
        READBACK_FLAG_TARGET_EPP_CONFIRMED
    );
    // Not applied and due -> clears confirmation
    assert_eq!(
        spanky_adaptive_power_classify_apply_readback(0, 1, 1, 1, 0, -1, 20),
        0
    );
    // Not applied and not due -> keeps initial confirmation
    assert_eq!(
        spanky_adaptive_power_classify_apply_readback(0, 0, 1, 1, 0, -1, 20),
        READBACK_FLAG_TARGET_EPP_CONFIRMED
    );

    assert_eq!(
        spanky_adaptive_power_classify_status_mode(0, 1, MODE_BALANCED),
        STATUS_MODE_OBSERVATION_AI_OFF
    );
    assert_eq!(
        spanky_adaptive_power_classify_status_mode(1, 0, MODE_BALANCED),
        STATUS_MODE_OBSERVATION_NO_PLAN
    );
    assert_eq!(
        spanky_adaptive_power_classify_status_mode(1, 1, MODE_UNKNOWN),
        STATUS_MODE_OBSERVATION_EPP_UNVERIFIED
    );
    assert_eq!(
        spanky_adaptive_power_classify_status_mode(1, 1, MODE_IDLE),
        STATUS_MODE_IDLE
    );
    assert_eq!(
        spanky_adaptive_power_classify_status_mode(1, 1, MODE_BALANCED),
        STATUS_MODE_BALANCED
    );
    assert_eq!(
        spanky_adaptive_power_classify_status_mode(1, 1, MODE_PERFORMANCE),
        STATUS_MODE_PERFORMANCE
    );
}

#[test]
fn cooling_limit_and_diagnostics_throttle_enforce_thresholds() {
    let rpms = [900, 1850, 1400];
    let mut max_fan = -1;
    assert_eq!(
        spanky_adaptive_power_evaluate_cooling_limit(
            1,
            1,
            68.0,
            rpms.as_ptr(),
            rpms.len(),
            COOLING_LIMIT_COOLDOWN_TICKS + 1,
            &mut max_fan
        ),
        1
    );
    assert_eq!(max_fan, 1850);

    // Cooldown boundary (exact 2 min is not strictly greater)
    assert_eq!(
        spanky_adaptive_power_evaluate_cooling_limit(
            1,
            1,
            75.0,
            rpms.as_ptr(),
            rpms.len(),
            COOLING_LIMIT_COOLDOWN_TICKS,
            &mut max_fan
        ),
        0
    );

    // Below fan threshold
    let low_rpms = [800, 1849];
    assert_eq!(
        spanky_adaptive_power_evaluate_cooling_limit(
            1,
            1,
            75.0,
            low_rpms.as_ptr(),
            low_rpms.len(),
            COOLING_LIMIT_COOLDOWN_TICKS + 10,
            &mut max_fan
        ),
        0
    );
    assert_eq!(max_fan, 1849);

    // Diagnostics log throttle (strictly > 30s)
    assert_eq!(
        spanky_adaptive_power_should_log_runtime_diagnostics(1, DIAGNOSTICS_LOG_INTERVAL_TICKS),
        0
    );
    assert_eq!(
        spanky_adaptive_power_should_log_runtime_diagnostics(
            1,
            DIAGNOSTICS_LOG_INTERVAL_TICKS + 1
        ),
        1
    );
    assert_eq!(
        spanky_adaptive_power_should_log_runtime_diagnostics(
            0,
            DIAGNOSTICS_LOG_INTERVAL_TICKS + 1
        ),
        0
    );
}
