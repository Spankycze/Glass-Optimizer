use super::cim_datetime_to_unix_ms;

/// 2024-03-01T09:20:30Z, the instant the local stamps below denote.
const MARCH_FIRST_UTC_MS: i64 = 1_709_284_830_000;

#[test]
fn epoch_stamp_is_zero() {
    assert_eq!(
        cim_datetime_to_unix_ms("19700101000000.000000+000"),
        Some(0)
    );
}

#[test]
fn positive_offset_is_subtracted() {
    assert_eq!(
        cim_datetime_to_unix_ms("20240301102030.000000+060"),
        Some(MARCH_FIRST_UTC_MS)
    );
}

#[test]
fn negative_offset_is_added() {
    assert_eq!(
        cim_datetime_to_unix_ms("20240301072030.000000-120"),
        Some(MARCH_FIRST_UTC_MS)
    );
}

#[test]
fn sub_second_digits_are_dropped() {
    assert_eq!(
        cim_datetime_to_unix_ms("20240301102030.999999+060"),
        Some(MARCH_FIRST_UTC_MS)
    );
}

#[test]
fn leap_day_is_accepted_and_non_leap_day_rejected() {
    assert_eq!(
        cim_datetime_to_unix_ms("20240229102030.000000+060"),
        Some(1_709_284_830_000 - 86_400_000)
    );
    assert_eq!(cim_datetime_to_unix_ms("20230229102030.000000+060"), None);
}

#[test]
fn malformed_stamps_are_rejected() {
    for value in [
        "",
        "20240301102030",
        "20240301102030.000000",
        "20240301102030.000000+",
        "20240301102030.000000+60x",
        "20240301102030.000000+1441",
        "20241301102030.000000+060",
        "20240301102030.000000*060",
        "20240301242030.000000+060",
        "20240301102061.000000+060",
    ] {
        assert_eq!(cim_datetime_to_unix_ms(value), None, "{value}");
    }
}
