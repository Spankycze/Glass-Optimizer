//! Focused tests for the fan profile and watchdog rules.

use super::exports::*;
use super::heartbeat::*;
use super::rules::*;
use super::*;

#[test]
fn initial_rpm_clamping_respects_bounds_and_auto65_floor() {
    assert_eq!(clamp_initial_rpms(500, 2100), Some((700, 1620)));
    assert_eq!(clamp_initial_rpms(1100, 2100), Some((1100, 1620)));
    assert_eq!(clamp_initial_rpms(1800, 2100), Some((1800, 1800)));
    assert_eq!(clamp_initial_rpms(3000, 2100), Some((2100, 2100)));
    assert_eq!(clamp_initial_rpms(1100, 1500), None);
}

#[test]
fn channel_step_smooths_and_detects_active_zero_rpm_fault() {
    // First sample initializes smoothed RPM directly.
    let s1 = step_rpm_channel(1200, 0.0, false, 0).expect("valid");
    assert_eq!(s1.smoothed, 1200.0);
    assert!(s1.seen_active);
    assert_eq!(s1.zero_votes, 0);
    assert!(!s1.fault);

    // Second sample applies 0.65/0.35 EMA.
    let s2 = step_rpm_channel(1000, s1.smoothed, s1.seen_active, s1.zero_votes).expect("valid");
    assert!((s2.smoothed - (1200.0 * 0.65 + 1000.0 * 0.35)).abs() < 1e-9);
    assert!(s2.seen_active);
    assert_eq!(s2.zero_votes, 0);
    assert!(!s2.fault);

    // Three consecutive <=100 RPM readings on an active channel trigger fault.
    let z1 = step_rpm_channel(0, s2.smoothed, true, 0).expect("valid");
    assert_eq!(z1.zero_votes, 1);
    assert!(!z1.fault);
    let z2 = step_rpm_channel(100, z1.smoothed, true, z1.zero_votes).expect("valid");
    assert_eq!(z2.zero_votes, 2);
    assert!(!z2.fault);
    let z3 = step_rpm_channel(0, z2.smoothed, true, z2.zero_votes).expect("valid");
    assert_eq!(z3.zero_votes, 3);
    assert!(z3.fault);

    // Inactive channel at 0 RPM never faults.
    let idle = step_rpm_channel(0, 0.0, false, 0).expect("valid");
    assert!(!idle.seen_active);
    assert_eq!(idle.zero_votes, 0);
    assert!(!idle.fault);

    // Recovery >100 RPM clears votes.
    let rec = step_rpm_channel(101, z3.smoothed, true, z3.zero_votes).expect("valid");
    assert!(rec.seen_active);
    assert_eq!(rec.zero_votes, 0);
    assert!(!rec.fault);
}

#[test]
fn temperature_filter_rejects_out_of_range_and_computes_trend() {
    assert_eq!(filter_temperature(5.0, None, None), Some(None));
    assert_eq!(filter_temperature(150.0, None, None), Some(None));
    assert_eq!(filter_temperature(f64::NAN, None, None), Some(None));
    assert_eq!(filter_temperature(f64::INFINITY, None, None), Some(None));

    let first = filter_temperature(60.0, None, None)
        .expect("valid")
        .expect("in range");
    assert_eq!(first, (60.0, 0.0));

    let second = filter_temperature(70.0, Some(60.0), Some(60.0))
        .expect("valid")
        .expect("in range");
    let expected_filtered = 60.0 * 0.72 + 70.0 * 0.28;
    assert!((second.0 - expected_filtered).abs() < 1e-9);
    assert!((second.1 - (expected_filtered - 60.0)).abs() < 1e-9);
}

#[test]
fn should_apply_rpm_enforces_hysteresis_and_stale_window() {
    let base = 639_000_000_000_000_000i64;
    let twenty_sec = 20 * TICKS_PER_SECOND;
    // First apply (last_applied_rpm < 0) always applies.
    assert_eq!(
        should_apply_rpm(-1, 1100, base, base + TICKS_PER_SECOND, twenty_sec),
        Some(true)
    );
    // Delta < 75 within 20s does not apply.
    assert_eq!(
        should_apply_rpm(1100, 1174, base, base + 10 * TICKS_PER_SECOND, twenty_sec),
        Some(false)
    );
    // Delta >= 75 applies immediately.
    assert_eq!(
        should_apply_rpm(1100, 1175, base, base + TICKS_PER_SECOND, twenty_sec),
        Some(true)
    );
    assert_eq!(
        should_apply_rpm(1175, 1100, base, base + TICKS_PER_SECOND, twenty_sec),
        Some(true)
    );
    // Stale >= 20s applies even with zero delta.
    assert_eq!(
        should_apply_rpm(1100, 1100, base, base + twenty_sec, twenty_sec),
        Some(true)
    );
    // Backwards clock jump triggers stale apply.
    assert_eq!(
        should_apply_rpm(1100, 1100, base, base - TICKS_PER_SECOND, twenty_sec),
        Some(true)
    );
    // Invalid ticks return None.
    assert_eq!(should_apply_rpm(1100, 1100, -1, base, twenty_sec), None);
}

#[test]
fn under_target_self_heal_requires_three_consecutive_votes() {
    // Exactly at margin (target - 220) is NOT strictly less.
    assert_eq!(
        evaluate_under_target_self_heal(1400.0, 1620, 2),
        Some((0, false))
    );
    assert_eq!(
        evaluate_under_target_self_heal(1399.9, 1620, 0),
        Some((1, false))
    );
    assert_eq!(
        evaluate_under_target_self_heal(1399.9, 1620, 1),
        Some((2, false))
    );
    assert_eq!(
        evaluate_under_target_self_heal(1399.9, 1620, 2),
        Some((3, true))
    );
    assert_eq!(evaluate_under_target_self_heal(f64::NAN, 1620, 0), None);
}

#[test]
fn tooltip_rpm_rounds_to_nearest_15_with_ties_to_even() {
    assert_eq!(round_tooltip_rpm(0.0), Some(0));
    // 7.5 / 15 = 0.5 -> ties to even -> 0
    assert_eq!(round_tooltip_rpm(7.5), Some(0));
    // 22.5 / 15 = 1.5 -> ties to even -> 2 * 15 = 30
    assert_eq!(round_tooltip_rpm(22.5), Some(30));
    // 1620 -> 1620
    assert_eq!(round_tooltip_rpm(1620.0), Some(1620));
    assert_eq!(round_tooltip_rpm(f64::NAN), None);
}

#[test]
fn loop_delay_follows_exact_priority_order() {
    assert_eq!(compute_loop_delay_ms(Some(70.0), false, false, true), 1000);
    assert_eq!(compute_loop_delay_ms(Some(69.9), true, false, true), 1500);
    assert_eq!(compute_loop_delay_ms(None, true, true, true), 1500);
    assert_eq!(compute_loop_delay_ms(None, false, true, true), 2000);
    assert_eq!(compute_loop_delay_ms(None, false, false, true), 5000);
    assert_eq!(compute_loop_delay_ms(None, false, false, false), 3000);
}

#[test]
fn heartbeat_parser_matches_dotnet_o_utc_ticks_and_rejects_malformed() {
    // 2026-10-26T21:00:00.0000000Z in .NET DateTime.Ticks:
    // Verify via known epoch: 1970-01-01T00:00:00.0000000Z = 621_355_968_000_000_000
    let (pid_epoch, ticks_epoch) =
        parse_heartbeat_bytes(b"42|1970-01-01T00:00:00.0000000Z").expect("epoch valid");
    assert_eq!(pid_epoch, 42);
    assert_eq!(ticks_epoch, 621_355_968_000_000_000);

    // Leap day 2024-02-29 valid; non-leap 2025-02-29 invalid.
    assert!(parse_heartbeat_bytes(b"123|2024-02-29T12:34:56.1234567Z").is_some());
    assert!(parse_heartbeat_bytes(b"123|2025-02-29T12:34:56.1234567Z").is_none());

    // Matches RunFanHeartbeatInputSmoke invalid fixtures.
    let invalid_cases: &[&[u8]] = &[
        b"12345",
        b"0|2026-10-26T21:00:00.0000000Z",
        b"-1|2026-10-26T21:00:00.0000000Z",
        b"not-a-pid|2026-10-26T21:00:00.0000000Z",
        b"12345|not-a-date",
        b"12345|2026-10-26T21:00:00.0000000Z|injected",
        b"12345|2026-10-26T21:00:00.0000000Z\n",
        b"12345|2026-10-26T21:00:00.0000000+00:00",
        b"12345|0001-01-01T00:00:00.0000000Z",
        &[0xFF, 0xFE, 0x00],
        &[b'7'; 97],
    ];
    for case in invalid_cases {
        assert_eq!(
            parse_heartbeat_bytes(case),
            None,
            "should reject {:?}",
            case
        );
    }
}

#[test]
fn o_timestamp_rejects_bad_layout_and_out_of_range_fields() {
    let valid = b"2024-03-01T05:06:07.1234567Z";
    assert!(parse_iso8601_o_utc_ticks(valid).is_some());

    // Length and every separator byte are part of the contract.
    assert_eq!(
        parse_iso8601_o_utc_ticks(b"2024-03-01T05:06:07.123456Z"),
        None
    );
    for index in [4usize, 7, 10, 13, 16, 19, 27] {
        let mut broken = valid.to_vec();
        broken[index] = b'X';
        assert_eq!(parse_iso8601_o_utc_ticks(&broken), None, "index {index}");
    }

    // Calendar and clock bounds.
    for case in [
        "0000-01-01T00:00:00.0000000Z",
        "2024-00-01T00:00:00.0000000Z",
        "2024-13-01T00:00:00.0000000Z",
        "2024-04-31T00:00:00.0000000Z",
        "2024-01-00T00:00:00.0000000Z",
        "2024-01-01T24:00:00.0000000Z",
        "2024-01-01T00:60:00.0000000Z",
        "2024-01-01T00:00:60.0000000Z",
    ] {
        assert_eq!(
            parse_iso8601_o_utc_ticks(case.as_bytes()),
            None,
            "case {case}"
        );
    }

    // The leap-year day is counted once, and the fractional part is added as ticks.
    let march_leap = parse_iso8601_o_utc_ticks(b"2024-03-01T00:00:00.0000000Z").expect("leap");
    let leap_eve = parse_iso8601_o_utc_ticks(b"2024-02-29T00:00:00.0000000Z").expect("leap eve");
    let march_normal = parse_iso8601_o_utc_ticks(b"2023-03-01T00:00:00.0000000Z").expect("normal");
    let normal_eve =
        parse_iso8601_o_utc_ticks(b"2023-02-28T00:00:00.0000000Z").expect("normal eve");
    assert_eq!(march_leap - leap_eve, TICKS_PER_DAY);
    assert_eq!(march_normal - normal_eve, TICKS_PER_DAY);
    let with_frac = parse_iso8601_o_utc_ticks(b"2024-03-01T00:00:00.1234567Z").expect("frac");
    assert_eq!(with_frac - march_leap, 1_234_567);
}

#[test]
fn heartbeat_evidence_freshness_rejects_touched_stale_and_future() {
    let base = parse_iso8601_o_utc_ticks(b"2026-10-26T21:00:00.0000000Z").expect("valid");
    let max_age = 30 * TICKS_PER_SECOND;

    // Valid fresh evidence.
    assert_eq!(
        is_heartbeat_evidence_fresh(
            base + TICKS_PER_SECOND,
            base,
            base + 10 * TICKS_PER_SECOND,
            max_age
        ),
        Some(true)
    );
    // Touched file with 5-minute-old payload must be rejected.
    assert_eq!(
        is_heartbeat_evidence_fresh(
            base + TICKS_PER_SECOND,
            base - 300 * TICKS_PER_SECOND,
            base + 10 * TICKS_PER_SECOND,
            max_age
        ),
        Some(false)
    );
    // Future embedded timestamp must be rejected.
    assert_eq!(
        is_heartbeat_evidence_fresh(
            base + TICKS_PER_SECOND,
            base + 120 * TICKS_PER_SECOND,
            base + 10 * TICKS_PER_SECOND,
            max_age
        ),
        Some(false)
    );
    // Reported slightly ahead of file write within 2s tolerance is allowed; >2s rejected.
    assert_eq!(
        is_heartbeat_evidence_fresh(
            base,
            base + 2 * TICKS_PER_SECOND,
            base + 2 * TICKS_PER_SECOND,
            max_age
        ),
        Some(true)
    );
    assert_eq!(
        is_heartbeat_evidence_fresh(
            base,
            base + 2 * TICKS_PER_SECOND + 1,
            base + 3 * TICKS_PER_SECOND,
            max_age
        ),
        Some(false)
    );
}

#[test]
fn allowed_agent_process_name_matches_case_insensitively() {
    let to_u16 = |s: &str| -> Vec<u16> { s.encode_utf16().collect() };
    assert!(is_allowed_agent_process_units(&to_u16(
        "SpankyhoOptimizer.RuntimeHost"
    )));
    assert!(is_allowed_agent_process_units(&to_u16(
        "spankyhooptimizer.runtimehost"
    )));
    assert!(is_allowed_agent_process_units(&to_u16("SpankyhoOptimizer")));
    assert!(is_allowed_agent_process_units(&to_u16("SPANKYHOOPTIMIZER")));
    assert!(!is_allowed_agent_process_units(&to_u16("notepad")));
    assert!(!is_allowed_agent_process_units(&to_u16(
        "SpankyhoOptimizer.exe"
    )));
}

#[test]
fn health_telemetry_sanitization_matches_csharp_rules() {
    assert_eq!(
        sanitize_health_telemetry(Some(55.4), 42.25),
        (Some(55.4), 42.2)
    );
    assert_eq!(sanitize_health_telemetry(Some(5.0), 100.0), (None, 100.0));
    assert_eq!(sanitize_health_telemetry(Some(150.0), -0.1), (None, -1.0));
    assert_eq!(
        sanitize_health_telemetry(Some(f64::NAN), 100.1),
        (None, -1.0)
    );
    assert_eq!(sanitize_health_telemetry(None, f64::NAN), (None, -1.0));
}

#[test]
fn ffi_entry_points_handle_null_and_invalid_flags_safely() {
    assert_eq!(
        spanky_fan_profile_clamp_initial_rpms(
            1100,
            2100,
            std::ptr::null_mut(),
            std::ptr::null_mut()
        ),
        -1
    );
    assert_eq!(
        spanky_fan_profile_compute_loop_delay_ms(2, 50.0, 0, 0, 0),
        -1
    );
    assert_eq!(
        spanky_fan_watchdog_parse_heartbeat_bytes(
            std::ptr::null(),
            10,
            std::ptr::null_mut(),
            std::ptr::null_mut()
        ),
        -1
    );
    assert_eq!(
        spanky_fan_watchdog_is_allowed_agent_process_name(std::ptr::null()),
        0
    );
}
