use super::hysteresis::*;
use super::mode::*;
use super::mode_lifecycle::*;
use super::signals::*;
use super::validity::*;
use super::*;

const UTC: u8 = 1;
const BALANCED: i32 = 2;
const PERFORMANCE: i32 = 3;
const IDLE_MODE: i32 = 1;

fn quiet() -> PowerModeInput {
    PowerModeInput {
        load: 5.0,
        raw_load: 5.0,
        package_power: f64::NAN,
        clock: 1_200.0,
        predicted_temperature: 45.0,
        confidence: 90.0,
        anomaly: 10.0,
        last_idle_exit_ticks: 0,
        last_transition_ticks: 0,
        now_ticks: 50_000_000,
        workload: WL_IDLE,
        mode: BALANCED,
        game_active: 0,
        real_idle: 1,
        user_input_idle: 1,
        smart_enabled: 1,
        prefer_idle: 1,
        package_power_present: 0,
        last_idle_exit_kind: UTC,
        last_transition_kind: UTC,
        now_kind: UTC,
    }
}

fn fresh_state() -> PowerModeState {
    PowerModeState {
        performance_votes: 0,
        idle_votes: 0,
        exit_votes: 0,
        thermal_votes: 0,
        deferred_transitions: 0,
    }
}

fn window(last_ticks: i64) -> TransitionWindow {
    TransitionWindow {
        last_ticks,
        last_kind: UTC,
        now_ticks: last_ticks + 1_000,
        now_kind: UTC,
    }
}

#[test]
fn ffi_structs_stay_pinned() {
    assert_eq!(std::mem::size_of::<PowerModeInput>(), 104);
    assert_eq!(std::mem::size_of::<PowerModeState>(), 20);
}

#[test]
fn mode_values_keep_the_tuned_idle_ramp() {
    // Idle asks for EPP 26 with boost 4 since source 17.243.0.
    assert_eq!(spanky_ai_power_mode_values(IDLE_MODE), 26 | (4 << 8));
    assert_eq!(spanky_ai_power_mode_values(BALANCED), 20 | (4 << 8));
    assert_eq!(spanky_ai_power_mode_values(PERFORMANCE), 12 | (4 << 8));
    assert_eq!(spanky_ai_power_mode_values(0), 20 | (4 << 8));
    assert_eq!(spanky_ai_power_mode_values(-7), 20 | (4 << 8));
}

#[test]
fn dwell_windows_require_utc_and_a_short_positive_elapsed() {
    assert!(during(1_000, UTC, 1_100, UTC, 200));
    assert!(!during(1_000, UTC, 1_300, UTC, 200));
    assert!(!during(1_000, 2, 1_100, UTC, 200));
    assert!(!during(1_000, UTC, 1_100, 0, 200));
    assert!(!during(0, UTC, 100, UTC, 200));
    assert!(!during(1_000, UTC, 900, UTC, 200));
}

#[test]
fn idle_admission_accepts_only_clean_sensors() {
    assert!(idle_allows_suggested(
        1,
        WL_IDLE,
        90.0,
        10.0,
        5.0,
        0,
        f64::NAN
    ));
    assert!(idle_allows_suggested(
        1,
        WL_BACKGROUND,
        70.0,
        34.9,
        15.0,
        1,
        55.0
    ));
    assert!(!idle_allows_suggested(
        0,
        WL_IDLE,
        90.0,
        10.0,
        5.0,
        0,
        f64::NAN
    ));
    assert!(!idle_allows_suggested(
        1,
        WL_INTERACTIVE,
        90.0,
        10.0,
        5.0,
        0,
        f64::NAN
    ));
    assert!(!idle_allows_suggested(
        1,
        WL_IDLE,
        69.9,
        10.0,
        5.0,
        0,
        f64::NAN
    ));
    assert!(!idle_allows_suggested(
        1,
        WL_IDLE,
        90.0,
        35.0,
        5.0,
        0,
        f64::NAN
    ));
    assert!(!idle_allows_suggested(
        1,
        WL_IDLE,
        90.0,
        10.0,
        15.1,
        0,
        f64::NAN
    ));
    assert!(!idle_allows_suggested(
        1,
        WL_IDLE,
        f64::NAN,
        10.0,
        5.0,
        0,
        f64::NAN
    ));
    // A present but corrupt or charged package sensor is not idle evidence.
    assert!(!idle_allows_suggested(
        1,
        WL_IDLE,
        90.0,
        10.0,
        5.0,
        1,
        f64::NAN
    ));
    assert!(!idle_allows_suggested(1, WL_IDLE, 90.0, 10.0, 5.0, 1, 55.1));
    assert!(!idle_allows_suggested(1, WL_IDLE, 90.0, 10.0, 5.0, 1, -1.0));
}

#[test]
fn idle_entry_is_held_after_a_recent_exit() {
    let now = 1_000_000_000;
    assert!(hysteresis_allow_idle_entry(1, 0, 0, 0, UTC, now, UTC));
    assert!(hysteresis_allow_idle_entry(0, 1, 1, 0, UTC, now, UTC));
    assert!(!hysteresis_allow_idle_entry(0, 1, 0, 0, UTC, now, UTC));
    // An idle exit one second ago holds re-entry for the thirty second dwell.
    assert!(!hysteresis_allow_idle_entry(
        1,
        0,
        0,
        now - 10_000_000,
        UTC,
        now,
        UTC
    ));
    assert!(hysteresis_allow_idle_entry(
        1,
        0,
        0,
        now - IDLE_REENTRY_DWELL_TICKS,
        UTC,
        now,
        UTC
    ));
}

#[test]
fn performance_hold_needs_a_hot_cpu_inside_the_dwell() {
    let now = 1_000_000_000;
    assert!(hysteresis_hold_performance(
        now - 1_000,
        UTC,
        now,
        UTC,
        50.0,
        0
    ));
    assert!(!hysteresis_hold_performance(
        now - 1_000,
        UTC,
        now,
        UTC,
        19.9,
        0
    ));
    assert!(!hysteresis_hold_performance(
        now - 1_000,
        UTC,
        now,
        UTC,
        50.0,
        1
    ));
    assert!(!hysteresis_hold_performance(
        now - MINIMUM_PERFORMANCE_DWELL_TICKS,
        UTC,
        now,
        UTC,
        50.0,
        0
    ));
    assert!(!hysteresis_hold_performance(
        now - 1_000,
        2,
        now,
        UTC,
        50.0,
        0
    ));
}

#[test]
fn balanced_hold_needs_quiet_cpu_and_no_urgent_demand() {
    assert!(hysteresis_hold_balanced(window(1_000), 50.0, 55.0, 0, 0));
    assert!(!hysteresis_hold_balanced(window(1_000), 60.0, 55.0, 0, 0));
    assert!(!hysteresis_hold_balanced(window(1_000), 50.0, 60.0, 0, 0));
    assert!(!hysteresis_hold_balanced(window(1_000), 50.0, 55.0, 1, 0));
    assert!(!hysteresis_hold_balanced(window(1_000), 50.0, 55.0, 0, 1));
    // A default start never opens the dwell window.
    assert!(!hysteresis_hold_balanced(window(0), 50.0, 55.0, 0, 0));
}

#[test]
fn measured_demand_elevates_balanced_to_performance() {
    let mut input = quiet();
    input.workload = WL_INTERACTIVE;
    input.load = 50.0;
    input.raw_load = 50.0;
    input.real_idle = 0;
    let mut state = fresh_state();
    assert_eq!(choose_mode(&input, &mut state), PERFORMANCE);
    assert_eq!(state.performance_votes, 2);
    assert_eq!(state.idle_votes, 0);
    assert_eq!(state.deferred_transitions, 0);
}

#[test]
fn performance_exit_is_deferred_inside_the_recovery_dwell() {
    let mut input = quiet();
    input.mode = PERFORMANCE;
    input.load = 25.0;
    input.raw_load = 25.0;
    input.real_idle = 0;
    input.last_transition_ticks = input.now_ticks - 1_000;
    let mut state = fresh_state();
    for _ in 0..3 {
        assert_eq!(choose_mode(&input, &mut state), PERFORMANCE);
    }
    assert_eq!(choose_mode(&input, &mut state), PERFORMANCE);
    assert_eq!(state.exit_votes, 4);
    assert_eq!(state.deferred_transitions, 1);

    // Outside the dwell the fourth exit vote is accepted straight away.
    input.last_transition_ticks = input.now_ticks - MINIMUM_PERFORMANCE_DWELL_TICKS;
    let mut state = fresh_state();
    for _ in 0..3 {
        assert_eq!(choose_mode(&input, &mut state), PERFORMANCE);
    }
    assert_eq!(choose_mode(&input, &mut state), BALANCED);
    assert_eq!(state.exit_votes, 0);
    assert_eq!(state.deferred_transitions, 0);
}

#[test]
fn quiet_ticks_accumulate_idle_votes() {
    let input = quiet();
    let mut state = fresh_state();
    for _ in 0..3 {
        assert_eq!(choose_mode(&input, &mut state), BALANCED);
    }
    assert_eq!(state.idle_votes, 3);
    assert_eq!(choose_mode(&input, &mut state), IDLE_MODE);

    // An explicit idle mode is held while the machine is really idle.
    let mut held = quiet();
    held.mode = IDLE_MODE;
    let mut state = fresh_state();
    assert_eq!(choose_mode(&held, &mut state), IDLE_MODE);
}

#[test]
fn two_thermal_votes_pin_balanced() {
    let mut input = quiet();
    input.workload = WL_INTERACTIVE;
    input.load = 40.0;
    input.raw_load = 40.0;
    input.real_idle = 0;
    input.predicted_temperature = 80.0;
    let mut state = fresh_state();
    assert_eq!(choose_mode(&input, &mut state), BALANCED);
    assert_eq!(state.thermal_votes, 1);
    assert_eq!(state.performance_votes, 0);
    assert_eq!(choose_mode(&input, &mut state), BALANCED);
    assert_eq!(state.thermal_votes, 2);
}

#[test]
fn choose_mode_entry_rejects_untrusted_evidence() {
    let mut input = quiet();
    let mut state = fresh_state();
    assert_eq!(
        unsafe { spanky_ai_power_choose_mode(std::ptr::null(), &mut state) },
        -1
    );
    assert_eq!(
        unsafe { spanky_ai_power_choose_mode(&input, std::ptr::null_mut()) },
        -1
    );
    input.now_kind = 3;
    assert_eq!(
        unsafe { spanky_ai_power_choose_mode(&input, &mut state) },
        -1
    );
    input.now_kind = UTC;
    input.last_idle_exit_ticks = -1;
    assert_eq!(
        unsafe { spanky_ai_power_choose_mode(&input, &mut state) },
        -1
    );
    input.last_idle_exit_ticks = 0;
    input.real_idle = 2;
    assert_eq!(
        unsafe { spanky_ai_power_choose_mode(&input, &mut state) },
        -1
    );
    input.real_idle = 1;
    assert_eq!(
        unsafe { spanky_ai_power_choose_mode(&input, &mut state) },
        BALANCED
    );
    assert_eq!(state.idle_votes, 1);
}
