/// The six fields of the `YYYYMMDDHHMMSS` half, still unvalidated apart from
/// their width and digits.
struct Stamp {
    year: i64,
    month: i64,
    day: i64,
    hour: i64,
    minute: i64,
    second: i64,
}

/// `YYYYMMDDHHMMSS.mmmmmm±TTTT`, where `TTTT` is minutes ahead of UTC for `+`
/// and behind it for `-`. Every field is validated so a malformed row becomes
/// `-1` instead of a wrong instant, and the offset is subtracted because the
/// stored stamp is local wall-clock time. Sub-second precision is dropped; the
/// callers compare at minute resolution.
pub(crate) fn cim_datetime_to_unix_ms(value: &str) -> Option<i64> {
    let (text, rest) = value.split_once('.')?;
    let stamp = stamp(text)?;
    let offset_minutes = offset_minutes(rest)?;
    let local_seconds = stamp.local_seconds()?;
    Some((local_seconds - offset_minutes * 60) * 1_000)
}

/// Reads the fixed-width date and time fields; a shorter, longer or non-digit
/// half is not a stamp this format allows.
fn stamp(text: &str) -> Option<Stamp> {
    if text.len() != 14 || !text.bytes().all(|byte| byte.is_ascii_digit()) {
        return None;
    }
    let field = |range: std::ops::Range<usize>| text[range].parse::<i64>().ok();
    Some(Stamp {
        year: field(0..4)?,
        month: field(4..6)?,
        day: field(6..8)?,
        hour: field(8..10)?,
        minute: field(10..12)?,
        second: field(12..14)?,
    })
}

/// Validates `mmmmmm±UUUU` and returns the signed offset in minutes: positive
/// for `+`, negative for `-`.
fn offset_minutes(text: &str) -> Option<i64> {
    let (sign, digits) = split_offset(text)?;
    let minutes = digits.parse::<i64>().ok().filter(|value| *value <= 1_440)?;
    Some(if sign == b'+' { minutes } else { -minutes })
}

/// Splits the six fraction digits from the sign and the offset digits behind it.
fn split_offset(text: &str) -> Option<(u8, &str)> {
    let fraction = text.get(..6)?;
    if !fraction.bytes().all(|byte| byte.is_ascii_digit()) {
        return None;
    }
    let sign = *text.as_bytes().get(6)?;
    if sign != b'+' && sign != b'-' {
        return None;
    }
    let digits = text.get(7..)?;
    if digits.is_empty() || !digits.bytes().all(|byte| byte.is_ascii_digit()) {
        return None;
    }
    Some((sign, digits))
}

impl Stamp {
    /// Range-checks the fields and reduces the wall clock to seconds since the
    /// epoch, still shifted by nothing but the stamp's own offset.
    fn local_seconds(&self) -> Option<i64> {
        if self.hour > 23 || self.minute > 59 || self.second > 60 {
            return None;
        }
        if !(1..=12).contains(&self.month)
            || self.day < 1
            || self.day > days_in_month(self.year, self.month)
        {
            return None;
        }
        let days = days_from_civil(self.year, self.month, self.day);
        Some(days * 86_400 + self.hour * 3_600 + self.minute * 60 + self.second)
    }
}

fn days_in_month(year: i64, month: i64) -> i64 {
    match month {
        1 | 3 | 5 | 7 | 8 | 10 | 12 => 31,
        4 | 6 | 9 | 11 => 30,
        _ if year % 4 == 0 && (year % 100 != 0 || year % 400 == 0) => 29,
        _ => 28,
    }
}

/// Days between 1970-01-01 and the given civil date (Howard Hinnant's algorithm).
fn days_from_civil(year: i64, month: i64, day: i64) -> i64 {
    let shifted_year = if month <= 2 { year - 1 } else { year };
    let era = if shifted_year >= 0 {
        shifted_year
    } else {
        shifted_year - 399
    } / 400;
    let year_of_era = shifted_year - era * 400;
    let shifted_month = month + if month > 2 { -3 } else { 9 };
    let day_of_year = (153 * shifted_month + 2) / 5 + day - 1;
    let day_of_era = year_of_era * 365 + year_of_era / 4 - year_of_era / 100 + day_of_year;
    era * 146_097 + day_of_era - 719_468
}

#[cfg(test)]
mod tests;
