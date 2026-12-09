//! Watchdog heartbeat evidence: .NET round-trip UTC timestamps, the
//! `pid|timestamp` heartbeat line, freshness windows, and the agent
//! process-name allowlist.

use crate::net_semantics::fold_unit;

use super::rules::{valid_ticks, MAX_DATE_TICKS, TICKS_PER_SECOND};

const CLOCK_SKEW_TICKS: i64 = 20_000_000; // 2 seconds in 100ns ticks
const TICKS_PER_DAY: i64 = 864_000_000_000;

pub(super) const MAX_HEARTBEAT_BYTES: usize = 96;
pub(super) const MAX_PROCESS_NAME_UNITS: usize = 256;

const ALLOWED_PROCESS_RUNTIME_HOST: &str = "SpankyhoOptimizer.RuntimeHost";
const ALLOWED_PROCESS_MAIN: &str = "SpankyhoOptimizer";

fn is_leap_year(year: i32) -> bool {
    (year % 4 == 0 && year % 100 != 0) || (year % 400 == 0)
}

fn days_in_month(year: i32, month: u32) -> Option<u32> {
    match month {
        1 | 3 | 5 | 7 | 8 | 10 | 12 => Some(31),
        4 | 6 | 9 | 11 => Some(30),
        2 => Some(if is_leap_year(year) { 29 } else { 28 }),
        _ => None,
    }
}

fn parse_ascii_u32(bytes: &[u8]) -> Option<u32> {
    if bytes.is_empty() {
        return None;
    }
    let mut acc = 0u32;
    for &b in bytes {
        if !b.is_ascii_digit() {
            return None;
        }
        acc = acc.checked_mul(10)?.checked_add((b - b'0') as u32)?;
    }
    Some(acc)
}

fn parse_ascii_i32_positive(bytes: &[u8]) -> Option<i32> {
    if bytes.is_empty() {
        return None;
    }
    let mut acc = 0i32;
    for &b in bytes {
        if !b.is_ascii_digit() {
            return None;
        }
        acc = acc.checked_mul(10)?.checked_add((b - b'0') as i32)?;
    }
    if acc > 0 {
        Some(acc)
    } else {
        None
    }
}

/// Parses an exact .NET round-trip ("O") UTC timestamp `YYYY-MM-DDTHH:MM:SS.fffffffZ`
/// into .NET `DateTime.Ticks` (`100ns` intervals since `0001-01-01T00:00:00Z`).
pub(super) fn parse_iso8601_o_utc_ticks(bytes: &[u8]) -> Option<i64> {
    if bytes.len() != 28 {
        return None;
    }
    if bytes[4] != b'-'
        || bytes[7] != b'-'
        || bytes[10] != b'T'
        || bytes[13] != b':'
        || bytes[16] != b':'
        || bytes[19] != b'.'
        || bytes[27] != b'Z'
    {
        return None;
    }
    let year = parse_ascii_u32(&bytes[0..4])? as i32;
    let month = parse_ascii_u32(&bytes[5..7])?;
    let day = parse_ascii_u32(&bytes[8..10])?;
    let hour = parse_ascii_u32(&bytes[11..13])?;
    let minute = parse_ascii_u32(&bytes[14..16])?;
    let second = parse_ascii_u32(&bytes[17..19])?;
    let frac = parse_ascii_u32(&bytes[20..27])? as i64;

    if !(1..=9999).contains(&year) || hour > 23 || minute > 59 || second > 59 {
        return None;
    }
    let max_day = days_in_month(year, month)?;
    if day < 1 || day > max_day {
        return None;
    }

    const CUMULATIVE_DAYS_NORMAL: [i64; 12] =
        [0, 31, 59, 90, 120, 151, 181, 212, 243, 273, 304, 334];
    const CUMULATIVE_DAYS_LEAP: [i64; 12] = [0, 31, 60, 91, 121, 152, 182, 213, 244, 274, 305, 335];

    let y = (year - 1) as i64;
    let days_before_year = y * 365 + y / 4 - y / 100 + y / 400;
    let days_before_month = if is_leap_year(year) {
        CUMULATIVE_DAYS_LEAP[(month - 1) as usize]
    } else {
        CUMULATIVE_DAYS_NORMAL[(month - 1) as usize]
    };
    let total_days = days_before_year + days_before_month + (day - 1) as i64;
    let time_seconds = (hour as i64) * 3600 + (minute as i64) * 60 + (second as i64);
    let ticks = total_days
        .checked_mul(TICKS_PER_DAY)?
        .checked_add(time_seconds.checked_mul(TICKS_PER_SECOND)?)?
        .checked_add(frac)?;
    if ticks > 0 && ticks <= MAX_DATE_TICKS {
        Some(ticks)
    } else {
        None
    }
}

pub(super) fn parse_heartbeat_bytes(bytes: &[u8]) -> Option<(i32, i64)> {
    if bytes.is_empty() || bytes.len() > MAX_HEARTBEAT_BYTES {
        return None;
    }
    if bytes.iter().any(|&b| !(0x20..=0x7E).contains(&b)) {
        return None;
    }
    let sep = bytes.iter().position(|&b| b == b'|')?;
    if sep == 0 || sep + 1 >= bytes.len() {
        return None;
    }
    if bytes[sep + 1..].contains(&b'|') {
        return None;
    }
    let pid = parse_ascii_i32_positive(&bytes[..sep])?;
    let ticks = parse_iso8601_o_utc_ticks(&bytes[sep + 1..])?;
    Some((pid, ticks))
}

pub(super) fn is_heartbeat_evidence_fresh(
    file_write_utc_ticks: i64,
    reported_utc_ticks: i64,
    now_utc_ticks: i64,
    max_age_ticks: i64,
) -> Option<bool> {
    if !valid_ticks(file_write_utc_ticks)
        || !valid_ticks(reported_utc_ticks)
        || !valid_ticks(now_utc_ticks)
    {
        return None;
    }
    if file_write_utc_ticks == 0 || reported_utc_ticks == 0 || max_age_ticks <= 0 {
        return Some(false);
    }
    if now_utc_ticks > MAX_DATE_TICKS - CLOCK_SKEW_TICKS
        || file_write_utc_ticks > MAX_DATE_TICKS - CLOCK_SKEW_TICKS
    {
        return None;
    }
    let now = now_utc_ticks as i128;
    let file = file_write_utc_ticks as i128;
    let reported = reported_utc_ticks as i128;
    let skew = CLOCK_SKEW_TICKS as i128;
    let max_age = max_age_ticks as i128;

    let file_fresh = file <= now + skew && (now - file) <= max_age;
    let reported_fresh = reported <= now + skew && (now - reported) <= max_age;
    let not_touched_stale = reported <= file + skew;
    Some(file_fresh && reported_fresh && not_touched_stale)
}

fn eq_ascii_ordinal_ignore_case(units: &[u16], expected: &str) -> bool {
    let bytes = expected.as_bytes();
    if units.len() != bytes.len() {
        return false;
    }
    units
        .iter()
        .copied()
        .zip(bytes.iter().copied())
        .all(|(u, b)| fold_unit(u) == u16::from(b.to_ascii_uppercase()))
}

pub(super) fn is_allowed_agent_process_units(units: &[u16]) -> bool {
    eq_ascii_ordinal_ignore_case(units, ALLOWED_PROCESS_RUNTIME_HOST)
        || eq_ascii_ordinal_ignore_case(units, ALLOWED_PROCESS_MAIN)
}
