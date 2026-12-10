use super::*;
use super::part2::*;

impl DotNetDateTime {
    pub const MIN_VALUE: Self = Self(0);
    pub const UNIX_EPOCH: Self = Self(TICKS_AT_UNIX_EPOCH);

    pub fn from_ticks(ticks: i64) -> Option<Self> {
        (0..=MAX_TICKS).contains(&ticks).then_some(Self(ticks))
    }

    pub fn utc_now() -> Self {
        // `duration_since(UNIX_EPOCH)` selže, jsou-li hodiny před rokem 1970
        // (mrtvé CMOS, obnovený snapshot VM). Původní `unwrap_or_default` z toho
        // udělal platnou konstantu 1970-01-01, která se už nikdy neposunula:
        // každá uplynulá doba vyšla nulo, logy i vzorky ztichly a srdeční akce
        // prošly strážním `ticks() > 0`. `from_system_time` umí i záporný posun,
        // tedy hodiny zůstávají pravé a jdou dopředu.
        DotNetDateTime::from_system_time(SystemTime::now()).unwrap_or(Self(0))
    }

    pub fn ticks(self) -> i64 {
        self.0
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

    pub fn saturating_add_seconds(self, seconds: i64) -> Self {
        let delta = seconds.saturating_mul(10_000_000);
        Self(self.0.saturating_add(delta).clamp(0, MAX_TICKS))
    }

    pub fn to_roundtrip(self) -> String {
        let days_since_unix = self.0.div_euclid(TICKS_PER_DAY) - 719_162;
        let ticks_in_day = self.0.rem_euclid(TICKS_PER_DAY);
        let (year, month, day) = civil_from_days(days_since_unix);
        // One tick is 100 ns, so an hour is 36_000_000_000 and a minute
        // 600_000_000 of them. `ticks_in_day` spans a whole day, so only the
        // hour is a plain division; the smaller fields still wrap at 60.
        let hour = ticks_in_day / 36_000_000_000;
        let minute = ticks_in_day / 600_000_000 % 60;
        let second = ticks_in_day / 10_000_000 % 60;
        let fraction = ticks_in_day % 10_000_000;
        format!("{year:04}-{month:02}-{day:02}T{hour:02}:{minute:02}:{second:02}.{fraction:07}Z")
    }

    pub fn parse(value: &str) -> Option<Self> {
        let bytes = value.as_bytes();
        if value.len() < 20 || !has_roundtrip_separators(bytes) {
            return None;
        }
        let date = DateFields::parse(value)?;
        let time = TimeFields::parse(value)?;
        let (fraction, position) = parse_fraction_value(value, bytes)?;
        let offset_seconds = parse_offset_seconds(value, bytes, position)?;
        if !time.is_valid() {
            return None;
        }
        let local_ticks = utc_ticks(date, time, fraction)?;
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
}

/// `yyyy-MM-ddTHH:mm:ss` — the five separators every accepted value must carry.
/// Local wall-clock ticks before the offset is applied, with every field checked
/// for overflow.
pub(super) fn utc_ticks(date: DateFields, time: TimeFields, fraction: i64) -> Option<i64> {
    (date.checked_days()? + 719_162)
        .checked_mul(TICKS_PER_DAY)?
        .checked_add(i64::from(time.hour) * 36_000_000_000)?
        .checked_add(i64::from(time.minute) * 600_000_000)?
        .checked_add(i64::from(time.second) * 10_000_000)?
        .checked_add(fraction)
}

pub(super) fn has_roundtrip_separators(bytes: &[u8]) -> bool {
    bytes.get(4) == Some(&b'-')
        && bytes.get(7) == Some(&b'-')
        && bytes.get(10) == Some(&b'T')
        && bytes.get(13) == Some(&b':')
        && bytes.get(16) == Some(&b':')
}

impl DateFields {
    pub(super) fn parse(value: &str) -> Option<Self> {
        Some(Self {
            year: value.get(0..4)?.parse().ok()?,
            month: value.get(5..7)?.parse().ok()?,
            day: value.get(8..10)?.parse().ok()?,
        })
    }

    /// Days since 1970-01-01, rejecting a month or a day the calendar does not
    /// have.
    pub(super) fn checked_days(self) -> Option<i64> {
        if !(1..=9999).contains(&self.year) || !(1..=12).contains(&self.month) {
            return None;
        }
        if !(1..=days_in_month(self.year, self.month)).contains(&self.day) {
            return None;
        }
        Some(days_from_civil(self.year, self.month, self.day))
    }
}

pub(super) fn days_in_month(year: i32, month: u32) -> u32 {
    match month {
        2 if is_leap_year(year) => 29,
        2 => 28,
        4 | 6 | 9 | 11 => 30,
        _ => 31,
    }
}

impl TimeFields {
    pub(super) fn parse(value: &str) -> Option<Self> {
        Some(Self {
            hour: value.get(11..13)?.parse().ok()?,
            minute: value.get(14..16)?.parse().ok()?,
            second: value.get(17..19)?.parse().ok()?,
        })
    }

    pub(super) fn is_valid(self) -> bool {
        self.hour <= 23 && self.minute <= 59 && self.second <= 59
    }
}
