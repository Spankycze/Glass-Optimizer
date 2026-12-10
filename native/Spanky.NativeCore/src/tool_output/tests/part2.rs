use super::*;
use super::part1::*;

#[test]
pub(super) fn a_word_boundary_chooses_the_ntfs_and_the_digit() {
    // `\b` before the name: something has to make the N the start of a word.
    assert_eq!(
        ntfs_trim_notify(&units("XNTFS DisableDeleteNotify = 0")),
        Some(String::new())
    );
    assert_eq!(
        ntfs_trim_notify(&units("-NTFS DisableDeleteNotify = 0")).as_deref(),
        Some("0")
    );
    assert_eq!(
        ntfs_trim_notify(&units("\u{301}NTFS DisableDeleteNotify = 0")),
        Some(String::new()),
        "a combining mark is a word unit, so the N starts no word"
    );
    // `\b` after the digit: a digit glued to a letter is not the capture.
    assert_eq!(
        ntfs_trim_notify(&units("NTFS DisableDeleteNotify = 0x")),
        Some(String::new())
    );
    assert_eq!(
        ntfs_trim_notify(&units("NTFS DisableDeleteNotify = 0.")).as_deref(),
        Some("0")
    );
    assert_eq!(
        ntfs_trim_notify(&units("NTFS DisableDeleteNotify = 12")),
        Some(String::new()),
        "the boundary sits after the run, so `[01]` has nothing to hold"
    );
    assert_eq!(
        ntfs_trim_notify(&units("NTFS DisableDeleteNotify = 2")),
        Some(String::new()),
        "`[01]` is a class of two, not a digit"
    );
}

#[test]
pub(super) fn the_trim_rule_needs_a_gap_after_the_file_system_name() {
    assert_eq!(
        ntfs_trim_notify(&units("NTFSDisableDeleteNotify = 0")),
        Some(String::new())
    );
    assert_eq!(
        ntfs_trim_notify(&units("NTFS\t DisableDeleteNotify  =  0")).as_deref(),
        Some("0")
    );
}

#[test]
pub(super) fn an_unprovable_answer_to_the_trim_rule_is_no_answer() {
    assert_eq!(
        ntfs_trim_notify(&units("NTFS DisableDeleteNotify = \u{660}")),
        None
    );
    assert_eq!(
        ntfs_trim_notify(&units("\u{130}NTFS DisableDeleteNotify = 0")),
        None
    );
    let mut half = units("NTFS DisableDeleteNotify = 0");
    half.push(0xD800);
    assert_eq!(ntfs_trim_notify(&half), None);
}

#[test]
pub(super) fn a_label_and_a_separator_open_the_digit_the_tool_wrote() {
    assert_eq!(
        label_digits(&units("DisableLastAccess = 2"), "disablelastaccess", EQUALS).as_deref(),
        Some("2")
    );
    assert_eq!(
        label_digits(&units("DisableLastAccess: 2"), "disablelastaccess", EQUALS),
        Some(String::new()),
        "the rule names one separator and a space does not stand in for it"
    );
    assert_eq!(
        label_digits(
            &units("DisableLastAccess = 12x"),
            "disablelastaccess",
            EQUALS
        )
        .as_deref(),
        Some("12"),
        "there is no boundary here, so the run is what the group held"
    );
    assert_eq!(
        label_digits(
            &units("= 1\r\nDisableLastAccess = 0"),
            "disablelastaccess",
            EQUALS
        )
        .as_deref(),
        Some("0"),
        "the first label in the text wins, not the first line"
    );
}

#[test]
pub(super) fn a_power_argument_splits_into_the_three_fields_the_caller_wants() {
    let guid = "8a7a0e5c-1a2b-3c4d-5e6f-7a8b9c0d1e2f";
    assert_eq!(
        set_ac_value_args(&units(format!(
            "/setacvalueindex {guid} SUB_DISK DISKIDLE 0"
        )))
        .as_deref(),
        Some("SUB_DISK\tDISKIDLE\t0\n")
    );
    assert_eq!(
        set_ac_value_args(&units("/SETACVALUEINDEX scheme a\tb\t-12 \r\n")).as_deref(),
        Some("a\tb\t-12\n"),
        "the verb is read without case and any run of whitespace separates"
    );
    for text in [
        "/setdcvalueindex a b c 5",
        "/setacvalueindex a b 5",
        "/setacvalueindex a b c 5 x",
        "/setacvalueindex a b c x",
        "/setacvalueindex a b c 5x",
        "/setacvalueindex a b c -",
        "/setacvalueindexabc b c 5",
    ] {
        assert_eq!(
            set_ac_value_args(&units(text)),
            Some(String::new()),
            "{text}"
        );
    }
    assert_eq!(set_ac_value_args(&units("a\u{660}")), None);
}

#[test]
pub(super) fn a_word_boundary_holds_at_the_ends_of_the_text() {
    let one = units("a");
    assert!(is_word_boundary(&one, 0));
    assert!(is_word_boundary(&one, 1));
    assert!(!is_word_boundary(&one, 2));
    let space = units(" ");
    assert!(!is_word_boundary(&space, 0));
    assert!(!is_word_boundary(&space, 1));
}

#[test]
pub(super) fn an_ascii_needle_is_only_matched_by_an_ascii_unit() {
    // The measured half of the ASCII family: the running comparer reads a
    // dotless i, a long s, the Kelvin and the script-l signs as themselves,
    // so the fold that would open a gate is the one these rules refuse.
    for unit in [
        0x0131u16, 0x017F, 0x212A, 0x212F, 0x00DF, 0x00E9, 0xD83D, 0xDE00,
    ] {
        assert_eq!(ascii_fold(unit), None, "folded U+{unit:04X}");
    }
    assert_eq!(ascii_fold(u16::from(b'i')), Some(u16::from(b'I')));
    assert_eq!(ascii_fold(u16::from(b'I')), Some(u16::from(b'I')));
    assert_eq!(ascii_fold(u16::from(b'7')), Some(u16::from(b'7')));
    assert_eq!(ascii_fold(u16::from(b'.')), Some(u16::from(b'.')));
    assert_eq!(ascii_needle(&units("Disc\u{00F3}rd")), None);
    assert_eq!(
        ascii_needle(&units("Discord")),
        Some("DISCORD".encode_utf16().collect::<Vec<u16>>())
    );
    // A literal outside ASCII is a mistake in this file, and the needle it
    // makes matches nothing rather than everything.
    assert!(ascii_word("\u{00F3}").is_empty());
    assert!(!contains_ascii(&units("anything"), &ascii_word("\u{00F3}")));
}

#[test]
pub(super) fn the_windows_a_single_unit_needle_has() {
    let dot = ascii_word(".");
    assert!(matches_ascii_at(&units("a.b"), 1, &dot));
    assert!(!matches_ascii_at(&units("a.b"), 0, &dot));
    assert!(!matches_ascii_at(&units("a"), 1, &dot));
    assert!(!matches_ascii_at(&units("a"), 2, &dot));
    assert!(matches_ascii_at(&units("a"), 1, &[]));
    assert!(contains_ascii(&units("a.b.c"), &dot));
    assert!(!contains_ascii(&units("abc"), &dot));
    assert!(equals_ascii(&units("a"), &ascii_word("A")));
    assert!(!equals_ascii(&units("aa"), &ascii_word("A")));
    assert!(!equals_ascii(&units(""), &[]));
    assert_eq!(
        equals_ascii_literal(&units("GITHUB-ASSET-SHA256"), "github-asset-sha256"),
        Some(true)
    );
    assert_eq!(
        equals_ascii_literal(&units("github-asset-sha256\u{0131}"), "github-asset-sha256"),
        Some(false)
    );
}

#[test]
pub(super) fn only_a_geforce_rtx_card_is_offered_the_driver_helper() {
    assert!(gpu_supports_exostenza(
        &units("NVIDIA"),
        &units("NVIDIA GeForce RTX 4070")
    ));
    assert!(gpu_supports_exostenza(
        &units("nvidia"),
        &units("RTX 3060 Laptop GPU")
    ));
    assert!(gpu_supports_exostenza(&units("NVIDIA"), &units("RTX")));
    // The vendor is an equality, so a name that only begins with it is not
    // the vendor the helper was built for.
    assert!(!gpu_supports_exostenza(
        &units("NVIDIA_Te"),
        &units("RTX 4070")
    ));
    assert!(!gpu_supports_exostenza(&units(""), &units("RTX 4070")));
    assert!(!gpu_supports_exostenza(
        &units("NVIDIA"),
        &units("NVIDIA GeForce GTX 1660")
    ));
    assert!(!gpu_supports_exostenza(
        &units("AMD"),
        &units("Radeon RX 7800 XT")
    ));
    assert!(!gpu_supports_exostenza(
        &units("Intel"),
        &units("Arc A770 Graphics")
    ));
    // An accented or non-ASCII name is answered, not declined: neither
    // engine reads it as the three ASCII units of the model token.
    assert!(!gpu_supports_exostenza(
        &units("NVIDIA"),
        &units("\u{017f}TX")
    ));
    assert!(!gpu_supports_exostenza(&units("NVIDIA"), &units("")));
    assert!(gpu_supports_exostenza(
        &units("NVIDIA"),
        &units("NVIDIA GeForce RTX 5090 – Founders Édition")
    ));
}
