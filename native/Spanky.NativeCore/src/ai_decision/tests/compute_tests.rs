use super::super::engine::spanky_ai_decision_compute;
use super::super::signals::*;
use super::super::*;
use super::NOW;

struct Outcomes {
    confidence: i32,
    interval: i32,
    allow: u8,
    rounded_load: f64,
    rounded_pressure: f64,
    reason: u8,
}

#[derive(Clone, Copy)]
struct Case {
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

impl Case {
    fn idle() -> Case {
        Case {
            workload: WL_IDLE,
            real_idle: 1,
            game_active: 0,
            load_percent: 20.0,
            now_ticks: NOW,
            now_kind: KIND_UTC,
            health_present: 1,
            health_ticks: NOW - TICKS_PER_SECOND,
            health_kind: KIND_UTC,
            health_pressure: 0.5,
            health_interval: 60,
            require_fresh_self_health: 0,
            trusted_overhead: 0,
        }
    }

    fn run(self) -> Outcomes {
        let mut out = Outcomes {
            confidence: -1,
            interval: -1,
            allow: 2,
            rounded_load: -2.0,
            rounded_pressure: -2.0,
            reason: u8::MAX,
        };
        // SAFETY: every output points at a live local of the right type.
        let status = unsafe {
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
        assert_eq!(status, 0);
        out
    }
}

#[test]
fn a_quiet_idle_sample_allows_automation() {
    let out = Case::idle().run();
    assert_eq!(out.confidence, 100);
    assert_eq!(out.interval, 60);
    assert_eq!(out.allow, 1);
    assert_eq!(out.rounded_load, 20.0);
    assert_eq!(out.rounded_pressure, 0.5);
    assert_eq!(out.reason, R_STABLE_WINDOW);
}

#[test]
fn every_signal_stacks_and_the_last_reason_wins() {
    let mut case = Case::idle();
    case.workload = WL_INTERACTIVE;
    case.real_idle = 0;
    case.game_active = 1;
    case.load_percent = 75.0;
    case.health_pressure = 2.0;
    let out = case.run();
    assert_eq!(out.confidence, 0);
    assert_eq!(out.allow, 0);
    assert_eq!(out.rounded_pressure, 2.0);
    assert_eq!(out.reason, R_SELF_PRESSURE);
}

#[test]
fn the_low_tiers_penalise_without_changing_the_reason() {
    let mut case = Case::idle();
    case.load_percent = 45.0;
    case.health_pressure = 0.8;
    let out = case.run();
    assert_eq!(out.confidence, 82);
    assert_eq!(out.allow, 1);
    // Neither tier overwrites the reason, so the window stays stable.
    assert_eq!(out.reason, R_STABLE_WINDOW);
}

#[test]
fn a_missing_health_sample_zeroes_pressure_and_interval() {
    let mut case = Case::idle();
    case.health_present = 0;
    case.health_pressure = 99.0;
    case.health_interval = 1;
    let out = case.run();
    assert_eq!(out.rounded_pressure, 0.0);
    assert_eq!(out.interval, 60);
    assert_eq!(out.allow, 1);
}

#[test]
fn a_stale_health_sample_is_treated_as_missing() {
    let mut case = Case::idle();
    case.health_ticks = NOW - 301 * TICKS_PER_SECOND;
    case.health_pressure = 2.0;
    let out = case.run();
    assert_eq!(out.rounded_pressure, 0.0);
    assert_eq!(out.reason, R_STABLE_WINDOW);
}

#[test]
fn an_out_of_range_health_sample_is_capped() {
    let mut case = Case::idle();
    case.health_pressure = 42.0;
    case.health_interval = 10;
    let out = case.run();
    assert_eq!(out.rounded_pressure, 10.0);
    assert_eq!(out.interval, 240);
    assert_eq!(out.confidence, 65);
    assert_eq!(out.reason, R_SELF_PRESSURE);
}

#[test]
fn a_rounded_load_at_the_limit_becomes_a_boundary_reason() {
    let mut case = Case::idle();
    case.load_percent = 69.96;
    let out = case.run();
    assert_eq!(out.rounded_load, 70.0);
    assert_eq!(out.allow, 0);
    assert_eq!(out.reason, R_ROUNDED_BOUNDARY);
}

#[test]
fn forced_resets_follow_the_managed_precedence() {
    let mut unknown = Case::idle();
    unknown.workload = WL_UNKNOWN;
    let out = unknown.run();
    assert_eq!(out.confidence, 0);
    assert_eq!(out.reason, R_UNKNOWN_WORKLOAD);

    // An unusable load beats the unknown workload, exactly as in the managed
    // sequence of assignments.
    unknown.load_percent = f64::NAN;
    let out = unknown.run();
    assert_eq!(out.rounded_load, -1.0);
    assert_eq!(out.reason, R_INVALID_LOAD);

    let mut stale = Case::idle();
    stale.now_kind = 2;
    let out = stale.run();
    assert_eq!(out.reason, R_INVALID_TIMESTAMP);
}

#[test]
fn demanding_fresh_self_health_without_a_trusted_sample_fails_closed() {
    let mut case = Case::idle();
    case.require_fresh_self_health = 1;
    let out = case.run();
    assert_eq!(out.confidence, 0);
    assert_eq!(out.reason, R_SELF_TELEMETRY);

    case.trusted_overhead = 1;
    let out = case.run();
    assert_eq!(out.confidence, 100);
    assert_eq!(out.reason, R_STABLE_WINDOW);
}

#[test]
fn an_invalid_argument_is_refused() {
    let mut out = Outcomes {
        confidence: 0,
        interval: 0,
        allow: 0,
        rounded_load: 0.0,
        rounded_pressure: 0.0,
        reason: 0,
    };
    // SAFETY: the workload is the only rejected input; the outputs are live.
    let status = unsafe {
        spanky_ai_decision_compute(
            9,
            1,
            0,
            10.0,
            NOW,
            KIND_UTC,
            0,
            0,
            KIND_UTC,
            0.0,
            60,
            0,
            0,
            &mut out.confidence,
            &mut out.interval,
            &mut out.allow,
            &mut out.rounded_load,
            &mut out.rounded_pressure,
            &mut out.reason,
        )
    };
    assert_eq!(status, -1);
    // SAFETY: a null output short-circuits before any write.
    let status = unsafe {
        spanky_ai_decision_compute(
            WL_IDLE,
            1,
            0,
            10.0,
            NOW,
            KIND_UTC,
            0,
            0,
            KIND_UTC,
            0.0,
            60,
            0,
            0,
            std::ptr::null_mut(),
            &mut out.interval,
            &mut out.allow,
            &mut out.rounded_load,
            &mut out.rounded_pressure,
            &mut out.reason,
        )
    };
    assert_eq!(status, -1);
}

#[test]
fn the_normalisation_helpers_keep_their_bounds() {
    assert_eq!(normalized_pressure(false, 3.0), 0.0);
    assert_eq!(normalized_pressure(true, 3.0), 3.0);
    assert_eq!(normalized_pressure(true, f64::NAN), 10.0);
    assert_eq!(normalized_pressure(true, 10.5), 10.0);
    assert_eq!(normalized_interval(false, 45), 60);
    assert_eq!(normalized_interval(true, 45), 45);
    assert_eq!(normalized_interval(true, 44), 240);
    assert_eq!(normalized_interval(true, 241), 240);
    assert_eq!(decision_rounded_load(false, 50.0), -1.0);
    // Math.Round runs to even, so the tie lands on 50.2.
    assert_eq!(decision_rounded_load(true, 50.25), 50.2);
    assert_eq!(decision_reason(true, R_GAME), R_STABLE_WINDOW);
    assert_eq!(decision_reason(false, R_STABLE), R_ROUNDED_BOUNDARY);
    assert_eq!(decision_reason(false, R_GAME), R_GAME);
}
