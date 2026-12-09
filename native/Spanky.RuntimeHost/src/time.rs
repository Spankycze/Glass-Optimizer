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
fn utc_ticks(date: DateFields, time: TimeFields, fraction: i64) -> Option<i64> {
    (date.checked_days()? + 719_162)
        .checked_mul(TICKS_PER_DAY)?
        .checked_add(i64::from(time.hour) * 36_000_000_000)?
        .checked_add(i64::from(time.minute) * 600_000_000)?
        .checked_add(i64::from(time.second) * 10_000_000)?
        .checked_add(fraction)
}

fn has_roundtrip_separators(bytes: &[u8]) -> bool {
    bytes.get(4) == Some(&b'-')
        && bytes.get(7) == Some(&b'-')
        && bytes.get(10) == Some(&b'T')
        && bytes.get(13) == Some(&b':')
        && bytes.get(16) == Some(&b':')
}

struct DateFields {
    year: i32,
    month: u32,
    day: u32,
}

impl DateFields {
    fn parse(value: &str) -> Option<Self> {
        Some(Self {
            year: value.get(0..4)?.parse().ok()?,
            month: value.get(5..7)?.parse().ok()?,
            day: value.get(8..10)?.parse().ok()?,
        })
    }

    /// Days since 1970-01-01, rejecting a month or a day the calendar does not
    /// have.
    fn checked_days(self) -> Option<i64> {
        if !(1..=9999).contains(&self.year) || !(1..=12).contains(&self.month) {
            return None;
        }
        if !(1..=days_in_month(self.year, self.month)).contains(&self.day) {
            return None;
        }
        Some(days_from_civil(self.year, self.month, self.day))
    }
}

fn days_in_month(year: i32, month: u32) -> u32 {
    match month {
        2 if is_leap_year(year) => 29,
        2 => 28,
        4 | 6 | 9 | 11 => 30,
        _ => 31,
    }
}

#[derive(Clone, Copy)]
struct TimeFields {
    hour: u32,
    minute: u32,
    second: u32,
}

impl TimeFields {
    fn parse(value: &str) -> Option<Self> {
        Some(Self {
            hour: value.get(11..13)?.parse().ok()?,
            minute: value.get(14..16)?.parse().ok()?,
            second: value.get(17..19)?.parse().ok()?,
        })
    }

    fn is_valid(self) -> bool {
        self.hour <= 23 && self.minute <= 59 && self.second <= 59
    }
}

/// The optional fraction right after the seconds, scaled to 100 ns ticks; the
/// returned position is the first byte after the seconds and any fraction.
fn parse_fraction_value(value: &str, bytes: &[u8]) -> Option<(i64, usize)> {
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
fn parse_offset_seconds(value: &str, bytes: &[u8], position: usize) -> Option<i64> {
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

#[cfg(test)]
mod tests {
    use super::*;

    /// A timestamp the fan agent really wrote: the `O` format of
    /// `DateTime.UtcNow`, which is the spelling the cross-process heartbeat and
    /// the guard status log must both reproduce and read back unchanged.
    const KNOWN_TICKS: i64 = 639_319_551_997_338_421;
    const KNOWN_TEXT: &str = "2026-12-04T04:26:39.7338421Z";

    fn ticks(year: i32, month: u32, day: u32, hour: u32, minute: u32, second: u32) -> i64 {
        let days = (days_from_civil(year, month, day) + 719_162) * TICKS_PER_DAY;
        days + i64::from(hour) * 36_000_000_000
            + i64::from(minute) * 600_000_000
            + i64::from(second) * 10_000_000
    }

    #[test]
    fn the_calendar_helper_rejects_days_a_month_does_not_have() {
        assert!(DateFields {
            year: 2024,
            month: 2,
            day: 29
        }
        .checked_days()
        .is_some());
        assert!(DateFields {
            year: 2023,
            month: 2,
            day: 29
        }
        .checked_days()
        .is_none());
        assert!(DateFields {
            year: 2026,
            month: 4,
            day: 31
        }
        .checked_days()
        .is_none());
        assert!(DateFields {
            year: 2026,
            month: 6,
            day: 30
        }
        .checked_days()
        .is_some());
        assert!(DateFields {
            year: 2026,
            month: 0,
            day: 1
        }
        .checked_days()
        .is_none());
        assert!(DateFields {
            year: 0,
            month: 5,
            day: 1
        }
        .checked_days()
        .is_none());
        assert!(DateFields {
            year: 10_000,
            month: 1,
            day: 1
        }
        .checked_days()
        .is_none());
        assert!(DateFields {
            year: 2026,
            month: 5,
            day: 0
        }
        .checked_days()
        .is_none());
        assert_eq!(days_in_month(2026, 9), 30);
        assert_eq!(days_in_month(2026, 12), 31);
    }

    #[test]
    fn the_time_helper_rejects_impossible_clock_fields() {
        assert!(TimeFields {
            hour: 23,
            minute: 59,
            second: 59
        }
        .is_valid());
        assert!(!TimeFields {
            hour: 24,
            minute: 0,
            second: 0
        }
        .is_valid());
        assert!(!TimeFields {
            hour: 0,
            minute: 60,
            second: 0
        }
        .is_valid());
        assert!(!TimeFields {
            hour: 0,
            minute: 0,
            second: 60
        }
        .is_valid());
    }

    #[test]
    fn the_fraction_helper_scales_pad_and_reject_out_of_range_digit_runs() {
        let text = "2026-12-04T04:26:39.7338421Z";
        assert_eq!(
            parse_fraction_value(text, text.as_bytes()),
            Some((7_338_421, 27))
        );
        let text = "2026-12-04T04:26:39.5Z";
        assert_eq!(
            parse_fraction_value(text, text.as_bytes()),
            Some((5_000_000, 21))
        );
        let text = "2026-12-04T04:26:39Z";
        assert_eq!(parse_fraction_value(text, text.as_bytes()), Some((0, 19)));
        let text = "2026-12-04T04:26:39.Z";
        assert_eq!(parse_fraction_value(text, text.as_bytes()), None);
        let text = "2026-12-04T04:26:39.12345678Z";
        assert_eq!(parse_fraction_value(text, text.as_bytes()), None);
    }

    #[test]
    fn the_offset_helper_needs_the_suffix_to_end_the_value() {
        let text = "2026-12-04T04:26:39.7338421-05:30";
        let bytes = text.as_bytes();
        let (_, position) = parse_fraction_value(text, bytes).expect("fraction");
        assert_eq!(parse_offset_seconds(text, bytes, position), Some(-19_800));
        let text = "2026-12-04T04:26:39.7338421+23:59";
        let bytes = text.as_bytes();
        let (_, position) = parse_fraction_value(text, bytes).expect("fraction");
        assert_eq!(parse_offset_seconds(text, bytes, position), Some(86_340));
        let text = "2026-12-04T04:26:39.7338421+24:00";
        let bytes = text.as_bytes();
        let (_, position) = parse_fraction_value(text, bytes).expect("fraction");
        assert_eq!(parse_offset_seconds(text, bytes, position), None);
        let text = "2026-12-04T04:26:39.7338421Zx";
        let bytes = text.as_bytes();
        let (_, position) = parse_fraction_value(text, bytes).expect("fraction");
        assert_eq!(parse_offset_seconds(text, bytes, position), None);
        let text = "2026-12-04T04:26:39.7338421+01-30";
        let bytes = text.as_bytes();
        let (_, position) = parse_fraction_value(text, bytes).expect("fraction");
        assert_eq!(parse_offset_seconds(text, bytes, position), None);
    }

    #[test]
    fn a_known_instant_formats_and_parses_to_the_same_ticks() {
        let value = DotNetDateTime::from_ticks(KNOWN_TICKS).expect("in range");
        assert_eq!(value.to_roundtrip(), KNOWN_TEXT);
        assert_eq!(value.to_string(), KNOWN_TEXT);
        assert_eq!(DotNetDateTime::parse(KNOWN_TEXT), Some(value));
        assert_eq!(DotNetDateTime::parse_roundtrip_utc(KNOWN_TEXT), Some(value));
    }

    /// Mrtvé CMOS nebo obnovený snapshot dají hodiny před rokem 1970. Cesta,
    /// kterou nyní používá i `utc_now()`, musí vrátit rostoucí ticky, ne nulu.
    #[test]
    fn a_pre_epoch_clock_still_maps_to_advancing_ticks() {
        let before = UNIX_EPOCH - std::time::Duration::from_secs(400 * 86_400);
        let value = DotNetDateTime::from_system_time(before).expect("stále v rozsahu .NET");
        assert!(value.ticks() > 0);
        assert!(value < DotNetDateTime::UNIX_EPOCH);
        let later = DotNetDateTime::from_system_time(before + std::time::Duration::from_secs(1))
            .expect("stále v rozsahu .NET");
        assert_eq!(later.ticks() - value.ticks(), TICKS_PER_SECOND);
    }

    /// The 100-hour/100-minute regression: a wrong field divisor still prints a
    /// plausible-looking string, so only a full sweep over the day catches it.
    #[test]
    fn every_hour_minute_and_second_of_a_day_round_trips() {
        for hour in 0..24 {
            for minute in 0..60 {
                for second in [0_u32, 1, 59] {
                    let value =
                        DotNetDateTime::from_ticks(ticks(2026, 12, 4, hour, minute, second))
                            .expect("in range");
                    let text = value.to_roundtrip();
                    assert_eq!(
                        DotNetDateTime::parse(&text),
                        Some(value),
                        "hour {hour} minute {minute} second {second} formatted as {text}"
                    );
                    let bytes = text.as_bytes();
                    assert_eq!(&bytes[11..13], format!("{hour:02}").as_bytes());
                    assert_eq!(&bytes[14..16], format!("{minute:02}").as_bytes());
                    assert_eq!(&bytes[17..19], format!("{second:02}").as_bytes());
                }
            }
        }
    }

    #[test]
    fn day_month_year_and_tick_boundaries_format_as_dotnet_does() {
        let cases = [
            (DotNetDateTime::MIN_VALUE, "0001-01-01T00:00:00.0000000Z"),
            (DotNetDateTime::UNIX_EPOCH, "1970-01-01T00:00:00.0000000Z"),
            (
                DotNetDateTime::from_ticks(ticks(2024, 2, 29, 23, 59, 59)).expect("leap day"),
                "2024-02-29T23:59:59.0000000Z",
            ),
            (
                DotNetDateTime::from_ticks(MAX_TICKS).expect("max"),
                "9999-12-31T23:59:59.9999999Z",
            ),
        ];
        for (value, expected) in cases {
            assert_eq!(value.to_roundtrip(), expected);
            assert_eq!(DotNetDateTime::parse(expected), Some(value));
        }
        assert_eq!(DotNetDateTime::from_ticks(MAX_TICKS + 1), None);
        assert_eq!(DotNetDateTime::from_ticks(-1), None);
    }

    #[test]
    fn fractional_precision_and_utc_offsets_are_normalized() {
        // Shorter fractions are tenths/hundredths, not microseconds, and a
        // non-UTC offset shifts the ticks before the value is compared.
        let base = DotNetDateTime::from_ticks(KNOWN_TICKS).expect("in range");
        assert_eq!(
            DotNetDateTime::parse("2026-12-04T04:26:39.7Z"),
            DotNetDateTime::from_ticks(KNOWN_TICKS - 338_421)
        );
        assert_eq!(
            DotNetDateTime::parse("2026-12-04T04:26:39Z"),
            DotNetDateTime::from_ticks(KNOWN_TICKS - 7_338_421)
        );
        assert_eq!(
            DotNetDateTime::parse("2026-12-04T05:26:39.7338421+01:00"),
            Some(base)
        );
        assert_eq!(
            DotNetDateTime::parse("2026-12-03T23:26:39.7338421-05:00"),
            Some(base)
        );
        // `parse_roundtrip_utc` is the heartbeat spelling: full precision and Z.
        assert_eq!(
            DotNetDateTime::parse_roundtrip_utc("2026-12-04T05:26:39.7338421+01:00"),
            None
        );
    }

    #[test]
    fn malformed_heartbeat_and_journal_text_is_refused_not_guessed() {
        for text in [
            "",
            "2026-12-04",
            "2026-12-04T04:26:39",
            "2026-12-4T04:26:39.0000000Z",
            "2026/12/04T04:26:39.7338421Z",
            "2026-12-04 04:26:39.7338421Z",
            "2026-12-04T04:26:39.73384211Z",
            "2026-12-04T24:26:39.7338421Z",
            "2026-12-04T04:60:39.7338421Z",
            "2026-12-04T04:26:60.7338421Z",
            "2026-02-30T04:26:39.7338421Z",
            "2026-13-01T04:26:39.7338421Z",
            "2026-12-04T04:26:39.7338421",
            "2026-12-04T04:26:39.7338421ZZ",
            "2026-12-04T04:26:39.7338421+0100",
        ] {
            assert_eq!(DotNetDateTime::parse(text), None, "accepted {text:?}");
        }
        // 2024 is a leap year, 2026 and 1900 are not.
        assert!(DotNetDateTime::parse("2024-02-29T00:00:00.0000000Z").is_some());
        assert!(DotNetDateTime::parse("1900-02-29T00:00:00.0000000Z").is_none());
    }

    #[test]
    fn heartbeat_payloads_carry_only_the_documented_process_id_and_utc_form() {
        let payload = format!("4242|{KNOWN_TEXT}");
        assert_eq!(
            parse_heartbeat(payload.as_bytes()),
            Some((
                4242,
                DotNetDateTime::from_ticks(KNOWN_TICKS).expect("in range")
            ))
        );
        for bad in [
            "",
            "4242",
            "|{KNOWN_TEXT}",
            "0|{KNOWN_TEXT}",
            "-1|{KNOWN_TEXT}",
            "4242|2026-12-04T04:26:39Z",
            "4242|{KNOWN_TEXT}|extra",
            "42 42|{KNOWN_TEXT}",
            "4242|{KNOWN_TEXT}\n",
            "4242\x00|{KNOWN_TEXT}",
        ] {
            let bytes = bad.replace("{KNOWN_TEXT}", KNOWN_TEXT);
            assert_eq!(parse_heartbeat(bytes.as_bytes()), None, "accepted {bad:?}");
        }
    }

    #[test]
    fn saturating_arithmetic_stays_inside_the_dotnet_range() {
        assert_eq!(
            DotNetDateTime::MIN_VALUE.saturating_add_seconds(-10),
            DotNetDateTime::MIN_VALUE
        );
        assert_eq!(
            DotNetDateTime::from_ticks(MAX_TICKS)
                .expect("max")
                .saturating_add_seconds(10),
            DotNetDateTime::from_ticks(MAX_TICKS).expect("max")
        );
        assert_eq!(
            base_plus_seconds(KNOWN_TICKS, 3_600),
            DotNetDateTime::from_ticks(KNOWN_TICKS + 3_600 * TICKS_PER_SECOND).expect("in range")
        );
    }

    fn base_plus_seconds(ticks: i64, seconds: i64) -> DotNetDateTime {
        DotNetDateTime::from_ticks(ticks)
            .expect("in range")
            .saturating_add_seconds(seconds)
    }
}
