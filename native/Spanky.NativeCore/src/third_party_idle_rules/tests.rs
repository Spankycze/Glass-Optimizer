use super::rules::identity::{
    spanky_third_party_is_same_startup_slot, spanky_third_party_validate_startup_commit_identity,
    spanky_third_party_validate_startup_restore_identity, REGISTRY_VIEW_64,
};
use super::rules::journal::{
    spanky_third_party_can_replace_journal_stamp, spanky_third_party_has_journal_stamp_changed,
    spanky_third_party_is_journal_metadata_probe_due,
    spanky_third_party_missing_journal_requires_fail_closed,
};
use super::rules::policies::{
    spanky_third_party_allow_passive_reference, spanky_third_party_classify_restore_reason,
    spanky_third_party_cpu_interval_usage, spanky_third_party_feedback_prune_action,
    spanky_third_party_has_valid_owner_telemetry, spanky_third_party_is_ui_feedback_eligible,
    spanky_third_party_is_within_active_scan_cooldown, spanky_third_party_should_emit_perf_report,
    spanky_third_party_should_keep_owned_entry, spanky_third_party_should_reset_idle_observation,
};
use super::{
    ThirdPartyOwnerTelemetryInput, ThirdPartyPassiveReferenceInput, DATE_KIND_UTC,
    FEEDBACK_PRUNE_EVICT_PASS1_30D, FEEDBACK_PRUNE_EVICT_PASS2_7D, FEEDBACK_PRUNE_KEEP,
    RESTORE_REASON_AI_OFF_OR_HOLD_EXPIRED, RESTORE_REASON_APP_IN_USE,
    RESTORE_REASON_EXTERNAL_NATIVE_OVERRIDE, RESTORE_REASON_NO_MEASURABLE_TREND,
    RESTORE_REASON_USER_KEEPS_APP,
};

fn utf16z(s: &str) -> Vec<u16> {
    s.encode_utf16().chain(std::iter::once(0)).collect()
}

#[test]
fn cpu_interval_usage_and_perf_report_cadence() {
    let mut delta = 0.0;
    let mut pct = 0.0;
    unsafe {
        assert_eq!(
            spanky_third_party_cpu_interval_usage(12.0, 14.0, 100.0, 8, &mut delta, &mut pct),
            1
        );
        assert!((delta - 2.0).abs() < 1e-9);
        assert!((pct - 0.25).abs() < 1e-9);
        assert_eq!(
            spanky_third_party_cpu_interval_usage(f64::NAN, 14.0, 100.0, 8, &mut delta, &mut pct),
            0
        );
        assert_eq!(
            spanky_third_party_cpu_interval_usage(14.0, 12.0, 100.0, 8, &mut delta, &mut pct),
            0
        );
        assert_eq!(
            spanky_third_party_cpu_interval_usage(
                12.0,
                14.0,
                100.0,
                8,
                std::ptr::null_mut(),
                &mut pct
            ),
            -1
        );
    }

    let now = 639_000_000_000_000_000i64;
    let min = 600_000_000i64;
    assert_eq!(
        spanky_third_party_should_emit_perf_report(now - 14 * min, now),
        0
    );
    assert_eq!(
        spanky_third_party_should_emit_perf_report(now - 15 * min, now),
        1
    );
}

#[test]
fn ui_feedback_eligibility_and_prune_actions() {
    let now = 639_000_000_000_000_000i64;
    let day = 864_000_000_000i64;
    assert_eq!(
        spanky_third_party_is_ui_feedback_eligible(now - 5 * day, now, 0, 0),
        1
    );
    assert_eq!(
        spanky_third_party_is_ui_feedback_eligible(now + 1, now, 0, 0),
        0
    );
    assert_eq!(
        spanky_third_party_is_ui_feedback_eligible(now - 15 * day, now, 0, 0),
        0
    );
    assert_eq!(
        spanky_third_party_is_ui_feedback_eligible(now - 15 * day, now, 1, 1),
        1
    );

    assert_eq!(
        spanky_third_party_feedback_prune_action(now - 31 * day, now, 0, 0),
        FEEDBACK_PRUNE_EVICT_PASS1_30D
    );
    assert_eq!(
        spanky_third_party_feedback_prune_action(now - 31 * day, now, 1, 0),
        FEEDBACK_PRUNE_KEEP
    );
    assert_eq!(
        spanky_third_party_feedback_prune_action(now - 10 * day, now, 0, 0),
        FEEDBACK_PRUNE_EVICT_PASS2_7D
    );
    assert_eq!(
        spanky_third_party_feedback_prune_action(now - 7 * day, now, 0, 0),
        FEEDBACK_PRUNE_KEEP
    );
}

#[test]
fn tick_cooldown_reset_hold_passive_reference_and_restore_reason() {
    let now = 639_000_000_000_000_000i64;
    let min = 600_000_000i64;
    let hour = 60 * min;

    assert_eq!(
        spanky_third_party_should_reset_idle_observation(0, 1, 1, 0),
        1
    );
    assert_eq!(
        spanky_third_party_should_reset_idle_observation(1, 0, 0, 0),
        1
    );
    assert_eq!(
        spanky_third_party_should_reset_idle_observation(1, 1, 0, 1),
        1
    );
    assert_eq!(
        spanky_third_party_should_reset_idle_observation(1, 0, 1, 0),
        0
    );

    assert_eq!(
        spanky_third_party_is_within_active_scan_cooldown(0, 1, 1, 1, now - 30 * 10_000_000, now),
        1
    );
    assert_eq!(
        spanky_third_party_is_within_active_scan_cooldown(0, 1, 1, 1, now - min, now),
        0
    );
    assert_eq!(
        spanky_third_party_is_within_active_scan_cooldown(0, 1, 1, 0, now - 2 * min, now),
        1
    );
    assert_eq!(
        spanky_third_party_is_within_active_scan_cooldown(1, 1, 1, 0, now - 2 * min, now),
        0
    );

    assert_eq!(
        spanky_third_party_should_keep_owned_entry(1, 1, 0, 0, 0, 0, 0),
        1
    );
    assert_eq!(
        spanky_third_party_should_keep_owned_entry(1, 1, 0, 1, 0, 0, 0),
        0
    );

    let passive_in = ThirdPartyPassiveReferenceInput {
        enabled: 1,
        services_enabled: 1,
        trusted_preferences: 1,
        user_keeps_app: 0,
        no_gain_rollback: 0,
        app_active: 0,
        can_optimize_now: 1,
        game_active: 0,
        owner_is_service: 1,
        owner_pending: 0,
        applied_utc_kind: DATE_KIND_UTC,
        externally_restored: 0,
        prior_positive_trend: 1,
        has_baseline_cpu: 1,
        has_baseline_ram: 1,
        reserved: 0,
        feedback_samples: 3,
        reserved2: 0,
        applied_utc_ticks: now - 6 * hour,
        now_utc_ticks: now,
    };
    unsafe {
        assert_eq!(spanky_third_party_allow_passive_reference(&passive_in), 1);
        let too_soon = ThirdPartyPassiveReferenceInput {
            applied_utc_ticks: now - 5 * hour,
            ..passive_in
        };
        assert_eq!(spanky_third_party_allow_passive_reference(&too_soon), 0);
    }

    assert_eq!(
        spanky_third_party_classify_restore_reason(1, 1, 1, 1),
        RESTORE_REASON_USER_KEEPS_APP
    );
    assert_eq!(
        spanky_third_party_classify_restore_reason(0, 1, 1, 1),
        RESTORE_REASON_NO_MEASURABLE_TREND
    );
    assert_eq!(
        spanky_third_party_classify_restore_reason(0, 0, 1, 1),
        RESTORE_REASON_APP_IN_USE
    );
    assert_eq!(
        spanky_third_party_classify_restore_reason(0, 0, 0, 1),
        RESTORE_REASON_EXTERNAL_NATIVE_OVERRIDE
    );
    assert_eq!(
        spanky_third_party_classify_restore_reason(0, 0, 0, 0),
        RESTORE_REASON_AI_OFF_OR_HOLD_EXPIRED
    );
}

#[test]
fn startup_slot_commit_and_restore_identity_rules() {
    let reg = utf16z("Registry");
    let run = utf16z(r"Software\Microsoft\Windows\CurrentVersion\Run");
    let run_lower = utf16z(r"software\microsoft\windows\currentversion\run");
    let name = utf16z("Spotify");
    let cmd = utf16z(r"C:\Apps\Spotify.exe");
    let owner_id =
        utf16z(r"CurrentUser|Registry64|Software\Microsoft\Windows\CurrentVersion\Run|Spotify");
    let disabled_id = utf16z(
        r"CurrentUser|Registry64|Software\Microsoft\Windows\CurrentVersion\Run\SpankyhoDisabled|Spotify",
    );

    unsafe {
        assert_eq!(
            spanky_third_party_is_same_startup_slot(
                reg.as_ptr(),
                1,
                REGISTRY_VIEW_64,
                REGISTRY_VIEW_64,
                name.as_ptr(),
                name.as_ptr(),
                run.as_ptr(),
                run_lower.as_ptr(),
            ),
            1
        );
        assert_eq!(
            spanky_third_party_validate_startup_commit_identity(
                1,
                1,
                REGISTRY_VIEW_64,
                run.as_ptr(),
                name.as_ptr(),
                owner_id.as_ptr(),
            ),
            1
        );
        assert_eq!(
            spanky_third_party_validate_startup_commit_identity(
                0,
                1,
                REGISTRY_VIEW_64,
                run.as_ptr(),
                name.as_ptr(),
                owner_id.as_ptr(),
            ),
            0
        );
        assert_eq!(
            spanky_third_party_validate_startup_restore_identity(
                1,
                1,
                0,
                1,
                REGISTRY_VIEW_64,
                REGISTRY_VIEW_64,
                run.as_ptr(),
                run_lower.as_ptr(),
                name.as_ptr(),
                name.as_ptr(),
                cmd.as_ptr(),
                cmd.as_ptr(),
                owner_id.as_ptr(),
                disabled_id.as_ptr(),
            ),
            1
        );
        assert_eq!(
            spanky_third_party_validate_startup_restore_identity(
                1,
                1,
                0,
                1,
                REGISTRY_VIEW_64,
                REGISTRY_VIEW_64,
                run.as_ptr(),
                run_lower.as_ptr(),
                name.as_ptr(),
                name.as_ptr(),
                cmd.as_ptr(),
                cmd.as_ptr(),
                owner_id.as_ptr(),
                owner_id.as_ptr(),
            ),
            0
        );
    }
}

#[test]
fn owner_telemetry_and_journal_stamp_rules() {
    let now = 639_000_000_000_000_000i64;
    let sec = 10_000_000i64;
    let telem = ThirdPartyOwnerTelemetryInput {
        feedback_samples: 2,
        has_baseline_cpu: 1,
        has_baseline_ram: 1,
        has_min_cpu: 1,
        has_max_cpu: 1,
        has_min_ram: 1,
        has_max_ram: 1,
        last_sample_kind: DATE_KIND_UTC,
        pending: 0,
        reserved: [0; 4],
        sum_cpu_percent: 25.0,
        sum_ram_mib: 8192.0,
        baseline_cpu_percent: 12.5,
        baseline_ram_mib: 4096.0,
        min_cpu_percent: 10.0,
        max_cpu_percent: 15.0,
        min_ram_mib: 4000.0,
        max_ram_mib: 4200.0,
        applied_utc_ticks: now - 120 * sec,
        last_sample_utc_ticks: now - 30 * sec,
        now_utc_ticks: now,
    };
    unsafe {
        assert_eq!(spanky_third_party_has_valid_owner_telemetry(&telem), 1);
        let bad_pending = ThirdPartyOwnerTelemetryInput {
            pending: 1,
            ..telem
        };
        assert_eq!(
            spanky_third_party_has_valid_owner_telemetry(&bad_pending),
            0
        );
        let bad_ram = ThirdPartyOwnerTelemetryInput {
            baseline_ram_mib: 0.0,
            ..telem
        };
        assert_eq!(spanky_third_party_has_valid_owner_telemetry(&bad_ram), 0);
    }

    assert_eq!(
        spanky_third_party_has_journal_stamp_changed(1, 100, now, 1, 100, now),
        0
    );
    assert_eq!(
        spanky_third_party_has_journal_stamp_changed(1, 100, now, 1, 101, now),
        1
    );
    assert_eq!(
        spanky_third_party_can_replace_journal_stamp(1, 1, 100, now, 1, 100, now),
        1
    );
    assert_eq!(
        spanky_third_party_can_replace_journal_stamp(0, 1, 100, now, 1, 100, now),
        0
    );
    assert_eq!(
        spanky_third_party_is_journal_metadata_probe_due(now - 5 * sec, DATE_KIND_UTC, now),
        0
    );
    assert_eq!(
        spanky_third_party_is_journal_metadata_probe_due(now - 10 * sec, DATE_KIND_UTC, now),
        1
    );
    assert_eq!(
        spanky_third_party_missing_journal_requires_fail_closed(1, 1, 0, 0),
        1
    );
    assert_eq!(
        spanky_third_party_missing_journal_requires_fail_closed(1, 0, 0, 0),
        0
    );
    assert_eq!(
        spanky_third_party_missing_journal_requires_fail_closed(0, 0, 1, 0),
        1
    );
}
