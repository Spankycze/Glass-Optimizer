//! Pure snapshot freshness, compatibility, retry-backoff, IO-failure cadence,
//! and registration-gate rules for `HardwareTelemetryBridgeService.cs` and
//! `HardwareTelemetryBridgeService.Publish.cs` (Wave 10, ABI `0x000D8E00`).

use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::read_bounded_utf16_units;

const MAX_DATE_TICKS: i64 = 3_155_378_975_999_999_999;
const CLOCK_SKEW_TICKS: i128 = 20_000_000; // 2 seconds in 100ns ticks
const MAX_FIELD_UNITS: usize = 4_096;

const CURRENT_SCHEMA_VERSION: i32 = 1;
const LEGACY_MIN_MAJOR: i32 = 15;
const LEGACY_MIN_MINOR: i32 = 4;
const LEGACY_MIN_BUILD: i32 = 594;
const MAX_IO_FAILURES: i32 = 1_000_000;
const RETRY_BACKOFF_STEP_MS: i32 = 40;

/// `spanky_telemetry_bridge_evaluate_task_gate` result bitflags.
pub const BRIDGE_GATE_START_VERIFIED_TASK: i32 = 1 << 0;
pub const BRIDGE_GATE_QUERY_BEFORE_START: i32 = 1 << 1;
pub const BRIDGE_GATE_REPLACE_VERIFIED_TASK: i32 = 1 << 2;

#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord)]
struct DotNetVersion {
    major: i32,
    minor: i32,
    build: i32,
    revision: i32,
}

fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

fn valid_ticks(value: i64) -> bool {
    (0..=MAX_DATE_TICKS).contains(&value)
}

fn to_ascii_lower(unit: u16) -> u16 {
    if (b'A' as u16..=b'Z' as u16).contains(&unit) {
        unit + 32
    } else {
        unit
    }
}

/// Compares two UTF-16 slices using `OrdinalIgnoreCase` semantics for ASCII.
/// Returns `None` when a non-ASCII mismatch occurs so C# `OrdinalIgnoreCase`
/// handles Unicode case folding identically.
fn equals_ordinal_ci(a: &[u16], b: &[u16]) -> Option<bool> {
    if a.len() != b.len() {
        return Some(false);
    }
    if a == b {
        return Some(true);
    }
    if a.iter().all(|&u| u < 0x0080) && b.iter().all(|&u| u < 0x0080) {
        return Some(
            a.iter()
                .zip(b.iter())
                .all(|(&x, &y)| to_ascii_lower(x) == to_ascii_lower(y)),
        );
    }
    None
}

fn parse_non_negative_i32(units: &[u16]) -> Option<i32> {
    if units.is_empty() {
        return None;
    }
    let mut acc: i32 = 0;
    for &u in units {
        if !(b'0' as u16..=b'9' as u16).contains(&u) {
            return None;
        }
        acc = acc.checked_mul(10)?.checked_add((u - b'0' as u16) as i32)?;
    }
    Some(acc)
}

fn parse_dotnet_version(units: &[u16]) -> Option<DotNetVersion> {
    let mut start = 0usize;
    let mut end = units.len();
    while start < end && (units[start] == b' ' as u16 || units[start] == b'\t' as u16) {
        start += 1;
    }
    while end > start && (units[end - 1] == b' ' as u16 || units[end - 1] == b'\t' as u16) {
        end -= 1;
    }
    let trimmed = &units[start..end];
    if trimmed.is_empty() {
        return None;
    }

    let mut parts = [0i32; 4];
    let mut count = 0usize;
    let mut seg_start = 0usize;
    for i in 0..=trimmed.len() {
        if i == trimmed.len() || trimmed[i] == b'.' as u16 {
            if count >= 4 {
                return None;
            }
            parts[count] = parse_non_negative_i32(&trimmed[seg_start..i])?;
            count += 1;
            seg_start = i + 1;
        }
    }
    if count < 2 {
        return None;
    }
    Some(DotNetVersion {
        major: parts[0],
        minor: parts[1],
        build: if count >= 3 { parts[2] } else { -1 },
        revision: if count >= 4 { parts[3] } else { -1 },
    })
}

pub(crate) fn is_snapshot_fresh(
    last_write_utc_ticks: i64,
    now_utc_ticks: i64,
    max_age_ticks: i64,
) -> Option<bool> {
    if !valid_ticks(last_write_utc_ticks) || !valid_ticks(now_utc_ticks) {
        return None;
    }
    let age = (now_utc_ticks as i128) - (last_write_utc_ticks as i128);
    Some(age >= -CLOCK_SKEW_TICKS && age <= max_age_ticks as i128)
}

pub(crate) fn is_snapshot_compatible(
    schema_version: Option<i32>,
    bridge_version: &[u16],
    current_version: &[u16],
) -> bool {
    if schema_version == Some(CURRENT_SCHEMA_VERSION) {
        return true;
    }
    if let Some(sv) = schema_version {
        if sv != 0 {
            return false;
        }
    }
    let (Some(bridge), Some(app)) = (
        parse_dotnet_version(bridge_version),
        parse_dotnet_version(current_version),
    ) else {
        return false;
    };
    let legacy_min = DotNetVersion {
        major: LEGACY_MIN_MAJOR,
        minor: LEGACY_MIN_MINOR,
        build: LEGACY_MIN_BUILD,
        revision: -1,
    };
    if bridge < legacy_min || bridge.major != app.major || bridge.minor != app.minor || bridge > app
    {
        return false;
    }
    (app.build as i64) - (bridge.build as i64) <= 2
}

pub(crate) fn step_io_failure(current_failures: i32) -> Option<(i32, bool)> {
    if current_failures < 0 {
        return None;
    }
    let next = current_failures.saturating_add(1).min(MAX_IO_FAILURES);
    let should_log = next == 1 || next == 5 || next % 30 == 0;
    Some((next, should_log))
}

pub(crate) fn retry_backoff_ms(attempt: i32, max_attempts: i32) -> Option<i32> {
    if attempt < 1 || max_attempts < 1 {
        return None;
    }
    if attempt >= max_attempts {
        return Some(0);
    }
    Some(attempt.saturating_mul(RETRY_BACKOFF_STEP_MS))
}

/// Steps the bridge snapshot IO failure counter (capped at 1,000,000) and reports
/// whether the failure should be logged (`1`, `5`, or every `30`th).
///
/// # Safety
/// `out_next_failures` must point to writable `i32` storage.
#[no_mangle]
pub unsafe extern "C" fn spanky_telemetry_bridge_step_io_failure(
    current_failures: i32,
    out_next_failures: *mut i32,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if out_next_failures.is_null() {
            return -1;
        }
        match step_io_failure(current_failures) {
            Some((next, should_log)) => {
                *out_next_failures = next;
                i32::from(should_log)
            }
            None => -1,
        }
    }))
    .unwrap_or(-1)
}

/// Evaluates bridge snapshot freshness with a 2-second future clock-skew tolerance.
#[no_mangle]
pub extern "C" fn spanky_telemetry_bridge_is_snapshot_fresh(
    last_write_utc_ticks: i64,
    now_utc_ticks: i64,
    max_age_ticks: i64,
) -> i32 {
    catch_unwind(
        || match is_snapshot_fresh(last_write_utc_ticks, now_utc_ticks, max_age_ticks) {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        },
    )
    .unwrap_or(-1)
}

/// Validates a read bridge snapshot (elevation, freshness, and either exact current version
/// or schema/version compatibility).
///
/// Returns `1` (accept), `0` (reject), or `-1` (invalid args / non-ASCII fallback).
///
/// # Safety
/// `bridge_version` and `current_version` must be null or NUL-terminated UTF-16 strings.
#[no_mangle]
pub unsafe extern "C" fn spanky_telemetry_bridge_validate_snapshot_read(
    elevated: u8,
    last_write_utc_ticks: i64,
    now_utc_ticks: i64,
    max_age_ticks: i64,
    require_current_version: u8,
    has_schema_version: u8,
    schema_version: i32,
    bridge_version: *const u16,
    current_version: *const u16,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let (Some(is_elevated), Some(req_current), Some(has_schema)) = (
            flag(elevated),
            flag(require_current_version),
            flag(has_schema_version),
        ) else {
            return -1;
        };
        if !is_elevated {
            return 0;
        }
        let Some(fresh) = is_snapshot_fresh(last_write_utc_ticks, now_utc_ticks, max_age_ticks)
        else {
            return -1;
        };
        if !fresh {
            return 0;
        }

        let bridge_units = if bridge_version.is_null() {
            Vec::new()
        } else {
            let Some(u) = read_bounded_utf16_units(bridge_version, MAX_FIELD_UNITS) else {
                return -1;
            };
            u
        };
        let current_units = if current_version.is_null() {
            Vec::new()
        } else {
            let Some(u) = read_bounded_utf16_units(current_version, MAX_FIELD_UNITS) else {
                return -1;
            };
            u
        };

        if req_current {
            return match equals_ordinal_ci(&bridge_units, &current_units) {
                Some(true) => 1,
                Some(false) => 0,
                None => -1,
            };
        }

        let schema_opt = if has_schema {
            Some(schema_version)
        } else {
            None
        };
        i32::from(is_snapshot_compatible(
            schema_opt,
            &bridge_units,
            &current_units,
        ))
    }))
    .unwrap_or(-1)
}

/// Computes the atomic rename retry backoff in milliseconds (`attempt * 40`),
/// returning `0` when attempts are exhausted (`attempt >= max_attempts`), or `-1` on invalid args.
#[no_mangle]
pub extern "C" fn spanky_telemetry_bridge_retry_backoff_ms(attempt: i32, max_attempts: i32) -> i32 {
    catch_unwind(|| retry_backoff_ms(attempt, max_attempts).unwrap_or(-1)).unwrap_or(-1)
}

/// Checks whether two registration stamp strings match (`OrdinalIgnoreCase` for ASCII).
///
/// Returns `1` (match), `0` (mismatch), or `-1` (fallback / invalid).
///
/// # Safety
/// `actual` and `expected` must point to NUL-terminated UTF-16 strings.
#[no_mangle]
pub unsafe extern "C" fn spanky_telemetry_bridge_registration_matches(
    actual: *const u16,
    expected: *const u16,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let (Some(a), Some(e)) = (
            read_bounded_utf16_units(actual, MAX_FIELD_UNITS),
            read_bounded_utf16_units(expected, MAX_FIELD_UNITS),
        ) else {
            return -1;
        };
        match equals_ordinal_ci(&a, &e) {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        }
    }))
    .unwrap_or(-1)
}

/// Evaluates `HardwareTelemetryBridgeService.ShouldAttemptRegistrationReplacement(current, expected)`.
///
/// A null `current` stamp represents an unreadable stamp and always returns `0`.
///
/// # Safety
/// `current` may be null or a NUL-terminated UTF-16 string; `expected` must be a NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_telemetry_bridge_should_attempt_registration_replacement(
    current: *const u16,
    expected: *const u16,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if current.is_null() {
            return 0;
        }
        let (Some(c), Some(e)) = (
            read_bounded_utf16_units(current, MAX_FIELD_UNITS),
            read_bounded_utf16_units(expected, MAX_FIELD_UNITS),
        ) else {
            return -1;
        };
        match equals_ordinal_ci(&c, &e) {
            Some(true) => 0,
            Some(false) => 1,
            None => -1,
        }
    }))
    .unwrap_or(-1)
}

/// Evaluates the pure task-registration start/query/replace gates.
#[no_mangle]
pub extern "C" fn spanky_telemetry_bridge_evaluate_task_gate(
    task_created_this_call: u8,
    query_succeeded: u8,
    stop_succeeded: u8,
) -> i32 {
    catch_unwind(|| {
        let (Some(created), Some(queried), Some(stopped)) = (
            flag(task_created_this_call),
            flag(query_succeeded),
            flag(stop_succeeded),
        ) else {
            return -1;
        };
        let mut mask = 0i32;
        if queried {
            mask |= BRIDGE_GATE_START_VERIFIED_TASK;
        }
        if !created {
            mask |= BRIDGE_GATE_QUERY_BEFORE_START;
        }
        if queried && stopped {
            mask |= BRIDGE_GATE_REPLACE_VERIFIED_TASK;
        }
        mask
    })
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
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
        assert_eq!(
            spanky_telemetry_bridge_is_snapshot_fresh(-1, now, 6 * sec),
            -1
        );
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
}
