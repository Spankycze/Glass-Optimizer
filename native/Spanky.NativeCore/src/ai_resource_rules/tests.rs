use super::rules::cadence::{
    spanky_ai_resource_adaptive_scan_interval_ticks, spanky_ai_resource_adjust_forecast_cadence,
    spanky_ai_resource_allow_safe_maintenance_window, spanky_ai_resource_is_cached_probe_fresh,
    spanky_ai_resource_should_run_deep_scan, spanky_ai_resource_should_skip_health_write,
};
use super::rules::gates::{
    evaluate_tick_gates, AiResourceTickGateInput, TICK_GATE_ALLOW_INACTIVE_APP_STARTUP,
    TICK_GATE_ALLOW_STORAGE_GUARDIAN, TICK_GATE_BLOCKED_BY_FOREIGN_EXPERIMENT,
    TICK_GATE_CAN_OPTIMIZE_THIRD_PARTY_NOW, TICK_GATE_INVENTORY_PRESSURE,
    TICK_GATE_MAY_OBSERVE_DORMANT_APP,
};
use super::rules::tasks::{
    spanky_ai_resource_aggregate_health_counts, spanky_ai_resource_short_task_start_index,
    AiResourceHealthCountInput, AiResourceHealthCountOutput,
};
use super::rules::text::{
    classify_bom_slice, spanky_ai_resource_classify_action_kind, spanky_ai_resource_classify_bom,
    ACTION_KIND_AI_RESTORE, ACTION_KIND_AUTOMATIC_OPT_OUT, ACTION_KIND_EXTERNAL_OVERRIDE,
    ACTION_KIND_OWNERSHIP_RECOVERED, ACTION_SCOPE_MAINTENANCE_TASK, ACTION_SCOPE_OPTIONAL_TASK,
    ACTION_SCOPE_PNP_DEVICE, ACTION_SCOPE_SEARCH, ACTION_SCOPE_SERVICE_OPT_OUT, BOM_UTF16_BE,
    BOM_UTF16_LE, BOM_UTF32_BE, BOM_UTF32_LE, BOM_UTF8, BOM_UTF8_NONE,
};

fn utf16z(s: &str) -> Vec<u16> {
    s.encode_utf16().chain(std::iter::once(0)).collect()
}

#[test]
fn bom_classification_checks_utf32_before_utf16_and_utf8() {
    assert_eq!(classify_bom_slice(&[]), BOM_UTF8_NONE);
    assert_eq!(classify_bom_slice(b"[]"), BOM_UTF8_NONE);
    assert_eq!(classify_bom_slice(&[0xEF, 0xBB, 0xBF, b'[']), BOM_UTF8);
    assert_eq!(classify_bom_slice(&[0xFF, 0xFE, 0x00, 0x00, b'[']), BOM_UTF32_LE);
    assert_eq!(classify_bom_slice(&[0x00, 0x00, 0xFE, 0xFF, b'[']), BOM_UTF32_BE);
    assert_eq!(classify_bom_slice(&[0xFF, 0xFE, b'[', 0x00]), BOM_UTF16_LE);
    assert_eq!(classify_bom_slice(&[0xFE, 0xFF, 0x00, b'[']), BOM_UTF16_BE);
    unsafe {
        assert_eq!(spanky_ai_resource_classify_bom(std::ptr::null(), 0), BOM_UTF8_NONE);
        assert_eq!(spanky_ai_resource_classify_bom(std::ptr::null(), 4), -1);
    }
}

#[test]
fn action_kind_classification_matches_all_five_scopes() {
    unsafe {
        assert_eq!(
            spanky_ai_resource_classify_action_kind(
                ACTION_SCOPE_SEARCH,
                utf16z("WSearch RESTORED").as_ptr()
            ),
            ACTION_KIND_AI_RESTORE
        );
        assert_eq!(
            spanky_ai_resource_classify_action_kind(
                ACTION_SCOPE_SEARCH,
                utf16z("WSearch disabled").as_ptr()
            ),
            ACTION_KIND_AUTOMATIC_OPT_OUT
        );
        assert_eq!(
            spanky_ai_resource_classify_action_kind(
                ACTION_SCOPE_SERVICE_OPT_OUT,
                utf16z("External user change").as_ptr()
            ),
            ACTION_KIND_EXTERNAL_OVERRIDE
        );
        assert_eq!(
            spanky_ai_resource_classify_action_kind(
                ACTION_SCOPE_PNP_DEVICE,
                utf16z("Device manually changed").as_ptr()
            ),
            ACTION_KIND_EXTERNAL_OVERRIDE
        );
        assert_eq!(
            spanky_ai_resource_classify_action_kind(
                ACTION_SCOPE_PNP_DEVICE,
                utf16z("Device ownership recovered").as_ptr()
            ),
            ACTION_KIND_OWNERSHIP_RECOVERED
        );
        assert_eq!(
            spanky_ai_resource_classify_action_kind(
                ACTION_SCOPE_MAINTENANCE_TASK,
                utf16z("Task recovered from journal").as_ptr()
            ),
            ACTION_KIND_OWNERSHIP_RECOVERED
        );
        assert_eq!(
            spanky_ai_resource_classify_action_kind(
                ACTION_SCOPE_OPTIONAL_TASK,
                utf16z("Scheduled tasks restored: 2").as_ptr()
            ),
            ACTION_KIND_AI_RESTORE
        );
        assert_eq!(
            spanky_ai_resource_classify_action_kind(
                ACTION_SCOPE_OPTIONAL_TASK,
                utf16z("scheduled tasks restored: 2").as_ptr()
            ),
            ACTION_KIND_AUTOMATIC_OPT_OUT
        );
        assert_eq!(
            spanky_ai_resource_classify_action_kind(99, utf16z("x").as_ptr()),
            -1
        );
        assert_eq!(
            spanky_ai_resource_classify_action_kind(ACTION_SCOPE_SEARCH, std::ptr::null()),
            -1
        );
    }
}

#[test]
fn tick_gates_evaluate_pressure_dormant_and_foreign_experiment() {
    let input = AiResourceTickGateInput {
        config_enabled: 1,
        self_optimization_enabled: 1,
        recover_interrupted_trials: 0,
        game_active: 0,
        experiment_active: 0,
        experiment_owned_by_maintenance: 0,
        has_smoothness: 1,
        smoothness_is_normal: 1,
        smoothness_game_active: 0,
        smoothness_is_fresh_90s: 1,
        comparable_quiet_sample: 1,
        real_idle: 1,
        may_start_optional_work: 1,
        reserved: [0; 3],
        load_percent: 15.0,
        smoothness_cpu_load_percent: 22.0,
        smoothness_free_ram_gib: 4.0,
    };
    let mask = evaluate_tick_gates(&input).unwrap_or(-1);
    assert_eq!(mask & TICK_GATE_INVENTORY_PRESSURE, 0);
    assert_ne!(mask & TICK_GATE_ALLOW_STORAGE_GUARDIAN, 0);
    assert_ne!(mask & TICK_GATE_MAY_OBSERVE_DORMANT_APP, 0);
    assert_ne!(mask & TICK_GATE_ALLOW_INACTIVE_APP_STARTUP, 0);
    assert_ne!(mask & TICK_GATE_CAN_OPTIMIZE_THIRD_PARTY_NOW, 0);
    assert_eq!(mask & TICK_GATE_BLOCKED_BY_FOREIGN_EXPERIMENT, 0);

    let high_cpu_observe = AiResourceTickGateInput {
        smoothness_cpu_load_percent: 55.0,
        load_percent: 24.0,
        ..input
    };
    let mask2 = evaluate_tick_gates(&high_cpu_observe).unwrap_or(-1);
    assert_eq!(mask2 & TICK_GATE_ALLOW_STORAGE_GUARDIAN, 0);
    assert_ne!(mask2 & TICK_GATE_MAY_OBSERVE_DORMANT_APP, 0);
    assert_eq!(mask2 & TICK_GATE_ALLOW_INACTIVE_APP_STARTUP, 0);
    assert_ne!(mask2 & TICK_GATE_CAN_OPTIMIZE_THIRD_PARTY_NOW, 0);

    let foreign = AiResourceTickGateInput {
        experiment_active: 1,
        experiment_owned_by_maintenance: 0,
        ..input
    };
    let mask3 = evaluate_tick_gates(&foreign).unwrap_or(-1);
    assert_ne!(mask3 & TICK_GATE_INVENTORY_PRESSURE, 0);
    assert_ne!(mask3 & TICK_GATE_BLOCKED_BY_FOREIGN_EXPERIMENT, 0);
    assert_eq!(mask3 & TICK_GATE_MAY_OBSERVE_DORMANT_APP, 0);
}

#[test]
fn forecast_cadence_and_safe_maintenance_window() {
    assert_eq!(
        spanky_ai_resource_adjust_forecast_cadence(60, 24, 1),
        120
    );
    assert_eq!(
        spanky_ai_resource_adjust_forecast_cadence(180, 48, 1),
        240
    );
    assert_eq!(
        spanky_ai_resource_adjust_forecast_cadence(300, 48, 1),
        300
    );
    assert_eq!(
        spanky_ai_resource_adjust_forecast_cadence(60, 23, 1),
        60
    );
    assert_eq!(
        spanky_ai_resource_adjust_forecast_cadence(60, 24, 0),
        60
    );
    assert_eq!(
        spanky_ai_resource_adjust_forecast_cadence(-1, 24, 1),
        -1
    );

    assert_eq!(
        spanky_ai_resource_allow_safe_maintenance_window(0, 0, 1, 1, 1, 0, 1),
        1
    );
    assert_eq!(
        spanky_ai_resource_allow_safe_maintenance_window(1, 0, 1, 1, 1, 0, 1),
        0
    );
    assert_eq!(
        spanky_ai_resource_allow_safe_maintenance_window(0, 0, 1, 1, 1, 1, 1),
        0
    );
    assert_eq!(
        spanky_ai_resource_allow_safe_maintenance_window(2, 0, 1, 1, 1, 0, 1),
        -1
    );
}

#[test]
fn probe_freshness_deep_scan_and_adaptive_interval() {
    let now = 639_000_000_000_000_000i64;
    let sec = 10_000_000i64;
    assert_eq!(
        spanky_ai_resource_is_cached_probe_fresh(now + 10 * sec, now, 30 * sec),
        1
    );
    assert_eq!(
        spanky_ai_resource_is_cached_probe_fresh(now + 31 * sec, now, 30 * sec),
        0
    );
    assert_eq!(
        spanky_ai_resource_is_cached_probe_fresh(now, now, 30 * sec),
        0
    );
    assert_eq!(
        spanky_ai_resource_is_cached_probe_fresh(now + 10 * sec, now, 0),
        0
    );

    assert_eq!(spanky_ai_resource_should_run_deep_scan(0, now, 60 * sec), 1);
    assert_eq!(
        spanky_ai_resource_should_run_deep_scan(now - 30 * sec, now, 60 * sec),
        0
    );
    assert_eq!(
        spanky_ai_resource_should_run_deep_scan(now - 60 * sec, now, 60 * sec),
        1
    );
    assert_eq!(
        spanky_ai_resource_should_run_deep_scan(now + 5 * sec, now, 60 * sec),
        1
    );

    let mut scaled = 0i64;
    unsafe {
        assert_eq!(
            spanky_ai_resource_adaptive_scan_interval_ticks(300 * sec, 49.9, &mut scaled),
            1
        );
        assert_eq!(scaled, 300 * sec);
        assert_eq!(
            spanky_ai_resource_adaptive_scan_interval_ticks(300 * sec, 50.0, &mut scaled),
            1
        );
        assert_eq!(scaled, 600 * sec);
        assert_eq!(
            spanky_ai_resource_adaptive_scan_interval_ticks(300 * sec, 100.0, &mut scaled),
            1
        );
        assert_eq!(scaled, 900 * sec);
        assert_eq!(
            spanky_ai_resource_adaptive_scan_interval_ticks(300 * sec, f64::NAN, &mut scaled),
            1
        );
        assert_eq!(scaled, 300 * sec);
    }
}

#[test]
fn health_write_skip_aggregation_and_short_task() {
    let now = 639_000_000_000_000_000i64;
    let min = 600_000_000i64;
    assert_eq!(
        spanky_ai_resource_should_skip_health_write(1, 1, now - min, now, 2 * min),
        1
    );
    assert_eq!(
        spanky_ai_resource_should_skip_health_write(1, 1, now - 2 * min, now, 2 * min),
        0
    );
    assert_eq!(
        spanky_ai_resource_should_skip_health_write(1, 0, now - min, now, 2 * min),
        0
    );
    assert_eq!(
        spanky_ai_resource_should_skip_health_write(1, 1, 0, now, 2 * min),
        0
    );

    let input = AiResourceHealthCountInput {
        managed: 2,
        sleeping: 1,
        blocked: 3,
        service_managed: 1,
        task_managed: 1,
        driver_managed: 0,
        optional_task_managed_count: 2,
        search_managed: 1,
        bluetooth_managed: 1,
        location_managed: 0,
        unused_pnp_managed: 1,
        search_maintenance_task_managed: 1,
        reserved: [0; 3],
    };
    let mut out = AiResourceHealthCountOutput {
        managed: 0,
        sleeping: 0,
        blocked: 0,
        service_managed: 0,
        task_managed: 0,
        driver_managed: 0,
    };
    unsafe {
        assert_eq!(spanky_ai_resource_aggregate_health_counts(&input, &mut out), 1);
    }
    assert_eq!(
        out,
        AiResourceHealthCountOutput {
            managed: 8,
            sleeping: 7,
            blocked: 3,
            service_managed: 3,
            task_managed: 4,
            driver_managed: 1,
        }
    );

    unsafe {
        assert_eq!(
            spanky_ai_resource_short_task_start_index(
                utf16z(r"\Microsoft\Windows\Maps\MapsToastTask").as_ptr()
            ),
            24
        );
        assert_eq!(
            spanky_ai_resource_short_task_start_index(utf16z("PlainTask").as_ptr()),
            0
        );
        assert_eq!(
            spanky_ai_resource_short_task_start_index(utf16z(r"\Trailing\").as_ptr()),
            0
        );
    }
}
