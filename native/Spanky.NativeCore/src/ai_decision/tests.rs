use super::engine::spanky_ai_decision_compute;
use super::*;

const SECOND: i64 = TICKS_PER_SECOND;
const NOW: i64 = 1_000 * SECOND;

#[derive(Clone, Copy)]
struct Inputs {
    workload: i32,
    real_idle: u8,
    game_active: u8,
    load_percent: f64,
    now_ticks: i64,
    now_kind: u8,
    health_present: u8,
    health_ticks: i64,
    health_kind: u8,
    health_pressure: f64,
    health_interval: i32,
    require_fresh_self_health: u8,
    trusted_overhead: u8,
}

#[derive(Debug, PartialEq)]
struct Outputs {
    confidence: i32,
    interval: i32,
    allow: u8,
    rounded_load: f64,
    rounded_pressure: f64,
    reason: u8,
}

impl Inputs {
    /// An idle workload with a fresh, in-range self-health sample.
    fn healthy() -> Self {
        Self {
            workload: WL_IDLE,
            real_idle: 1,
            game_active: 0,
            load_percent: 10.0,
            now_ticks: NOW,
            now_kind: KIND_UTC,
            health_present: 1,
            health_ticks: NOW - SECOND,
            health_kind: KIND_UTC,
            health_pressure: 0.2,
            health_interval: 60,
            require_fresh_self_health: 0,
            trusted_overhead: 0,
        }
    }

    fn run(self) -> (i32, Outputs) {
        let mut out = Outputs {
            confidence: -1,
            interval: -1,
            allow: 255,
            rounded_load: -2.0,
            rounded_pressure: -2.0,
            reason: 255,
        };
        let code = unsafe {
            spanky_ai_decision_compute(
                self.workload,
                self.real_idle,
                self.game_active,
                self.load_percent,
                self.now_ticks,
                self.now_kind,
                self.health_present,
                self.health_ticks,
                self.health_kind,
                self.health_pressure,
                self.health_interval,
                self.require_fresh_self_health,
                self.trusted_overhead,
                &mut out.confidence,
                &mut out.interval,
                &mut out.allow,
                &mut out.rounded_load,
                &mut out.rounded_pressure,
                &mut out.reason,
            )
        };
        (code, out)
    }
}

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
