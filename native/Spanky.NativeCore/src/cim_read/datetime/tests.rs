use super::*;

// Local noon on 2024-01-01 is 1704110400 UTC seconds, the anchor several cases
// shift around.
const NOON_2024_01_01: i64 = 1_704_110_400_000;

#[test]
fn a_zero_offset_stamp_is_the_wall_clock_instant() {
    assert_eq!(
        cim_datetime_to_unix_ms("20240101120000.000000+000"),
        Some(NOON_2024_01_01)
    );
    assert_eq!(
        cim_datetime_to_unix_ms("19700101000000.000000+000"),
        Some(0)
    );
    // A local stamp ahead of UTC is earlier in absolute time, and vice versa.
    assert_eq!(
        cim_datetime_to_unix_ms("20240101120000.000000+120"),
        Some(NOON_2024_01_01 - 120 * 60 * 1_000)
    );
    assert_eq!(
        cim_datetime_to_unix_ms("20240101120000.000000-060"),
        Some(NOON_2024_01_01 + 60 * 60 * 1_000)
    );
    // Sub-second digits are dropped rather than rounded.
    assert_eq!(
        cim_datetime_to_unix_ms("20240101120000.999999+000"),
        Some(NOON_2024_01_01)
    );
    // Instants before the epoch stay negative.
    assert_eq!(
        cim_datetime_to_unix_ms("19691231235959.000000+000"),
        Some(-1_000)
    );
}

#[test]
fn the_second_field_accepts_a_leap_second_and_nothing_past_it() {
    assert_eq!(
        cim_datetime_to_unix_ms("20231231235960.000000+000"),
        Some(NOON_2024_01_01 - 12 * 3_600 * 1_000)
    );
    assert_eq!(cim_datetime_to_unix_ms("20231231235961.000000+000"), None);
}

#[test]
fn an_out_of_range_clock_field_is_refused() {
    for stamp in [
        "20240101240000.000000+000",
        "20240101126000.000000+000",
        "20240101120061.000000+000",
    ] {
        assert_eq!(cim_datetime_to_unix_ms(stamp), None, "{stamp}");
    }
}

#[test]
fn the_day_is_checked_against_its_own_month_and_year() {
    // 2024 is a leap year, 2023 is not, and 1900 fails the century rule while
    // 2000 passes it.
    assert!(cim_datetime_to_unix_ms("20240229120000.000000+000").is_some());
    assert_eq!(cim_datetime_to_unix_ms("20230229120000.000000+000"), None);
    assert_eq!(cim_datetime_to_unix_ms("19000229000000.000000+000"), None);
    assert!(cim_datetime_to_unix_ms("20000229000000.000000+000").is_some());
    for stamp in [
        "20240100120000.000000+000",
        "20240431120000.000000+000",
        "20241301120000.000000+000",
        "20240001120000.000000+000",
    ] {
        assert_eq!(cim_datetime_to_unix_ms(stamp), None, "{stamp}");
    }
}

#[test]
fn a_malformed_stamp_half_is_refused() {
    for stamp in [
        "",
        "20240101120000.000000+000 ",
        "2024010112000.000000+000",
        "202401011200000.000000+000",
        "2024O101120000.000000+000",
        "2024-10-1120000.000000+000",
    ] {
        assert_eq!(cim_datetime_to_unix_ms(stamp), None, "{stamp}");
    }
    // Only the first dot separates; the rest of the value stays the offset half.
    assert_eq!(cim_datetime_to_unix_ms("20240101120000"), None);
}

#[test]
fn a_malformed_offset_half_is_refused() {
    for rest in [
        "00000+000",
        "0000000+000",
        "+000",
        "000000*000",
        "0000000000",
        "000000+",
        "000000+00A",
        "000000+1441",
    ] {
        let stamp = format!("20240101120000.{rest}");
        assert_eq!(cim_datetime_to_unix_ms(&stamp), None, "{rest}");
    }
    // The largest accepted offset is a full day.
    assert!(cim_datetime_to_unix_ms("20240101120000.000000+1440").is_some());
}

#[test]
fn the_offset_is_minutes_not_hours() {
    // Twenty hours ahead is still twenty hours of minute offset.
    assert_eq!(
        cim_datetime_to_unix_ms("20240101120000.000000+1200"),
        Some(NOON_2024_01_01 - 1_200 * 60 * 1_000)
    );
}
