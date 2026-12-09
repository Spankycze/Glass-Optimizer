use super::super::engine::spanky_ai_engine2_evaluate;
use super::super::*;
use super::NOW;

#[derive(Clone, Copy)]
struct EngineCase {
    context_present: u8,
    context_ticks: i64,
    context_kind: u8,
    workload: i32,
    real_idle: u8,
    game_active: u8,
    load_percent: f64,
    self_pressure: f64,
    maintenance_interval_seconds: i32,
    confidence: i32,
    allow_background_mutation: u8,
    now_ticks: i64,
    now_kind: u8,
    experiment_active: u8,
}

fn engine_case() -> EngineCase {
    EngineCase {
        context_present: 1,
        context_ticks: NOW - 5 * TICKS_PER_SECOND,
        context_kind: KIND_UTC,
        workload: WL_BACKGROUND,
        real_idle: 1,
        game_active: 0,
        load_percent: 20.0,
        self_pressure: 0.5,
        maintenance_interval_seconds: 60,
        confidence: 90,
        allow_background_mutation: 1,
        now_ticks: NOW,
        now_kind: KIND_UTC,
        experiment_active: 0,
    }
}

fn run_engine(case: EngineCase) -> (i32, i32, i32, u8) {
    let mut phase = -1;
    let mut confidence = -1;
    let mut interval = -1;
    let mut reason = u8::MAX;
    // SAFETY: every output points at a live local of the right type.
    let status = unsafe {
        spanky_ai_engine2_evaluate(
            case.context_present,
            case.context_ticks,
            case.context_kind,
            case.workload,
            case.real_idle,
            case.game_active,
            case.load_percent,
            case.self_pressure,
            case.maintenance_interval_seconds,
            case.confidence,
            case.allow_background_mutation,
            case.now_ticks,
            case.now_kind,
            case.experiment_active,
            &mut phase,
            &mut confidence,
            &mut interval,
            &mut reason,
        )
    };
    assert_eq!(status, 0);
    (phase, confidence, interval, reason)
}

#[test]
fn a_measured_window_is_the_only_automating_phase() {
    assert_eq!(run_engine(engine_case()), (2, 90, 60, R_MEASURED_WINDOW));
    let mut blocked = engine_case();
    blocked.allow_background_mutation = 0;
    assert_eq!(run_engine(blocked), (1, 90, 60, R_PASSTHROUGH));
    let mut low = engine_case();
    low.confidence = 71;
    assert_eq!(run_engine(low), (1, 71, 60, R_PASSTHROUGH));
}

#[test]
fn a_stale_or_misaimed_context_resets_the_window() {
    let mut missing = engine_case();
    missing.context_present = 0;
    assert_eq!(run_engine(missing), (0, 0, 60, R_STALE_CONTEXT));
    let mut old = engine_case();
    old.context_ticks = NOW - 16 * TICKS_PER_SECOND;
    assert_eq!(run_engine(old), (0, 0, 60, R_STALE_CONTEXT));
    let mut future = engine_case();
    future.context_ticks = NOW + 1;
    assert_eq!(run_engine(future), (0, 0, 60, R_STALE_CONTEXT));
    let mut local = engine_case();
    local.context_kind = 2;
    assert_eq!(run_engine(local), (0, 0, 60, R_STALE_CONTEXT));
    let mut now_local = engine_case();
    now_local.now_kind = 2;
    assert_eq!(run_engine(now_local), (0, 0, 60, R_STALE_CONTEXT));
}

#[test]
fn metadata_and_telemetry_fail_closed_with_a_long_interval() {
    let mut confidence = engine_case();
    confidence.confidence = 101;
    assert_eq!(run_engine(confidence), (0, 0, 240, R_INVALID_METADATA));
    let mut interval = engine_case();
    interval.maintenance_interval_seconds = 44;
    assert_eq!(run_engine(interval), (0, 0, 240, R_INVALID_METADATA));
    let mut load = engine_case();
    load.load_percent = f64::NAN;
    assert_eq!(run_engine(load), (0, 0, 240, R_INVALID_TELEMETRY));
    let mut pressure = engine_case();
    pressure.self_pressure = 10.5;
    assert_eq!(run_engine(pressure), (0, 0, 240, R_INVALID_TELEMETRY));
}

#[test]
fn protection_rules_fire_in_the_documented_order() {
    let mut pressure = engine_case();
    pressure.self_pressure = 1.2;
    assert_eq!(run_engine(pressure), (1, 90, 60, R_SYSTEM_PRESSURE));
    let mut busy_user = engine_case();
    busy_user.self_pressure = 1.2;
    busy_user.real_idle = 0;
    assert_eq!(run_engine(busy_user), (1, 90, 60, R_SYSTEM_PRESSURE));
    let mut idle_missing = engine_case();
    idle_missing.real_idle = 0;
    idle_missing.game_active = 1;
    assert_eq!(run_engine(idle_missing), (1, 90, 60, R_USER_PROTECTED));
    let mut game = engine_case();
    game.game_active = 1;
    assert_eq!(run_engine(game), (1, 90, 60, R_FOREGROUND_PROTECTED));
    let mut interactive = engine_case();
    interactive.workload = WL_INTERACTIVE;
    assert_eq!(run_engine(interactive), (1, 90, 60, R_FOREGROUND_PROTECTED));
    let mut experiment = engine_case();
    experiment.experiment_active = 1;
    assert_eq!(run_engine(experiment), (1, 90, 60, R_EXPERIMENT_ACTIVE));
}

#[test]
fn the_engine_refuses_invalid_arguments() {
    let mut case = engine_case();
    case.workload = 9;
    let mut phase = 0;
    let mut confidence = 0;
    let mut interval = 0;
    let mut reason = 0;
    // SAFETY: every output is a live local; the workload is the rejected input.
    let status = unsafe {
        spanky_ai_engine2_evaluate(
            case.context_present,
            case.context_ticks,
            case.context_kind,
            case.workload,
            case.real_idle,
            case.game_active,
            case.load_percent,
            case.self_pressure,
            case.maintenance_interval_seconds,
            case.confidence,
            case.allow_background_mutation,
            case.now_ticks,
            case.now_kind,
            case.experiment_active,
            &mut phase,
            &mut confidence,
            &mut interval,
            &mut reason,
        )
    };
    assert_eq!(status, -1);
}
