use super::*;

pub(super) fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

pub(super) fn valid_ticks(value: i64) -> bool {
    (0..=MAX_DATE_TICKS).contains(&value)
}

pub(super) fn to_ascii_lower(unit: u16) -> u16 {
    if (b'A' as u16..=b'Z' as u16).contains(&unit) {
        unit + 32
    } else {
        unit
    }
}

/// Compares two UTF-16 slices using `OrdinalIgnoreCase` semantics for ASCII.
/// Returns `None` when a non-ASCII mismatch occurs so C# `OrdinalIgnoreCase`
/// handles Unicode case folding identically.
pub(super) fn equals_ordinal_ci(a: &[u16], b: &[u16]) -> Option<bool> {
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

pub(super) fn parse_non_negative_i32(units: &[u16]) -> Option<i32> {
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

pub(super) fn parse_dotnet_version(units: &[u16]) -> Option<DotNetVersion> {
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
    if bridge < legacy_min
        || bridge.major != app.major
        || bridge.minor != app.minor
        || bridge > app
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
    catch_unwind(|| match is_snapshot_fresh(last_write_utc_ticks, now_utc_ticks, max_age_ticks) {
        Some(true) => 1,
        Some(false) => 0,
        None => -1,
    })
    .unwrap_or(-1)
}
