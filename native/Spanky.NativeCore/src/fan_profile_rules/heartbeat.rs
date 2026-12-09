//! Heartbeat parsing, freshness, agent-name matching and telemetry sanitising.

use super::rules::valid_ticks;
use super::*;
use crate::net_semantics::{fold_unit, round_digits};

pub(super) fn is_leap_year(year: i32) -> bool {
    (year % 4 == 0 && year % 100 != 0) || (year % 400 == 0)
}

pub(super) fn days_in_month(year: i32, month: u32) -> Option<u32> {
    match month {
        1 | 3 | 5 | 7 | 8 | 10 | 12 => Some(31),
        4 | 6 | 9 | 11 => Some(30),
        2 => Some(if is_leap_year(year) { 29 } else { 28 }),
        _ => None,
    }
}

pub(super) fn parse_ascii_u32(bytes: &[u8]) -> Option<u32> {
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

pub(super) fn parse_ascii_i32_positive(bytes: &[u8]) -> Option<i32> {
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
    if acc > 0 { Some(acc) } else { None }
}

/// Parses an exact .NET round-trip ("O") UTC timestamp `YYYY-MM-DDTHH:MM:SS.fffffffZ`
/// into .NET `DateTime.Ticks` (`100ns` intervals since `0001-01-01T00:00:00Z`).
/// Fixed shape of an exact .NET round-trip timestamp: length and separator bytes.
const HEARTBEAT_O_LEN: usize = 28;
const HEARTBEAT_O_SEPARATORS: [(usize, u8); 7] = [
    (4, b'-'),
    (7, b'-'),
    (10, b'T'),
    (13, b':'),
    (16, b':'),
    (19, b'.'),
    (27, b'Z'),
];
const CUMULATIVE_DAYS_NORMAL: [i64; 12] = [0, 31, 59, 90, 120, 151, 181, 212, 243, 273, 304, 334];
const CUMULATIVE_DAYS_LEAP: [i64; 12] = [0, 31, 60, 91, 121, 152, 182, 213, 244, 274, 305, 335];

struct HeartbeatFields {
    year: i32,
    month: u32,
    day: u32,
    hour: u32,
    minute: u32,
    second: u32,
    frac: i64,
}

fn heartbeat_layout_is_exact(bytes: &[u8]) -> bool {
    bytes.len() == HEARTBEAT_O_LEN
        && HEARTBEAT_O_SEPARATORS
            .iter()
            .all(|&(index, expected)| bytes[index] == expected)
}

fn parse_heartbeat_fields(bytes: &[u8]) -> Option<HeartbeatFields> {
    Some(HeartbeatFields {
        year: parse_ascii_u32(&bytes[0..4])? as i32,
        month: parse_ascii_u32(&bytes[5..7])?,
        day: parse_ascii_u32(&bytes[8..10])?,
        hour: parse_ascii_u32(&bytes[11..13])?,
        minute: parse_ascii_u32(&bytes[14..16])?,
        second: parse_ascii_u32(&bytes[17..19])?,
        frac: parse_ascii_u32(&bytes[20..27])? as i64,
    })
}

fn heartbeat_fields_are_in_range(fields: &HeartbeatFields) -> bool {
    if !(1..=9999).contains(&fields.year)
        || fields.hour > 23
        || fields.minute > 59
        || fields.second > 59
    {
        return false;
    }
    days_in_month(fields.year, fields.month)
        .is_some_and(|max_day| (1..=max_day).contains(&fields.day))
}

fn days_before_year(year: i32) -> i64 {
    let y = (year - 1) as i64;
    y * 365 + y / 4 - y / 100 + y / 400
}

fn days_before_month(year: i32, month: u32) -> i64 {
    let table = if is_leap_year(year) {
        CUMULATIVE_DAYS_LEAP
    } else {
        CUMULATIVE_DAYS_NORMAL
    };
    table[(month - 1) as usize]
}

fn ticks_from_fields(fields: &HeartbeatFields) -> Option<i64> {
    let total_days = days_before_year(fields.year)
        + days_before_month(fields.year, fields.month)
        + (fields.day - 1) as i64;
    let time_seconds =
        (fields.hour as i64) * 3600 + (fields.minute as i64) * 60 + (fields.second as i64);
    total_days
        .checked_mul(TICKS_PER_DAY)?
        .checked_add(time_seconds.checked_mul(TICKS_PER_SECOND)?)?
        .checked_add(fields.frac)
}

/// Parses an exact .NET round-trip ("O") UTC timestamp `YYYY-MM-DDTHH:MM:SS.fffffffZ`
/// into .NET `DateTime.Ticks` (`100ns` intervals since `0001-01-01T00:00:00Z`).
pub(super) fn parse_iso8601_o_utc_ticks(bytes: &[u8]) -> Option<i64> {
    if !heartbeat_layout_is_exact(bytes) {
        return None;
    }
    let fields = parse_heartbeat_fields(bytes)?;
    if !heartbeat_fields_are_in_range(&fields) {
        return None;
    }
    let ticks = ticks_from_fields(&fields)?;
    (ticks > 0 && ticks <= MAX_DATE_TICKS).then_some(ticks)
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

pub(super) fn eq_ascii_ordinal_ignore_case(units: &[u16], expected: &str) -> bool {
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

pub(super) fn sanitize_health_telemetry(
    temp_c: Option<f64>,
    load_percent: f64,
) -> (Option<f64>, f64) {
    let valid_temp = temp_c.filter(|&t| t.is_finite() && t > 5.0 && t < 150.0);
    let rounded_load = if load_percent.is_finite() && (0.0..=100.0).contains(&load_percent) {
        round_digits(load_percent, 1)
    } else {
        -1.0
    };
    (valid_temp, rounded_load)
}
