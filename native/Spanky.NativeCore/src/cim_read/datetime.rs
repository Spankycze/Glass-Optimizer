//! CIM DATETIME to Unix milliseconds.

/// `YYYYMMDDHHMMSS.mmmmmm±TTTT`, where `TTTT` is minutes ahead of UTC for `+`
/// and behind it for `-`. Every field is validated so a malformed row becomes
/// `-1` instead of a wrong instant, and the offset is subtracted because the
/// stored stamp is local wall-clock time. Sub-second precision is dropped; the
/// callers compare at minute resolution.
pub(crate) fn cim_datetime_to_unix_ms(value: &str) -> Option<i64> {
    let (stamp, rest) = value.split_once('.')?;
    if stamp.len() != 14 || !stamp.bytes().all(|byte| byte.is_ascii_digit()) {
        return None;
    }
    let digit_count = rest
        .bytes()
        .take_while(|byte| byte.is_ascii_digit())
        .count();
    if digit_count != 6 || digit_count == rest.len() {
        return None;
    }
    let sign = rest.as_bytes()[6];
    if sign != b'+' && sign != b'-' {
        return None;
    }
    let offset_digits = &rest[7..];
    if offset_digits.is_empty() || !offset_digits.bytes().all(|byte| byte.is_ascii_digit()) {
        return None;
    }
    let offset_minutes = match offset_digits.parse::<i64>() {
        Ok(value) if value <= 1_440 => value,
        _ => return None,
    };
    let number = |range: std::ops::Range<usize>| stamp[range].parse::<i64>().ok();
    let (year, month, day) = (number(0..4)?, number(4..6)?, number(6..8)?);
    let (hour, minute, second) = (number(8..10)?, number(10..12)?, number(12..14)?);
    if hour > 23 || minute > 59 || second > 60 {
        return None;
    }
    if !(1..=12).contains(&month) || day < 1 || day > days_in_month(year, month) {
        return None;
    }
    let local_seconds =
        days_from_civil(year, month, day) * 86_400 + hour * 3_600 + minute * 60 + second;
    let offset = if sign == b'+' {
        offset_minutes
    } else {
        -offset_minutes
    };
    Some((local_seconds - offset * 60) * 1_000)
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
