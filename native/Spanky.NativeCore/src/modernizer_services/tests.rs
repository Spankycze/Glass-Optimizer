use super::*;

fn units(text: &str) -> Vec<u16> {
    text.encode_utf16().collect()
}

#[test]
fn ascii_case_folding_only_touches_letters() {
    assert_eq!(ascii_lower(u16::from(b'A')), u16::from(b'a'));
    assert_eq!(ascii_lower(u16::from(b'z')), u16::from(b'z'));
    assert_eq!(ascii_lower(u16::from(b'@')), u16::from(b'@'));
    assert_eq!(ascii_lower(0x00C4), 0x00C4);
}

#[test]
fn name_comparisons_fold_ascii_and_ignore_the_rest() {
    assert!(equals_ignore_ascii(&units("lltdio"), b"lltdio"));
    assert!(equals_ignore_ascii(&units("LLTDIO"), b"lltdio"));
    // A different length is a different name.
    assert!(!equals_ignore_ascii(&units("lltdio2"), b"lltdio"));
    assert!(!equals_ignore_ascii(&units(""), b"lltdio"));

    assert!(starts_with_ignore_ascii(
        &units("GoogleUpdaterService64"),
        b"googleupdaterservice"
    ));
    assert!(!starts_with_ignore_ascii(
        &units("Google"),
        b"googleupdaterservice"
    ));
}

#[test]
fn both_updater_prefixes_count_as_vendor_services() {
    assert!(is_vendor_prefix(&units("GoogleUpdaterService140.0")));
    assert!(is_vendor_prefix(&units("googleupdaterinternalservice")));
    assert!(!is_vendor_prefix(&units("GoogleUpdate")));
    assert!(!is_vendor_prefix(&units("lltdio")));
}

#[test]
fn only_the_four_named_services_are_tracked() {
    assert_eq!(tracked_service(&units("lltdio")), Some(Tracked::Lltdio));
    assert_eq!(
        tracked_service(&units("ArmouryCrateDownloadTool")),
        Some(Tracked::Armoury)
    );
    assert_eq!(tracked_service(&units("ASUS")), Some(Tracked::Asus));
    assert_eq!(
        tracked_service(&units("AsusROGLSLService")),
        Some(Tracked::AsusRog)
    );
    assert_eq!(tracked_service(&units("asus2")), None);
    assert_eq!(tracked_service(&units("")), None);
}

#[test]
fn the_row_reports_five_columns() {
    let empty = tally_row(&ModernizerTally::default());
    assert_eq!(empty, "0\t0\t0\t0\t0\n");
    assert_eq!(empty.split('\t').count(), 5);

    let tally = ModernizerTally {
        services: 12,
        vendor_present: 3,
        vendor_tuned: 1,
        lltdio: (true, Some(3)),
        armoury: (true, Some(4)),
        asus: (false, None),
        asus_rog: (false, None),
    };
    assert_eq!(tally_row(&tally), "1\t1\t1\t3\t1\n");
}

#[test]
fn an_armoury_service_that_is_not_on_demand_reports_zero() {
    let tally = ModernizerTally {
        armoury: (true, Some(3)),
        ..ModernizerTally::default()
    };
    assert_eq!(tally_row(&tally), "0\t1\t0\t0\t0\n");
}

#[test]
fn the_asus_services_fold_into_the_vendor_counters() {
    let mut tally = ModernizerTally {
        vendor_present: 2,
        vendor_tuned: 1,
        asus: (true, Some(3)),
        asus_rog: (true, Some(2)),
        ..ModernizerTally::default()
    };
    tally.fold_asus();
    assert_eq!(tally.vendor_present, 4);
    // Only the service that is actually disabled counts as tuned.
    assert_eq!(tally.vendor_tuned, 2);

    // An absent ASUS service adds nothing.
    let mut tally = ModernizerTally::default();
    tally.fold_asus();
    assert_eq!((tally.vendor_present, tally.vendor_tuned), (0, 0));
}

#[test]
fn the_key_enumeration_reports_names_and_then_the_end() {
    let root = open_root().expect("services key");
    let mut buffer = [0u16; NAME_UNITS];

    let first = next_service_name(root, 0, &mut buffer).expect("first name");
    let first = first.expect("a service exists");
    assert!(!first.is_empty());
    // Names are ASCII, which is what the row's case folding relies on.
    assert!(first.iter().all(|unit| *unit <= 0x7f));

    // Past the last key the enumeration answers the end, not a refusal.
    let mut buffer = [0u16; NAME_UNITS];
    assert_eq!(next_service_name(root, u32::MAX, &mut buffer), Some(None));

    let _ = unsafe { RegCloseKey(root) };
}

#[test]
fn the_state_row_has_five_columns() {
    let text = state_text().expect("state row");
    assert_eq!(text.split('\t').count(), 5, "{text}");
    assert!(text.ends_with('\n'), "{text}");
    for cell in text.trim_end().split('\t') {
        assert!(cell.parse::<u32>().is_ok(), "{cell}");
    }
}
