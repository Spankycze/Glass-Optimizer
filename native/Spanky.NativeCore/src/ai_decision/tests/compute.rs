use super::super::engine::spanky_ai_decision_compute;
use super::super::*;
use super::{Inputs, Outputs, NOW, SECOND};

#[test]
fn a_quiet_idle_context_is_published_as_a_stable_window() {
    let (code, out) = Inputs::healthy().run();
    assert_eq!(code, 0);
    assert_eq!(
        out,
        Outputs {
            confidence: 100,
            interval: 60,
            allow: 1,
            rounded_load: 10.0,
            rounded_pressure: 0.2,
            reason: R_STABLE_WINDOW,
        }
    );
}

#[test]
fn interactive_game_and_user_activity_penalties_accumulate() {
    let (code, out) = Inputs {
        workload: WL_INTERACTIVE,
        game_active: 1,
        real_idle: 0,
        ..Inputs::healthy()
    }
    .run();
    assert_eq!(code, 0);
    assert_eq!(out.confidence, 20);
    assert_eq!(out.reason, R_USER_ACTIVITY);
    assert_eq!(out.allow, 0);
}

#[test]
fn a_high_load_penalty_blocks_publication() {
    let (code, out) = Inputs {
        workload: WL_BACKGROUND,
        load_percent: 75.0,
        ..Inputs::healthy()
    }
    .run();
    assert_eq!(code, 0);
    assert_eq!(out.confidence, 80);
    assert_eq!(out.rounded_load, 75.0);
    assert_eq!(out.reason, R_HIGH_LOAD);
    assert_eq!(out.allow, 0);
}

#[test]
fn a_moderate_load_only_trims_the_confidence() {
    let (code, out) = Inputs {
        workload: WL_BACKGROUND,
        load_percent: 50.0,
        ..Inputs::healthy()
    }
    .run();
    assert_eq!(code, 0);
    assert_eq!(out.confidence, 92);
    assert_eq!(out.reason, R_STABLE_WINDOW);
    assert_eq!(out.allow, 1);
}

#[test]
fn self_pressure_over_the_limit_blocks_publication() {
    let (code, out) = Inputs {
        health_pressure: 1.2,
        ..Inputs::healthy()
    }
    .run();
    assert_eq!(code, 0);
    assert_eq!(out.confidence, 65);
    assert_eq!(out.rounded_pressure, 1.2);
    assert_eq!(out.reason, R_SELF_PRESSURE);
    assert_eq!(out.allow, 0);
}

#[test]
fn a_load_that_rounds_onto_the_limit_is_a_rounded_boundary() {
    let (code, out) = Inputs {
        load_percent: 69.96,
        ..Inputs::healthy()
    }
    .run();
    assert_eq!(code, 0);
    assert_eq!(out.confidence, 92);
    assert_eq!(out.rounded_load, 70.0);
    assert_eq!(out.reason, R_ROUNDED_BOUNDARY);
    assert_eq!(out.allow, 0);
}

#[test]
fn zeroing_overrides_keep_the_managed_order() {
    let (_, invalid_load) = Inputs {
        load_percent: f64::NAN,
        ..Inputs::healthy()
    }
    .run();
    assert_eq!(invalid_load.confidence, 0);
    assert_eq!(invalid_load.rounded_load, -1.0);
    assert_eq!(invalid_load.reason, R_INVALID_LOAD);

    let (_, stale_timestamp) = Inputs {
        now_kind: 2,
        ..Inputs::healthy()
    }
    .run();
    assert_eq!(stale_timestamp.confidence, 0);
    assert_eq!(stale_timestamp.interval, 60);
    assert_eq!(stale_timestamp.reason, R_INVALID_TIMESTAMP);

    let (_, untrusted_overhead) = Inputs {
        require_fresh_self_health: 1,
        ..Inputs::healthy()
    }
    .run();
    assert_eq!(untrusted_overhead.confidence, 0);
    assert_eq!(untrusted_overhead.reason, R_SELF_TELEMETRY);

    let (_, unknown_workload) = Inputs {
        workload: WL_UNKNOWN,
        ..Inputs::healthy()
    }
    .run();
    assert_eq!(unknown_workload.confidence, 0);
    assert_eq!(unknown_workload.reason, R_UNKNOWN_WORKLOAD);

    // An invalid timestamp outranks an invalid load, exactly as the sequential
    // managed checks did.
    let (_, both) = Inputs {
        load_percent: f64::NAN,
        now_kind: 2,
        ..Inputs::healthy()
    }
    .run();
    assert_eq!(both.reason, R_INVALID_TIMESTAMP);
}

#[test]
fn unusable_self_health_falls_back_to_neutral_values() {
    let (_, stale) = Inputs {
        health_ticks: NOW - 301 * SECOND,
        ..Inputs::healthy()
    }
    .run();
    assert_eq!(stale.interval, 60);
    assert_eq!(stale.rounded_pressure, 0.0);

    let (_, from_the_future) = Inputs {
        health_ticks: NOW + SECOND,
        ..Inputs::healthy()
    }
    .run();
    assert_eq!(from_the_future.interval, 60);

    let (_, wrong_kind) = Inputs {
        health_kind: 2,
        ..Inputs::healthy()
    }
    .run();
    assert_eq!(wrong_kind.interval, 60);

    let (_, impossible_pressure) = Inputs {
        health_pressure: f64::NAN,
        ..Inputs::healthy()
    }
    .run();
    assert_eq!(impossible_pressure.rounded_pressure, 10.0);

    let (_, too_fast) = Inputs {
        health_interval: 10,
        ..Inputs::healthy()
    }
    .run();
    assert_eq!(too_fast.interval, 240);

    let (_, too_slow) = Inputs {
        health_interval: 600,
        ..Inputs::healthy()
    }
    .run();
    assert_eq!(too_slow.interval, 240);
}

#[test]
fn an_out_of_range_workload_is_rejected() {
    let (code, _) = Inputs {
        workload: 5,
        ..Inputs::healthy()
    }
    .run();
    assert_eq!(code, -1);
}

#[test]
fn a_missing_output_buffer_fails_closed() {
    let mut confidence = 0;
    let mut interval = 0;
    let mut allow = 0;
    let mut load = 0.0;
    let mut pressure = 0.0;
    let code = unsafe {
        spanky_ai_decision_compute(
            WL_IDLE,
            1,
            0,
            10.0,
            NOW,
            KIND_UTC,
            1,
            NOW - SECOND,
            KIND_UTC,
            0.2,
            60,
            0,
            0,
            &mut confidence,
            &mut interval,
            &mut allow,
            &mut load,
            &mut pressure,
            std::ptr::null_mut(),
        )
    };
    assert_eq!(code, -1);
}
