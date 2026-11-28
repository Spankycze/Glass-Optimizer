use std::fmt;
use std::time::{Instant, SystemTime, UNIX_EPOCH};

use serde::{Deserialize, Deserializer, Serialize, Serializer};
use windows::Win32::System::Performance::{QueryPerformanceCounter, QueryPerformanceFrequency};

pub const TICKS_PER_SECOND: i64 = 10_000_000;
const TICKS_AT_UNIX_EPOCH: i64 = 621_355_968_000_000_000;
const TICKS_PER_DAY: i64 = 864_000_000_000;
const MAX_TICKS: i64 = 3_155_378_975_999_999_999;

#[derive(Clone, Copy, Debug, Eq, PartialEq, Ord, PartialOrd)]
pub struct DotNetDateTime(i64);

impl DotNetDateTime {
    pub const MIN_VALUE: Self = Self(0);
    pub const UNIX_EPOCH: Self = Self(TICKS_AT_UNIX_EPOCH);

    pub fn from_ticks(ticks: i64) -> Option<Self> {
        (0..=MAX_TICKS).contains(&ticks).then_some(Self(ticks))
    }

    pub fn utc_now() -> Self {
        let duration = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .unwrap_or_default();
        let seconds =
            i64::try_from(duration.as_secs().saturating_mul(10_000_000)).unwrap_or(i64::MAX);
        Self(
            TICKS_AT_UNIX_EPOCH
                .saturating_add(seconds)
                .saturating_add(i64::from(duration.subsec_nanos() / 100)),
        )
    }

    pub fn ticks(self) -> i64 {
        self.0
    }

    pub fn to_unix_seconds(self) -> Option<u64> {
        let value = self.0.checked_sub(TICKS_AT_UNIX_EPOCH)?;
        (value >= 0).then_some((value / 10_000_000) as u64)
    }

    pub fn from_system_time(value: SystemTime) -> Option<Self> {
        let ticks = match value.duration_since(UNIX_EPOCH) {
            Ok(duration) => TICKS_AT_UNIX_EPOCH
                .checked_add(i64::try_from(duration.as_secs().checked_mul(10_000_000)?).ok()?)?
                .checked_add(i64::from(duration.subsec_nanos() / 100))?,
            Err(error) => {
                let duration = error.duration();
                TICKS_AT_UNIX_EPOCH
                    .checked_sub(i64::try_from(duration.as_secs().checked_mul(10_000_000)?).ok()?)?
                    .checked_sub(i64::from(duration.subsec_nanos() / 100))?
            }
        };
        Self::from_ticks(ticks)
    }

    pub fn from_windows_filetime(value: u64) -> Option<Self> {
        const WINDOWS_TICKS_AT_UNIX_EPOCH: u64 = 11_644_473_600_000_000;
        let ticks = value
            .checked_sub(WINDOWS_TICKS_AT_UNIX_EPOCH)?
            .checked_add(TICKS_AT_UNIX_EPOCH as u64)?;
        Self::from_ticks(i64::try_from(ticks).ok()?)
    }

    pub fn add_seconds(self, seconds: i64) -> Option<Self> {
        Self::from_ticks(self.0.checked_add(seconds.checked_mul(10_000_000)?)?)
    }

    pub fn saturating_add_seconds(self, seconds: i64) -> Self {
        let delta = seconds.saturating_mul(10_000_000);
        Self(self.0.saturating_add(delta).clamp(0, MAX_TICKS))
    }

    pub fn to_roundtrip(self) -> String {
        let days_since_unix = self.0.div_euclid(TICKS_PER_DAY) - 719_162;
        let ticks_in_day = self.0.rem_euclid(TICKS_PER_DAY);
        let (year, month, day) = civil_from_days(days_since_unix);
        let hour = ticks_in_day / 3_600_000_000_000;
        let minute = ticks_in_day / 60_000_000_000 % 60;
        let second = ticks_in_day / 10_000_000 % 60;
        let fraction = ticks_in_day % 10_000_000;
        format!("{year:04}-{month:02}-{day:02}T{hour:02}:{minute:02}:{second:02}.{fraction:07}Z")
    }

    pub fn parse(value: &str) -> Option<Self> {
        if value.len() < 20 {
            return None;
        }
        let bytes = value.as_bytes();
        if bytes.get(4) != Some(&b'-')
            || bytes.get(7) != Some(&b'-')
            || bytes.get(10) != Some(&b'T')
            || bytes.get(13) != Some(&b':')
            || bytes.get(16) != Some(&b':')
        {
            return None;
        }
        let year = value.get(0..4)?.parse::<i32>().ok()?;
        let month = value.get(5..7)?.parse::<u32>().ok()?;
        let day = value.get(8..10)?.parse::<u32>().ok()?;
        let hour = value.get(11..13)?.parse::<u32>().ok()?;
        let minute = value.get(14..16)?.parse::<u32>().ok()?;
        let second = value.get(17..19)?.parse::<u32>().ok()?;
        let mut position = 19;
        let mut fraction = 0_i64;
        if bytes.get(position) == Some(&b'.') {
            position += 1;
            let start = position;
            while bytes.get(position).is_some_and(u8::is_ascii_digit) {
                position += 1;
            }
            if position == start || position - start > 7 {
                return None;
            }
            let digits = value.get(start..position)?;
            fraction = digits.parse::<i64>().ok()? * 10_i64.pow(7 - digits.len() as u32);
        }
        let offset_seconds = match bytes.get(position) {
            Some(b'Z') if position + 1 == bytes.len() => 0_i64,
            Some(sign @ (b'+' | b'-')) if position + 6 == bytes.len() => {
                let hours = value.get(position + 1..position + 3)?.parse::<i64>().ok()?;
                let minutes = value.get(position + 4..position + 6)?.parse::<i64>().ok()?;
                if value.as_bytes().get(position + 3) != Some(&b':') || hours > 23 || minutes > 59 {
                    return None;
                }
                let offset = hours * 3600 + minutes * 60;
                if *sign == b'-' {
                    -offset
                } else {
                    offset
                }
            }
            _ => return None,
        };
        if !(1..=9999).contains(&year)
            || !(1..=12).contains(&month)
            || !(1..=31).contains(&day)
            || hour > 23
            || minute > 59
            || second > 59
        {
            return None;
        }
        let days = days_from_civil(year, month, day);
        let days_in_month = match month {
            2 if is_leap_year(year) => 29,
            2 => 28,
            4 | 6 | 9 | 11 => 30,
            _ => 31,
        };
        if day > days_in_month {
            return None;
        }
        let local_ticks = (days + 719_162)
            .checked_mul(TICKS_PER_DAY)?
            .checked_add(i64::from(hour) * 3_600_000_000_000)?
            .checked_add(i64::from(minute) * 60_000_000_000)?
            .checked_add(i64::from(second) * 10_000_000)?
            .checked_add(fraction)?;
        Self::from_ticks(local_ticks.checked_sub(offset_seconds.checked_mul(10_000_000)?)?)
    }

    pub fn parse_roundtrip_utc(value: &str) -> Option<Self> {
        let bytes = value.as_bytes();
        if bytes.len() != 28
            || bytes[19] != b'.'
            || !bytes[20..27].iter().all(u8::is_ascii_digit)
            || bytes[27] != b'Z'
        {
            return None;
        }
        Self::parse(value)
    }

    pub fn from_ole_days(days: f64) -> Option<Self> {
        if !days.is_finite() {
            return None;
        }
        let ticks = (days * TICKS_PER_DAY as f64).round();
        if ticks < 0.0 || ticks > MAX_TICKS as f64 {
            return None;
        }
        Self::from_ticks(ticks as i64)
    }

    pub fn to_ole_days(self) -> f64 {
        self.0 as f64 / TICKS_PER_DAY as f64
    }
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
    unsafe { QueryPerformanceCounter(&mut value) }
        .map_err(|error| std::io::Error::from_raw_os_error(error.code().0))?;
    Ok(value)
}

pub fn qpc_frequency() -> std::io::Result<i64> {
    let mut value = 0_i64;
    // SAFETY: Výstupní hodnota žije po celou dobu volání bez dalších ukazatelů.
    unsafe { QueryPerformanceFrequency(&mut value) }
        .map_err(|error| std::io::Error::from_raw_os_error(error.code().0))?;
    (value > 0)
        .then_some(value)
        .ok_or_else(|| std::io::Error::other("QueryPerformanceFrequency vrátila nulu"))
}

pub fn utc_now_ticks() -> i64 {
    DotNetDateTime::utc_now().ticks()
}

pub fn ticks_to_unix_seconds(ticks: i64) -> Option<u64> {
    DotNetDateTime::from_ticks(ticks)?.to_unix_seconds()
}

pub fn unix_seconds_to_ticks(seconds: u64) -> i64 {
    TICKS_AT_UNIX_EPOCH
        .saturating_add(seconds.saturating_mul(10_000_000).min(i64::MAX as u64) as i64)
}

fn is_leap_year(year: i32) -> bool {
    year % 4 == 0 && (year % 100 != 0 || year % 400 == 0)
}

fn days_from_civil(year: i32, month: u32, day: u32) -> i64 {
    let year = i64::from(year) - i64::from(month <= 2);
    let era = if year >= 0 { year } else { year - 399 } / 400;
    let year_of_era = year - era * 400;
    let adjusted_month = i64::from(month) + if month > 2 { -3 } else { 9 };
    let day_of_year = (153 * adjusted_month + 2) / 5 + i64::from(day) - 1;
    let day_of_era = year_of_era * 365 + year_of_era / 4 - year_of_era / 100 + day_of_year;
    era * 146_097 + day_of_era - 719_468
}

fn civil_from_days(days_since_unix: i64) -> (i32, u32, u32) {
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
