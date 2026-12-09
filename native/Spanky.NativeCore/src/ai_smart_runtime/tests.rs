use std::mem::size_of;

use super::learn::{
    spanky_ai_smart_baseline_eligible, spanky_ai_smart_learn, spanky_ai_smart_model_update,
    spanky_ai_smart_sanitize,
};
use super::scalars::{
    spanky_ai_smart_adjust_target, spanky_ai_smart_confidence_stability,
    spanky_ai_smart_confidence_telemetry, spanky_ai_smart_direction, spanky_ai_smart_trend,
};
use super::signals::{
    confidence, predict, spanky_ai_smart_average_rpm, spanky_ai_smart_blocker,
    spanky_ai_smart_workload_key,
};
use super::tick::{
    spanky_ai_smart_action, spanky_ai_smart_log_due, spanky_ai_smart_persist_due,
    spanky_ai_smart_tick,
};
use super::{Baseline, Input, Output, State};

const SECOND: i64 = 10_000_000;

fn baseline(samples: i32, updated: i64) -> Baseline {
    Baseline {
        temp: 55.0,
        power: 50.0,
        load: 20.0,
        rpm: 1620.0,
        clock: 2800.0,
        updated,
        samples,
        ..Baseline::default()
    }
}

fn healthy(now: i64, temp: f64) -> Input {
    Input {
        baseline: baseline(30, now - SECOND),
        now,
        temp,
        power: 60.0,
        clock: 3000.0,
        load: 50.0,
        rpm: 1500.0,
        hid: 1,
        workload: 3,
        enabled: 1,
        ..Input::default()
    }
}

fn tick_with(state: &mut State, input: &Input, blocker: &[u16], sizes: [u32; 3]) -> (i32, Output) {
    let mut output = Output::default();
    let rc = unsafe {
        spanky_ai_smart_tick(
            state,
            input,
            &mut output,
            sizes[0],
            sizes[1],
            sizes[2],
            blocker.as_ptr(),
            blocker.len() as i32,
        )
    };
    (rc, output)
}

fn tick(state: &mut State, input: &Input, blocker: &[u16]) -> Output {
    let sizes = [
        size_of::<State>() as u32,
        size_of::<Input>() as u32,
        size_of::<Output>() as u32,
    ];
    let (rc, output) = tick_with(state, input, blocker, sizes);
    assert_eq!(rc, 0);
    output
}

fn units(value: &str) -> Vec<u16> {
    value.encode_utf16().collect()
}

fn blocker(text: &str) -> Option<f64> {
    let units: Vec<u16> = text.encode_utf16().collect();
    let mut value = f64::NAN;
    let rc = unsafe { spanky_ai_smart_blocker(units.as_ptr(), units.len() as i32, &mut value) };
    (rc == 1).then_some(value)
}

// 7d75565 made the baseline stamp gate the smoothed confidence: a model that
// has not been refreshed for ten minutes is only a hint, not a measurement.
#[test]
fn confidence_smoothing_drops_when_the_baseline_stamp_is_stale() {
    let now = 100 * SECOND;
    let mut b = baseline(250, now - 6_000_000_000);
    assert_eq!(confidence(&b, now, 1, true, true), 100.0);
    b.updated = now - 6_000_000_001;
    assert_eq!(confidence(&b, now, 1, true, true), 80.0);
    // A stamp in the future (clock correction) and a never-learned model are stale.
    b.updated = now + 1;
    assert_eq!(confidence(&b, now, 1, true, true), 80.0);
    b.updated = 0;
    assert_eq!(confidence(&b, now, 1, true, true), 80.0);
}

#[test]
fn prediction_push_needs_a_fresh_baseline() {
    let now = 100 * SECOND;
    let b = baseline(100, now);
    // (90 - 50) * 0.035 + (60 - 20) * 0.008 = 1.72 degrees of load-driven push.
    let fresh = predict(60.0, 90.0, 60.0, 0.0, &b, true);
    assert!((fresh - 61.72).abs() < 1e-9);
    assert_eq!(predict(60.0, 90.0, 60.0, 0.0, &b, false), 60.0);
}

#[test]
fn trend_stays_finite_and_direction_follows_the_threshold_ladder() {
    assert_eq!(spanky_ai_smart_trend(f64::NAN, 1.0), 0.0);
    assert_eq!(spanky_ai_smart_trend(4.0, 0.0), 0.0);
    assert_eq!(spanky_ai_smart_trend(9.0, 1.0), 3.0);
    assert_eq!(spanky_ai_smart_direction(0.7), 1);
    assert_eq!(spanky_ai_smart_direction(0.2), 2);
    assert_eq!(spanky_ai_smart_direction(-0.5), 3);
    assert_eq!(spanky_ai_smart_direction(0.19), 0);
    assert_eq!(spanky_ai_smart_direction(-0.49), 0);
}

#[test]
fn target_adjustment_only_follows_the_bias_when_enabled() {
    assert_eq!(
        spanky_ai_smart_adjust_target(1700, 0, 200, 90.0, 2200),
        1700
    );
    assert_eq!(spanky_ai_smart_adjust_target(1700, 1, 200, 0.0, 2200), 1900);
    // A hard anomaly lifts the floor to 1950 before the maximum clamp.
    assert_eq!(spanky_ai_smart_adjust_target(1700, 1, 0, 90.0, 2200), 1950);
    assert_eq!(
        spanky_ai_smart_adjust_target(1700, 1, 600, 90.0, 2200),
        2200
    );
    assert_eq!(spanky_ai_smart_adjust_target(1600, 0, 0, 0.0, 2200), 1620);
}

#[test]
fn blocker_text_yields_one_percent_value_or_nothing() {
    assert_eq!(blocker("GPU 50%"), Some(50.0));
    assert_eq!(blocker("12,5%"), Some(12.5));
    assert_eq!(blocker("1.2.3%"), None);
    assert_eq!(blocker("50"), None);
    assert_eq!(blocker("%"), None);
    // Unicode digits are scanned but must fail conversion, never read as ASCII.
    assert_eq!(blocker("\u{0665}\u{0660}%"), None);
    // A null result pointer is the only invalid-argument case; null text is empty.
    assert_eq!(
        unsafe { spanky_ai_smart_blocker(std::ptr::null(), 0, std::ptr::null_mut()) },
        -1
    );
    let mut value = f64::NAN;
    assert_eq!(
        unsafe { spanky_ai_smart_blocker(std::ptr::null(), 0, &mut value) },
        0
    );
}

#[test]
fn tick_rejects_mismatched_sizes_and_null_pointers() {
    let now = 100 * SECOND;
    let mut state = State::default();
    let input = healthy(now, 60.0);
    let sizes = [
        size_of::<State>() as u32,
        size_of::<Input>() as u32,
        size_of::<Output>() as u32,
    ];
    for bad in 0..3 {
        let mut wrong = sizes;
        wrong[bad] -= 1;
        assert_eq!(tick_with(&mut state, &input, &[], wrong).0, -1);
    }
    let mut output = Output::default();
    let mut spot = output;
    assert_eq!(
        unsafe {
            spanky_ai_smart_tick(
                std::ptr::null_mut(),
                &input,
                &mut spot,
                sizes[0],
                sizes[1],
                sizes[2],
                std::ptr::null(),
                0,
            )
        },
        -1
    );
    assert_eq!(
        unsafe {
            spanky_ai_smart_tick(
                &mut state,
                std::ptr::null(),
                &mut output,
                sizes[0],
                sizes[1],
                sizes[2],
                std::ptr::null(),
                0,
            )
        },
        -1
    );
}

#[test]
fn disabled_tick_resets_trend_and_confidence_but_keeps_anomaly_history() {
    let now = 100 * SECOND;
    let mut state = State {
        trend: 2.0,
        anomaly: 80.0,
        anomaly_votes: 2,
        anomaly_ticks: now,
        stable_samples: 4,
        confidence_workload: 3,
        previous_present: 1,
        previous_temp: 70.0,
        previous_ticks: now,
        ..State::default()
    };
    let input = Input {
        now,
        temp: 62.0,
        game: 1,
        ..Input::default()
    };
    let out = tick(&mut state, &input, &[]);
    assert_eq!(out.phase, 5);
    assert_eq!(out.predicted, 62.0);
    assert_eq!(state.trend, 0.0);
    assert_eq!(state.previous_present, 0);
    assert_eq!(state.stable_samples, 0);
    // OFF deliberately keeps the anomaly history so a restart cannot forget it.
    assert_eq!(state.anomaly, 80.0);
    assert_eq!(state.anomaly_votes, 2);
}

#[test]
fn missing_temperature_falls_back_to_the_baseline_sample() {
    let now = 100 * SECOND;
    let mut state = State::default();
    let mut input = healthy(now, f64::NAN);
    let out = tick(&mut state, &input, &[]);
    assert_eq!(out.temperature_available, 0);
    assert_eq!(out.temp, 55.0);
    // OFF=0, SensorFallback=1.
    assert_eq!(out.mode, 1);
    // An untrusted sample may never justify an economical fan bias or plan.
    assert_eq!(out.performance, 1);
    assert!(out.bias >= 0);
    input.temp = 60.0;
    let out = tick(&mut state, &input, &[]);
    assert_eq!(out.temperature_available, 1);
    assert_eq!(out.temp, 60.0);
}

#[test]
fn anomaly_is_reported_only_after_two_independent_ticks() {
    let now = 100 * SECOND;
    let mut state = State::default();
    let text: Vec<u16> = "50%".encode_utf16().collect();
    let input = healthy(now, 90.0);
    let first = tick(&mut state, &input, &text);
    // 35 for the hot sample plus 20 for the 50% blocker is a single vote, capped at 64.
    assert!((first.anomaly - 64.0).abs() < 1e-9);
    assert_eq!(state.anomaly_votes, 1);
    // The same half second is one observation, not a second vote.
    let mut same = input;
    same.now = now + 1_000_000;
    let second = tick(&mut state, &same, &text);
    assert!((second.anomaly - 64.0).abs() < 1e-9);
    assert_eq!(state.anomaly_votes, 1);
    let mut later = input;
    later.now = now + SECOND / 2;
    let third = tick(&mut state, &later, &text);
    assert!((third.anomaly - 80.0).abs() < 1e-9);
    assert_eq!(state.anomaly_votes, 2);
}

#[test]
fn trend_is_smoothed_between_contiguous_ticks() {
    let now = 100 * SECOND;
    let mut state = State::default();
    let input = healthy(now, 60.0);
    tick(&mut state, &input, &[]);
    let mut warmer = input;
    warmer.now = now + SECOND;
    warmer.temp = 62.0;
    let out = tick(&mut state, &warmer, &[]);
    assert_eq!(out.trend, 2.0);
    let mut flat = warmer;
    flat.now = now + 2 * SECOND;
    let out = tick(&mut state, &flat, &[]);
    assert!((out.trend - 1.44).abs() < 1e-9);
}

#[test]
fn baseline_eligibility_needs_samples_and_a_recent_stamp() {
    let now = 100 * SECOND;
    assert_eq!(spanky_ai_smart_baseline_eligible(20, now, now), 1);
    assert_eq!(spanky_ai_smart_baseline_eligible(19, now, now), 0);
    assert_eq!(spanky_ai_smart_baseline_eligible(20, 0, now), 0);
    assert_eq!(
        spanky_ai_smart_baseline_eligible(20, now, now - 6_048_000_001),
        0
    );
    assert_eq!(spanky_ai_smart_baseline_eligible(20, now + 1, now), 0);
}

#[test]
fn learning_ewmas_a_known_model_and_keeps_unread_fan_samples() {
    let current = Baseline {
        temp: 60.0,
        power: 50.0,
        load: 20.0,
        rpm: 1620.0,
        clock: 2800.0,
        updated: 1,
        samples: 5,
        ..Baseline::default()
    };
    let sample = Baseline {
        temp: 70.0,
        power: 60.0,
        load: 30.0,
        rpm: 0.0,
        clock: 0.0,
        updated: 2,
        ..Baseline::default()
    };
    let mut result = Baseline::default();
    unsafe { spanky_ai_smart_learn(&current, 1, &sample, &mut result) };
    assert_eq!(result.samples, 6);
    // Alpha is 0.10 under 50 samples; a missing fan sample keeps the learned value.
    assert!((result.temp - 61.0).abs() < 1e-9);
    assert!((result.power - 51.0).abs() < 1e-9);
    assert!((result.load - 21.0).abs() < 1e-9);
    assert_eq!(result.rpm, 1620.0);
    assert_eq!(result.clock, 2800.0);
    assert_eq!(result.updated, 2);
}

#[test]
fn model_update_seeds_both_models_and_borrows_the_global_fan() {
    let sample = Baseline {
        temp: 65.0,
        power: 55.0,
        load: 25.0,
        rpm: 0.0,
        clock: 0.0,
        updated: 5,
        ..Baseline::default()
    };
    let mut global = Baseline::default();
    let mut workload = Baseline::default();
    unsafe { spanky_ai_smart_model_update(&mut global, &mut workload, 1, &sample) };
    assert_eq!(global.samples, 1);
    assert_eq!(global.rpm, 1620.0);
    assert_eq!(global.clock, 2800.0);
    assert_eq!(workload.samples, 1);
    assert_eq!(workload.temp, 65.0);
    // The workload model inherits the seeded global fan instead of zero.
    assert_eq!(workload.rpm, 1620.0);
    assert_eq!(workload.clock, 2800.0);
}

#[test]
fn sanitize_repairs_the_global_model_and_drops_a_broken_workload_model() {
    let now = 100 * SECOND;
    let mut global = Baseline {
        temp: f64::NAN,
        power: -5.0,
        load: 400.0,
        rpm: f64::INFINITY,
        clock: 0.0,
        samples: -7,
        ..Baseline::default()
    };
    unsafe { assert_eq!(spanky_ai_smart_sanitize(&mut global, 0, 0, now), 1) };
    assert_eq!(global.samples, 0);
    assert_eq!(global.temp, 55.0);
    assert_eq!(global.power, 55.0);
    assert_eq!(global.load, 20.0);
    assert_eq!(global.rpm, 1620.0);
    assert_eq!(global.clock, 2800.0);

    // An out-of-range workload sample is dropped untouched, not repaired.
    let mut workload = baseline(10, now);
    workload.temp = 130.0;
    unsafe { assert_eq!(spanky_ai_smart_sanitize(&mut workload, 1, 1, now), 0) };
    assert_eq!(workload.temp, 130.0);
    assert_eq!(workload.samples, 10);

    // A stamp more than five minutes ahead is a clock correction, so it resets.
    let mut future = baseline(10, now + 3_000_000_001);
    unsafe { assert_eq!(spanky_ai_smart_sanitize(&mut future, 0, 0, now), 1) };
    assert_eq!(future.updated, 0);

    // -3 is the DateTime.AddMinutes(5) overflow sentinel, and only that.
    let mut overflow = Baseline {
        updated: 1,
        ..Baseline::default()
    };
    unsafe { assert_eq!(spanky_ai_smart_sanitize(&mut overflow, 0, 0, i64::MAX), -3) };
}

#[test]
fn action_reports_the_first_fault_then_its_recovery() {
    let now = 100 * SECOND;
    // Safety order: HID, temperature, stalled fan, deficit, anomaly.
    assert_eq!(
        spanky_ai_smart_action(0.0, 0, 0, 1, 1500.0, 2000, 0, 0, now, now),
        1
    );
    assert_eq!(
        spanky_ai_smart_action(0.0, 0, 1, 0, 1500.0, 2000, 0, 0, now, now),
        2
    );
    assert_eq!(
        spanky_ai_smart_action(0.0, 0, 1, 1, 50.0, 2000, 0, 0, now, now),
        3
    );
    assert_eq!(
        spanky_ai_smart_action(0.0, 0, 1, 1, 1500.0, 2000, 0, 0, now, now),
        4
    );
    assert_eq!(
        spanky_ai_smart_action(80.0, 0, 1, 1, 1500.0, 0, 0, 0, now, now),
        5
    );
    // A recovered sensor is announced once, then throttled for twenty seconds.
    assert_eq!(
        spanky_ai_smart_action(0.0, 0, 1, 1, 1500.0, 0, 0, 1, now, now),
        6
    );
    assert_eq!(
        spanky_ai_smart_action(0.0, 0, 1, 1, 1500.0, 0, 0, 3, now, now),
        8
    );
    assert_eq!(
        spanky_ai_smart_action(0.0, 200, 1, 1, 1500.0, 0, 0, 0, now, now),
        0
    );
    assert_eq!(
        spanky_ai_smart_action(0.0, 200, 1, 1, 1500.0, 0, 0, 0, now, now + 200_000_000),
        9
    );
    assert_eq!(
        spanky_ai_smart_action(0.0, 0, 1, 1, 1500.0, 0, 1, 0, now, now + 200_000_000),
        10
    );
}

#[test]
fn log_gate_speaks_only_when_the_action_changes_or_two_minutes_pass() {
    let action = units("Fan bias 1200 rpm");
    let now = 500 * SECOND;
    let due = |last: &[u16], last_ticks: i64, at: i64| unsafe {
        spanky_ai_smart_log_due(
            action.as_ptr(),
            action.len() as i32,
            last.as_ptr(),
            last.len() as i32,
            last_ticks,
            at,
        )
    };
    // The same text inside the two-minute window stays quiet.
    assert_eq!(due(&action, now, now), 0);
    assert_eq!(due(&action, now, now + 119 * SECOND), 0);
    assert_eq!(due(&action, now, now + 120 * SECOND), 1);
    // A changed action is due at once, and a clock that stepped back asks for a
    // line instead of being read as "already logged".
    assert_eq!(due(&units("Fan bias 1500 rpm"), now, now + SECOND), 1);
    assert_eq!(due(&action, now + SECOND, now), 1);
    // Both sides absent with no stamp is a first-time log; one absent side is a change.
    assert_eq!(
        unsafe { spanky_ai_smart_log_due(std::ptr::null(), 0, std::ptr::null(), 0, now, now) },
        0
    );
    assert_eq!(
        unsafe {
            spanky_ai_smart_log_due(
                action.as_ptr(),
                action.len() as i32,
                std::ptr::null(),
                0,
                now,
                now,
            )
        },
        1
    );
}

#[test]
fn persist_gate_waits_for_dirty_state_and_the_retry_and_interval_windows() {
    let now = 900 * SECOND;
    // A clean state never persists, not even when forced.
    assert_eq!(spanky_ai_smart_persist_due(0, 0, 0, 3, now, 1), 0);
    // A live failure owns the gate: quiet for thirty seconds, then a retry.
    assert_eq!(spanky_ai_smart_persist_due(1, now, 0, 3, now, 0), 0);
    assert_eq!(
        spanky_ai_smart_persist_due(1, now - 10 * SECOND, 0, 3, now, 0),
        0
    );
    assert_eq!(
        spanky_ai_smart_persist_due(1, now - 30 * SECOND, 0, 3, now, 0),
        1
    );
    // A failure stamp from the future still asks for a write, not a silent skip.
    assert_eq!(
        spanky_ai_smart_persist_due(1, now + SECOND, 0, 3, now, 0),
        1
    );
    // Without a failure the learning interval decides; workload 3 means 120 s.
    assert_eq!(spanky_ai_smart_persist_due(1, 0, 0, 3, now, 0), 1);
    assert_eq!(
        spanky_ai_smart_persist_due(1, 0, now - 119 * SECOND, 3, now, 0),
        0
    );
    assert_eq!(
        spanky_ai_smart_persist_due(1, 0, now - 120 * SECOND, 3, now, 0),
        1
    );
    // A stamp from the future is due at once, and force skips the interval.
    assert_eq!(
        spanky_ai_smart_persist_due(1, 0, now + SECOND, 3, now, 0),
        1
    );
    assert_eq!(spanky_ai_smart_persist_due(1, 0, now, 3, now, 1), 1);
}

fn close(actual: f64, expected: f64) {
    assert!(
        (actual - expected).abs() < 1e-9,
        "expected {expected}, got {actual}"
    );
}

#[test]
fn telemetry_confidence_drops_once_per_missing_sensor_source() {
    close(spanky_ai_smart_confidence_telemetry(80.0, 1, 1, 1, 1), 80.0);
    close(spanky_ai_smart_confidence_telemetry(80.0, 0, 1, 1, 1), 44.0);
    close(spanky_ai_smart_confidence_telemetry(80.0, 1, 0, 1, 1), 20.0);
    close(spanky_ai_smart_confidence_telemetry(80.0, 1, 1, 0, 1), 68.0);
    close(spanky_ai_smart_confidence_telemetry(80.0, 1, 1, 1, 0), 64.0);
    // The sample is clamped before the multipliers and the result is clamped again.
    close(
        spanky_ai_smart_confidence_telemetry(500.0, 1, 1, 1, 1),
        100.0,
    );
    close(spanky_ai_smart_confidence_telemetry(-20.0, 1, 1, 1, 1), 0.0);
    close(
        spanky_ai_smart_confidence_telemetry(200.0, 0, 0, 0, 0),
        9.35,
    );
}

#[test]
fn stability_confidence_follows_workload_and_stable_sample_ladder() {
    // Gameplay is trusted as measured, an unknown workload is not.
    close(spanky_ai_smart_confidence_stability(80.0, 4, 0), 80.0);
    close(spanky_ai_smart_confidence_stability(80.0, 0, 9), 60.0);
    // Otherwise the stable-sample count decides: 0, 1, 2 and 3+ descriptors.
    close(spanky_ai_smart_confidence_stability(80.0, 3, 0), 52.0);
    close(spanky_ai_smart_confidence_stability(80.0, 3, -5), 52.0);
    close(spanky_ai_smart_confidence_stability(80.0, 3, 1), 62.4);
    close(spanky_ai_smart_confidence_stability(80.0, 3, 2), 72.0);
    close(spanky_ai_smart_confidence_stability(80.0, 3, 3), 80.0);
    close(spanky_ai_smart_confidence_stability(400.0, 4, 0), 100.0);
    close(spanky_ai_smart_confidence_stability(-1.0, 3, 3), 0.0);
}

#[test]
fn workload_keys_match_case_insensitively_and_refuse_the_rest() {
    let key = |value: &str| {
        let units = units(value);
        unsafe { spanky_ai_smart_workload_key(units.as_ptr(), units.len() as i32) }
    };
    for (name, expected) in [
        ("Idle", 1),
        ("Background", 2),
        ("Interactive", 3),
        ("Game", 4),
        ("game", 4),
        ("GAME", 4),
    ] {
        assert_eq!(key(name), expected, "{name}");
    }
    // A prefix, a suffix and an empty key are none of the four workloads.
    assert_eq!(key("Gam"), 0);
    assert_eq!(key("Games"), 0);
    assert_eq!(key("Unknown"), 0);
    assert_eq!(key(""), 0);
    assert_eq!(
        unsafe { spanky_ai_smart_workload_key(std::ptr::null(), 0) },
        0
    );
}

#[test]
fn average_rpm_skips_idle_channels_and_empty_input() {
    unsafe {
        assert_eq!(spanky_ai_smart_average_rpm(std::ptr::null(), 8), 0.0);
        let stopped = [0, 50, 100];
        assert_eq!(spanky_ai_smart_average_rpm(stopped.as_ptr(), -3), 0.0);
        assert_eq!(spanky_ai_smart_average_rpm(stopped.as_ptr(), 0), 0.0);
        // 100 rpm and below is a stopped fan, not a slow one.
        assert_eq!(spanky_ai_smart_average_rpm(stopped.as_ptr(), 3), 0.0);
        let both = [900, 1500];
        assert_eq!(spanky_ai_smart_average_rpm(both.as_ptr(), 2), 1200.0);
        let mixed = [0, 1000, 1600, 101];
        close(spanky_ai_smart_average_rpm(mixed.as_ptr(), 4), 2701.0 / 3.0);
    }
}

#[test]
fn smart_structs_keep_the_abi_layout_the_managed_side_passes() {
    // The managed marshaller sends these by value; a reordered or added field
    // changes the size and would be read as a different struct.
    assert_eq!(size_of::<Baseline>(), 56);
    assert_eq!(size_of::<State>(), 80);
    assert_eq!(size_of::<Input>(), 144);
    assert_eq!(size_of::<Output>(), 120);
}
