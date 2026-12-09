use super::super::publish::spanky_ai_trusted_overhead;
use super::super::*;
use super::{units, NOW};

fn trusted_overhead(state: &str, health_present: u8, enabled: u8, health_ticks: i64) -> i32 {
    let state = units(state);
    // SAFETY: the State units outlive the call.
    unsafe {
        spanky_ai_trusted_overhead(
            health_present,
            enabled,
            health_ticks,
            NOW,
            2.0,
            100.0,
            50.0,
            0.4,
            8,
            300,
            60,
            state.as_ptr(),
        )
    }
}

#[test]
fn a_healthy_running_overhead_is_trusted() {
    assert_eq!(trusted_overhead("Running", 1, 1, NOW - 1_000_000), 1);
    assert_eq!(trusted_overhead("Running", 0, 1, NOW - 1_000_000), 0);
    assert_eq!(trusted_overhead("Running", 1, 0, NOW - 1_000_000), 0);
    assert_eq!(trusted_overhead("Running", 1, 1, NOW + 1), 0);
    assert_eq!(
        trusted_overhead("Running", 1, 1, NOW - 301 * TICKS_PER_SECOND),
        0
    );
}

#[test]
fn a_blank_or_sentinel_overhead_state_is_refused() {
    for state in ["", "   ", "Inicializace", "OFF", "Unknown"] {
        assert_eq!(trusted_overhead(state, 1, 1, NOW - 1_000_000), 0, "{state}");
    }
    // Only the emptiness check trims; a trailing space is not "OFF".
    assert_eq!(trusted_overhead("OFF ", 1, 1, NOW - 1_000_000), 1);
}

#[test]
fn the_measurement_bounds_round_trip_through_the_abi() {
    let state = units("Running");
    let call = |cpu: f64, working_set: f64, managed: f64, pressure: f64| {
        // SAFETY: the State units outlive every call.
        unsafe {
            spanky_ai_trusted_overhead(
                1,
                1,
                NOW - 1_000_000,
                NOW,
                cpu,
                working_set,
                managed,
                pressure,
                8,
                300,
                60,
                state.as_ptr(),
            )
        }
    };
    assert_eq!(call(100.0, 0.0, 0.0, 10.0), 1);
    assert_eq!(call(100.5, 1.0, 1.0, 1.0), 0);
    assert_eq!(call(1.0, -0.5, 1.0, 1.0), 0);
    assert_eq!(call(1.0, 1.0, -0.5, 1.0), 0);
    assert_eq!(call(1.0, 1.0, 1.0, 10.5), 0);
    assert_eq!(call(f64::NAN, 1.0, 1.0, 1.0), 0);
    assert_eq!(call(1.0, f64::NAN, 1.0, 1.0), 0);
    assert_eq!(call(1.0, 1.0, f64::NAN, 1.0), 0);
    assert_eq!(call(1.0, 1.0, 1.0, f64::NAN), 0);
}

#[test]
fn the_shape_checks_refuse_negative_counters_and_a_short_interval() {
    let state = units("Running");
    let call = |threads: i32, handles: i32, interval: i32| {
        // SAFETY: the State units outlive every call.
        unsafe {
            spanky_ai_trusted_overhead(
                1,
                1,
                NOW - 1_000_000,
                NOW,
                2.0,
                100.0,
                50.0,
                0.4,
                threads,
                handles,
                interval,
                state.as_ptr(),
            )
        }
    };
    assert_eq!(call(-1, 300, 60), 0);
    assert_eq!(call(8, -1, 60), 0);
    assert_eq!(call(8, 300, 44), 0);
    assert_eq!(call(8, 300, 241), 0);
    assert_eq!(call(0, 0, 45), 1);
    assert_eq!(call(8, 300, 240), 1);
}
