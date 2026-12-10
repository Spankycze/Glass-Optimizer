use super::part1::*;
use super::part2::*;

use super::*;

fn utf16z(s: &str) -> Vec<u16> {
    s.encode_utf16().chain(std::iter::once(0)).collect()
}

#[test]
fn io_failure_counter_and_log_cadence() {
    let mut next = 0;
    unsafe {
        assert_eq!(spanky_telemetry_bridge_step_io_failure(0, &mut next), 1);
        assert_eq!(next, 1);
        assert_eq!(spanky_telemetry_bridge_step_io_failure(1, &mut next), 0);
        assert_eq!(next, 2);
        assert_eq!(spanky_telemetry_bridge_step_io_failure(4, &mut next), 1);
        assert_eq!(next, 5);
        assert_eq!(spanky_telemetry_bridge_step_io_failure(29, &mut next), 1);
        assert_eq!(next, 30);
        assert_eq!(
            spanky_telemetry_bridge_step_io_failure(MAX_IO_FAILURES, &mut next),
            0
        );
        assert_eq!(next, MAX_IO_FAILURES);
        assert_eq!(spanky_telemetry_bridge_step_io_failure(-1, &mut next), -1);
        assert_eq!(
            spanky_telemetry_bridge_step_io_failure(0, std::ptr::null_mut()),
            -1
        );
    }
}

#[test]
fn snapshot_freshness_respects_skew_and_max_age() {
    let now = 639_000_000_000_000_000i64;
    let sec = 10_000_000i64;
    assert_eq!(
        spanky_telemetry_bridge_is_snapshot_fresh(now - 6 * sec, now, 6 * sec),
        1
    );
    assert_eq!(
        spanky_telemetry_bridge_is_snapshot_fresh(now - 7 * sec, now, 6 * sec),
        0
    );
    assert_eq!(
        spanky_telemetry_bridge_is_snapshot_fresh(now + 2 * sec, now, 6 * sec),
        1
    );
    assert_eq!(
        spanky_telemetry_bridge_is_snapshot_fresh(now + 3 * sec, now, 6 * sec),
        0
    );
    assert_eq!(spanky_telemetry_bridge_is_snapshot_fresh(-1, now, 6 * sec), -1);
}

#[test]
fn snapshot_validation_handles_schema_and_legacy_versions() {
    let now = 639_000_000_000_000_000i64;
    let sec = 10_000_000i64;
    let v_cur = utf16z("15.4.1474");
    let v_old_ok = utf16z("15.4.1472");
    let v_old_far = utf16z("15.4.1471");
    let v_future = utf16z("15.4.1475");
    let v_too_old = utf16z("15.4.593");

    unsafe {
        // Current schema version 1 is always compatible when elevated & fresh.
        assert_eq!(
            spanky_telemetry_bridge_validate_snapshot_read(
                1,
                now - sec,
                now,
                6 * sec,
                0,
                1,
                1,
                v_too_old.as_ptr(),
                v_cur.as_ptr()
            ),
            1
        );
        // Unknown non-zero schema version rejected.
        assert_eq!(
            spanky_telemetry_bridge_validate_snapshot_read(
                1,
                now - sec,
                now,
                6 * sec,
                0,
                1,
                2,
                v_cur.as_ptr(),
                v_cur.as_ptr()
            ),
            0
        );
        // Non-elevated rejected.
        assert_eq!(
            spanky_telemetry_bridge_validate_snapshot_read(
                0,
                now - sec,
                now,
                6 * sec,
                0,
                1,
                1,
                v_cur.as_ptr(),
                v_cur.as_ptr()
            ),
            0
        );
        // Legacy schema (null) within 2 builds accepted; 3 builds or newer rejected.
        assert_eq!(
            spanky_telemetry_bridge_validate_snapshot_read(
                1,
                now - sec,
                now,
                6 * sec,
                0,
                0,
                0,
                v_old_ok.as_ptr(),
                v_cur.as_ptr()
            ),
            1
        );
        assert_eq!(
            spanky_telemetry_bridge_validate_snapshot_read(
                1,
                now - sec,
                now,
                6 * sec,
                0,
                0,
                0,
                v_old_far.as_ptr(),
                v_cur.as_ptr()
            ),
            0
        );
        assert_eq!(
            spanky_telemetry_bridge_validate_snapshot_read(
                1,
                now - sec,
                now,
                6 * sec,
                0,
                0,
                0,
                v_future.as_ptr(),
                v_cur.as_ptr()
            ),
            0
        );
        // Require current version enforces exact match.
        assert_eq!(
            spanky_telemetry_bridge_validate_snapshot_read(
                1,
                now - sec,
                now,
                6 * sec,
                1,
                1,
                1,
                v_cur.as_ptr(),
                v_cur.as_ptr()
            ),
            1
        );
        assert_eq!(
            spanky_telemetry_bridge_validate_snapshot_read(
                1,
                now - sec,
                now,
                6 * sec,
                1,
                1,
                1,
                v_old_ok.as_ptr(),
                v_cur.as_ptr()
            ),
            0
        );
    }
}

#[test]
fn retry_backoff_registration_and_task_gates() {
    assert_eq!(spanky_telemetry_bridge_retry_backoff_ms(1, 3), 40);
    assert_eq!(spanky_telemetry_bridge_retry_backoff_ms(2, 3), 80);
    assert_eq!(spanky_telemetry_bridge_retry_backoff_ms(3, 3), 0);
    assert_eq!(spanky_telemetry_bridge_retry_backoff_ms(0, 3), -1);

    let a = utf16z(r"15.4.1474|C:\Program Files\Spankyho Optimizer\Host.exe");
    let b = utf16z(r"15.4.1474|c:\program files\spankyho optimizer\host.exe");
    let c = utf16z(r"15.4.1475|C:\Program Files\Spankyho Optimizer\Host.exe");
    unsafe {
        assert_eq!(
            spanky_telemetry_bridge_registration_matches(a.as_ptr(), b.as_ptr()),
            1
        );
        assert_eq!(
            spanky_telemetry_bridge_registration_matches(a.as_ptr(), c.as_ptr()),
            0
        );
        assert_eq!(
            spanky_telemetry_bridge_should_attempt_registration_replacement(
                std::ptr::null(),
                a.as_ptr()
            ),
            0
        );
        assert_eq!(
            spanky_telemetry_bridge_should_attempt_registration_replacement(
                b.as_ptr(),
                a.as_ptr()
            ),
            0
        );
        assert_eq!(
            spanky_telemetry_bridge_should_attempt_registration_replacement(
                c.as_ptr(),
                a.as_ptr()
            ),
            1
        );
    }

    let mask = spanky_telemetry_bridge_evaluate_task_gate(0, 1, 1);
    assert_eq!(
        mask,
        BRIDGE_GATE_START_VERIFIED_TASK
            | BRIDGE_GATE_QUERY_BEFORE_START
            | BRIDGE_GATE_REPLACE_VERIFIED_TASK
    );
    let mask_created = spanky_telemetry_bridge_evaluate_task_gate(1, 1, 0);
    assert_eq!(mask_created, BRIDGE_GATE_START_VERIFIED_TASK);
    assert_eq!(spanky_telemetry_bridge_evaluate_task_gate(2, 1, 1), -1);
}
