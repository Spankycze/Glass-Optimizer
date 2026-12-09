use super::*;

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub(super) struct SystemTime {
    pub(super) year: u16,
    pub(super) month: u16,
    pub(super) day: u16,
    pub(super) hour: u16,
    pub(super) minute: u16,
    pub(super) second: u16,
    pub(super) milliseconds: u16,
}

pub(super) fn ole_date_to_utc(days: f64) -> Option<DotNetDateTime> {
    if !days.is_finite() || days <= 1.0 {
        return None;
    }
    let whole_days = days.floor() as i64;
    let unix_days = whole_days.checked_add(25_569)?;
    let (year, month, day) = civil_from_days(unix_days);
    let fraction = (days - whole_days as f64) * 86_400.0;
    let seconds = fraction.floor() as u32;
    let local = SystemTime {
        year: year as u16,
        month: month as u16,
        day: day as u16,
        hour: (seconds / 3600) as u16,
        minute: (seconds / 60 % 60) as u16,
        second: (seconds % 60) as u16,
        milliseconds: ((fraction - seconds as f64) * 1000.0).round() as u16,
    };
    let mut utc = SystemTime::default();
    let ok = unsafe { TzSpecificLocalTimeToSystemTime(&local, &mut utc) };
    if ok == 0 {
        return None;
    }
    let days = days_from_civil(
        i32::from(utc.year),
        u32::from(utc.month),
        u32::from(utc.day),
    );
    let ticks = days
        .checked_mul(864_000_000_000)?
        .checked_add(i64::from(utc.hour) * 3_600_000_000_000)?
        .checked_add(i64::from(utc.minute) * 60_000_000_000)?
        .checked_add(i64::from(utc.second) * 10_000_000)?
        .checked_add(i64::from(utc.milliseconds) * 10_000)?;
    DotNetDateTime::from_ticks(ticks)
}

pub(super) fn days_from_civil(mut year: i32, month: u32, day: u32) -> i64 {
    year -= i32::from(month <= 2);
    let era = if year >= 0 { year } else { year - 399 } / 400;
    let yoe = year - era * 400;
    let mp = i64::from(month) + if month > 2 { -3 } else { 9 };
    let doy = (153 * mp + 2) / 5 + i64::from(day) - 1;
    let doe = yoe as i64 * 365 + yoe as i64 / 4 - yoe as i64 / 100 + doy;
    era as i64 * 146_097 + doe - 719_468
}

pub(super) fn civil_from_days(days: i64) -> (i32, u32, u32) {
    let days = days + 719_468;
    let era = if days >= 0 { days } else { days - 146_096 } / 146_097;
    let doe = days - era * 146_097;
    let yoe = (doe - doe / 1460 + doe / 36_524 - doe / 146_096) / 365;
    let mut year = yoe + era * 400;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let day = doy - (153 * mp + 2) / 5 + 1;
    let month = mp + if mp < 10 { 3 } else { -9 };
    year += i64::from(month <= 2);
    (year as i32, month as u32, day as u32)
}

pub(super) fn same_last_run(left: Option<DotNetDateTime>, right: Option<DotNetDateTime>) -> bool {
    match (left, right) {
        (Some(left), Some(right)) => left.ticks() == right.ticks(),
        (None, None) => true,
        _ => false,
    }
}

#[link(name = "kernel32")]
unsafe extern "system" {
    fn TzSpecificLocalTimeToSystemTime(local: *const SystemTime, universal: *mut SystemTime)
        -> i32;
}
