use super::part1::*;
use super::part2::*;

use super::*;

fn units(text: &str) -> Vec<String> {
    text.split(' ').map(str::to_owned).collect()
}

#[test]
fn every_setting_guid_parses_and_labels_are_unique() {
    let mut labels: Vec<&str> = SETTINGS.iter().map(|setting| setting.label).collect();
    let unique = labels.len();
    labels.sort_unstable();
    labels.dedup();
    assert_eq!(labels.len(), unique, "guard štítky se opakují");
    assert_eq!(SETTINGS.len(), 19);
    // Čtyři chráněné `Never` časovače musí zůstat před náběhovou dobou:
    // smyčka se při prvním odmítnutí zastaví a nesmí se stát, že by selhání
    // novější položky zabránilo zápisu požadovaného stavu.
    let order: Vec<&str> = SETTINGS.iter().map(|setting| setting.label).collect();
    let last_never = order
        .iter()
        .rposition(|label| matches!(*label, "disk" | "display" | "sleep" | "hibernate"))
        .expect("časovače Never jsou v tabulce");
    let first_ramp = order
        .iter()
        .position(|label| *label == "perf-inc-time")
        .expect("náběhová doba je v tabulce");
    assert!(
        last_never < first_ramp,
        "náběhová doba předchází chráněné časovače: {order:?}"
    );
    for setting in SETTINGS {
        assert!(
            PowerGuid::parse(setting.subgroup).is_ok(),
            "{}",
            setting.label
        );
        assert!(PowerGuid::parse(setting.guid).is_ok(), "{}", setting.label);
    }
}

#[test]
fn a_broken_table_entry_names_the_guid_it_could_not_read() {
    let broken_guid = Setting {
        subgroup: CPU_SUBGROUP,
        guid: "not-a-guid",
        label: "probe",
        source: Source::Fixed(5),
    };
    assert_eq!(
        decode_setting(&broken_guid).err(),
        Some("invalid-setting-guid")
    );
    let broken_subgroup = Setting {
        subgroup: "nope",
        guid: SETTINGS[0].guid,
        label: "probe",
        source: Source::Fixed(5),
    };
    assert_eq!(
        decode_setting(&broken_subgroup).err(),
        Some("invalid-subgroup-guid")
    );
    // A good entry reports the pair the run then writes.
    let (subgroup, guid) = decode_setting(&SETTINGS[0]).expect("tabulka je platná");
    assert_eq!(subgroup, PowerGuid::parse(SETTINGS[0].subgroup).unwrap());
    assert_eq!(guid, PowerGuid::parse(SETTINGS[0].guid).unwrap());
}

#[test]
fn the_wait_before_a_retry_is_skipped_after_the_last_attempt() {
    let cancellation = CancellationToken::new();
    // No successor means no sleep, even on a live token.
    assert!(retry_allowed(&cancellation, ACTIVATION_ATTEMPTS));
    // A cancelled token wakes the wait at once instead of paying the delay.
    let cancelled = CancellationToken::new();
    cancelled.cancel();
    assert!(!retry_allowed(&cancelled, 1));
}

#[test]
fn the_request_is_the_six_values_the_task_carries() {
    let scheme = "0edf4e96-2df5-46e6-843d-aca5b93e0861";
    let request =
        parse(&units(&format!("{FLAG} {scheme} 20 10 85 10 20"))).expect("platný požadavek");
    assert_eq!(request.epp, 20);
    assert_eq!(request.core_min, 10);
    assert_eq!(request.perf_check, 20);
    assert_eq!(request.desired(Source::Fixed(5)), 5);

    // Missing, extra, signed, non-decimal or malformed values are refused.
    assert!(parse(&units(&format!("{FLAG} {scheme} 20 10 85 10"))).is_none());
    assert!(parse(&units(&format!("{FLAG} {scheme} 20 10 85 10 20 30"))).is_none());
    assert!(parse(&units(&format!("{FLAG} {scheme} +20 10 85 10 20"))).is_none());
    assert!(parse(&units(&format!("{FLAG} {scheme} 101 10 85 10 20"))).is_none());
    assert!(parse(&units(&format!("{FLAG} {scheme} 20 101 85 10 20"))).is_none());
    assert!(parse(&units(&format!("{FLAG} {scheme} 20 10 101 10 20"))).is_none());
    assert!(parse(&units(&format!("{FLAG} {scheme} 20 10 85 101 20"))).is_none());
    // The interval is milliseconds, not a percentage, so 100 is legal there.
    assert_eq!(
        parse(&units(&format!("{FLAG} {scheme} 20 10 85 10 100")))
            .expect("interval nad 100 ms je platný")
            .perf_check,
        100
    );
    assert!(parse(&units(&format!("{FLAG} {scheme} 20 10 85 10 x"))).is_none());
    assert!(parse(&units(&format!(
        "{FLAG} 0edf4e96-2df5-46e6-843d-aca5b93e08"
    )))
    .is_none());
    assert!(parse(&units(&format!("--other {FLAG} x"))).is_none());
    assert!(parse(&units(FLAG)).is_none());
}
