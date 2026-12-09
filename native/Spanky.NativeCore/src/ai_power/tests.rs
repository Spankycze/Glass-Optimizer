use std::mem::{offset_of, size_of};

use super::hysteresis::{
    hysteresis_allow_idle_entry, hysteresis_hold_balanced, hysteresis_hold_performance,
    TransitionWindow,
};
use super::mode::choose_mode;
use super::mode_lifecycle::spanky_ai_power_mode_values;
use super::signals::idle_allows_suggested;
use super::*;

const UTC: u8 = 1;
const NOW: i64 = 1_000_000_000;
const IDLE_MODE: i32 = 1;
const BALANCED_MODE: i32 = 2;
const PERFORMANCE_MODE: i32 = 3;

fn quiet_input() -> PowerModeInput {
    PowerModeInput {
        load: 25.0,
        raw_load: 25.0,
        package_power: f64::NAN,
        clock: 0.0,
        predicted_temperature: f64::NAN,
        confidence: 90.0,
        anomaly: 0.0,
        last_idle_exit_ticks: 0,
        last_transition_ticks: NOW - 1_000_000,
        now_ticks: NOW,
        workload: WL_IDLE,
        mode: BALANCED_MODE,
        game_active: 0,
        real_idle: 0,
        user_input_idle: 0,
        smart_enabled: 0,
        prefer_idle: 0,
        package_power_present: 0,
        last_idle_exit_kind: UTC,
        last_transition_kind: UTC,
        now_kind: UTC,
    }
}

fn empty_state() -> PowerModeState {
    PowerModeState {
        performance_votes: 0,
        idle_votes: 0,
        exit_votes: 0,
        thermal_votes: 0,
        deferred_transitions: 0,
    }
}

#[test]
fn power_mode_layouts_match_managed_mirrors() {
    // Pinned in 42fbd56; the offsets catch a reordered field the size check misses.
    assert_eq!(size_of::<PowerModeInput>(), 104);
    assert_eq!(offset_of!(PowerModeInput, load), 0);
    assert_eq!(offset_of!(PowerModeInput, last_idle_exit_ticks), 56);
    assert_eq!(offset_of!(PowerModeInput, workload), 80);
    assert_eq!(offset_of!(PowerModeInput, game_active), 88);
    assert_eq!(offset_of!(PowerModeInput, now_kind), 96);
    assert_eq!(size_of::<PowerModeState>(), 20);
    assert_eq!(offset_of!(PowerModeState, deferred_transitions), 16);
}

#[test]
fn mode_values_pair_epp_with_boost_demand() {
    // Davka 198: idle keeps EPP 26 with boost 4, performance 12/4, balanced 20/4.
    assert_eq!(spanky_ai_power_mode_values(IDLE_MODE), 26 | (4 << 8));
    assert_eq!(spanky_ai_power_mode_values(PERFORMANCE_MODE), 12 | (4 << 8));
    assert_eq!(spanky_ai_power_mode_values(BALANCED_MODE), 20 | (4 << 8));
    assert_eq!(spanky_ai_power_mode_values(-1), 20 | (4 << 8));
}

#[test]
fn idle_allows_suggested_requires_quiet_finite_evidence() {
    assert!(idle_allows_suggested(1, WL_IDLE, 85.0, 10.0, 5.0, 1, 20.0));
    assert!(idle_allows_suggested(
        1,
        WL_BACKGROUND,
        100.0,
        0.0,
        15.0,
        0,
        f64::NAN
    ));
    // A present-but-corrupt or hot package sensor is not evidence of idle.
    assert!(!idle_allows_suggested(
        1,
        WL_IDLE,
        85.0,
        10.0,
        5.0,
        1,
        f64::NAN
    ));
    assert!(!idle_allows_suggested(1, WL_IDLE, 85.0, 10.0, 5.0, 1, 55.5));
    assert!(!idle_allows_suggested(
        0,
        WL_IDLE,
        85.0,
        10.0,
        5.0,
        0,
        f64::NAN
    ));
    assert!(!idle_allows_suggested(
        1,
        WL_INTERACTIVE,
        85.0,
        10.0,
        5.0,
        0,
        f64::NAN
    ));
    assert!(!idle_allows_suggested(
        1,
        WL_IDLE,
        69.0,
        10.0,
        5.0,
        0,
        f64::NAN
    ));
    assert!(!idle_allows_suggested(
        1,
        WL_IDLE,
        85.0,
        35.0,
        5.0,
        0,
        f64::NAN
    ));
    assert!(!idle_allows_suggested(
        1,
        WL_IDLE,
        85.0,
        10.0,
        16.0,
        0,
        f64::NAN
    ));
}

#[test]
fn dwell_holds_gate_idle_entry_and_mode_exit() {
    // Idle re-entry is held for 30 s after an exit, and only for Utc stamps.
    assert!(!hysteresis_allow_idle_entry(
        1,
        0,
        0,
        NOW - 1,
        UTC,
        NOW,
        UTC
    ));
    assert!(hysteresis_allow_idle_entry(
        1,
        0,
        0,
        NOW - IDLE_REENTRY_DWELL_TICKS,
        UTC,
        NOW,
        UTC
    ));
    assert!(hysteresis_allow_idle_entry(1, 0, 0, 0, UTC, NOW, UTC));
    // A non-Utc exit stamp disables the hold, so re-entry is admitted at once.
    assert!(hysteresis_allow_idle_entry(1, 0, 0, NOW - 1, 0, NOW, UTC));
    assert!(!hysteresis_allow_idle_entry(0, 0, 0, 0, UTC, NOW, UTC));

    // Performance exit is held for 18 s while load stays above 20 %.
    assert!(hysteresis_hold_performance(NOW - 1, UTC, NOW, UTC, 25.0, 0));
    assert!(!hysteresis_hold_performance(
        NOW - MINIMUM_PERFORMANCE_DWELL_TICKS,
        UTC,
        NOW,
        UTC,
        25.0,
        0
    ));
    assert!(!hysteresis_hold_performance(
        NOW - 1,
        UTC,
        NOW,
        UTC,
        19.9,
        0
    ));
    assert!(!hysteresis_hold_performance(
        NOW - 1,
        UTC,
        NOW,
        UTC,
        25.0,
        1
    ));

    // Balanced recovery is held for 25 s only below 60 % load, calm and not urgent.
    let window = |last_ticks: i64| TransitionWindow {
        last_ticks,
        last_kind: UTC,
        now_ticks: NOW,
        now_kind: UTC,
    };
    assert!(hysteresis_hold_balanced(window(NOW - 1), 40.0, 40.0, 0, 0));
    assert!(!hysteresis_hold_balanced(window(NOW - 1), 60.0, 40.0, 0, 0));
    assert!(!hysteresis_hold_balanced(window(NOW - 1), 40.0, 60.0, 0, 0));
    assert!(!hysteresis_hold_balanced(window(NOW - 1), 40.0, 40.0, 1, 0));
    assert!(!hysteresis_hold_balanced(window(NOW - 1), 40.0, 40.0, 0, 1));
    assert!(!hysteresis_hold_balanced(
        window(NOW - BALANCED_RECOVERY_DWELL_TICKS),
        40.0,
        40.0,
        0,
        0
    ));
}

#[test]
fn performance_exit_defers_until_dwell_elapses() {
    let mut state = empty_state();
    let mut input = quiet_input();
    input.mode = PERFORMANCE_MODE;
    for _ in 0..4 {
        assert_eq!(choose_mode(&input, &mut state), PERFORMANCE_MODE);
    }
    // Four quiet ticks request the exit; the 18 s dwell still holds it.
    assert_eq!(state.deferred_transitions, 1);
    input.last_transition_ticks = NOW - MINIMUM_PERFORMANCE_DWELL_TICKS;
    assert_eq!(choose_mode(&input, &mut state), BALANCED_MODE);
}

#[test]
fn idle_reentry_waits_out_closing_dwell() {
    let mut state = empty_state();
    let mut input = quiet_input();
    input.load = 5.0;
    input.raw_load = 5.0;
    input.real_idle = 1;
    input.last_idle_exit_ticks = NOW - 10_000_000;
    for _ in 0..4 {
        assert_eq!(choose_mode(&input, &mut state), BALANCED_MODE);
    }
    input.last_idle_exit_ticks = NOW - IDLE_REENTRY_DWELL_TICKS;
    for _ in 0..3 {
        assert_eq!(choose_mode(&input, &mut state), BALANCED_MODE);
    }
    assert_eq!(choose_mode(&input, &mut state), IDLE_MODE);
}
