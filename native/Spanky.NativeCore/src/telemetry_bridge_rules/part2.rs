use super::*;
use super::part1::*;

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
