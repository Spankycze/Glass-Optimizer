use super::*;

/// The optional fraction right after the seconds, scaled to 100 ns ticks; the
/// returned position is the first byte after the seconds and any fraction.
pub(super) fn parse_fraction_value(value: &str, bytes: &[u8]) -> Option<(i64, usize)> {
    let mut position = 19;
    if bytes.get(position) != Some(&b'.') {
        return Some((0, position));
    }
    position += 1;
    let start = position;
    while bytes.get(position).is_some_and(u8::is_ascii_digit) {
        position += 1;
    }
    if position == start || position - start > 7 {
        return None;
    }
    let digits = value.get(start..position)?;
    let fraction = digits.parse::<i64>().ok()? * 10_i64.pow(7 - digits.len() as u32);
    Some((fraction, position))
}

/// `Z` or a `±HH:MM` suffix ending the value, as seconds east of UTC.
pub(super) fn parse_offset_seconds(value: &str, bytes: &[u8], position: usize) -> Option<i64> {
    let sign = match bytes.get(position) {
        Some(b'Z') if position + 1 == bytes.len() => return Some(0),
        Some(sign @ (b'+' | b'-')) if position + 6 == bytes.len() => *sign,
        _ => return None,
    };
    let hours = value.get(position + 1..position + 3)?.parse::<i64>().ok()?;
    let minutes = value.get(position + 4..position + 6)?.parse::<i64>().ok()?;
    if bytes.get(position + 3) != Some(&b':') || hours > 23 || minutes > 59 {
        return None;
    }
    let offset = hours * 3600 + minutes * 60;
    Some(if sign == b'-' { -offset } else { offset })
}

impl fmt::Display for DotNetDateTime {
    fn fmt(&self, formatter: &mut fmt::Formatter<'_>) -> fmt::Result {
        formatter.write_str(&self.to_roundtrip())
    }
}

impl Serialize for DotNetDateTime {
    fn serialize<S: Serializer>(&self, serializer: S) -> Result<S::Ok, S::Error> {
        serializer.serialize_str(&self.to_roundtrip())
    }
}

impl<'de> Deserialize<'de> for DotNetDateTime {
    fn deserialize<D: Deserializer<'de>>(deserializer: D) -> Result<Self, D::Error> {
        let value = String::deserialize(deserializer)?;
        Self::parse(&value).ok_or_else(|| serde::de::Error::custom("invalid .NET DateTime"))
    }
}

pub fn parse_heartbeat(payload: &[u8]) -> Option<(i32, DotNetDateTime)> {
    if payload.is_empty()
        || payload.len() > 96
        || !payload.iter().all(|byte| (0x20..=0x7e).contains(byte))
    {
        return None;
    }
    let separator = payload.iter().position(|byte| *byte == b'|')?;
    if separator == 0
        || separator + 1 == payload.len()
        || payload[separator + 1..].contains(&b'|')
        || !payload[..separator].iter().all(u8::is_ascii_digit)
    {
        return None;
    }
    let process_id = std::str::from_utf8(&payload[..separator])
        .ok()?
        .parse::<i32>()
        .ok()?;
    if process_id <= 0 {
        return None;
    }
    let timestamp =
        DotNetDateTime::parse_roundtrip_utc(std::str::from_utf8(&payload[separator + 1..]).ok()?)?;
    (timestamp.ticks() > 0).then_some((process_id, timestamp))
}

pub fn monotonic_now() -> Instant {
    Instant::now()
}

pub fn qpc_now() -> std::io::Result<i64> {
    let mut value = 0_i64;
    // SAFETY: Výstupní hodnota žije po celé dobu volání bez dalších ukazatelů.
    unsafe { QueryPerformanceCounter(&mut value) }.map_err(crate::win32_error::io_error)?;
    Ok(value)
}

pub fn qpc_frequency() -> std::io::Result<i64> {
    let mut value = 0_i64;
    // SAFETY: Výstupní hodnota žije po celou dobu volání bez dalších ukazatelů.
    unsafe { QueryPerformanceFrequency(&mut value) }.map_err(crate::win32_error::io_error)?;
    (value > 0)
        .then_some(value)
        .ok_or_else(|| std::io::Error::other("QueryPerformanceFrequency vrátila nulu"))
}

pub(super) fn is_leap_year(year: i32) -> bool {
    year % 4 == 0 && (year % 100 != 0 || year % 400 == 0)
}

pub(super) fn days_from_civil(year: i32, month: u32, day: u32) -> i64 {
    let year = i64::from(year) - i64::from(month <= 2);
    let era = if year >= 0 { year } else { year - 399 } / 400;
    let year_of_era = year - era * 400;
    let adjusted_month = i64::from(month) + if month > 2 { -3 } else { 9 };
    let day_of_year = (153 * adjusted_month + 2) / 5 + i64::from(day) - 1;
    let day_of_era = year_of_era * 365 + year_of_era / 4 - year_of_era / 100 + day_of_year;
    era * 146_097 + day_of_era - 719_468
}

pub(super) fn civil_from_days(days_since_unix: i64) -> (i32, u32, u32) {
    let days = days_since_unix + 719_468;
    let era = if days >= 0 { days } else { days - 146_096 } / 146_097;
    let day_of_era = days - era * 146_097;
    let year_of_era =
        (day_of_era - day_of_era / 1460 + day_of_era / 36_524 - day_of_era / 146_096) / 365;
    let mut year = year_of_era + era * 400;
    let day_of_year = day_of_era - (365 * year_of_era + year_of_era / 4 - year_of_era / 100);
    let month_prime = (5 * day_of_year + 2) / 153;
    let day = day_of_year - (153 * month_prime + 2) / 5 + 1;
    let month = month_prime + if month_prime < 10 { 3 } else { -9 };
    year += i64::from(month <= 2);
    (year as i32, month as u32, day as u32)
}
