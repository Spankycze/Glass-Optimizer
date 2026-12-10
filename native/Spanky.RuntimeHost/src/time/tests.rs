use super::part1::*;
use super::part2::*;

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
