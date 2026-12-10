use super::*;
use super::part1::*;

#[test]
pub(super) fn parameters_beyond_the_contract_must_be_decimal() {
    // The CMD guard passed hexadecimal duplicates of every value; the native
    // contract states each value once, so hex letters are no longer ours.
    assert_eq!(
        owned(&format!("{FLAG} {GUID} 16 5 10 8 20")),
        Some(Some(GUID.to_lowercase()))
    );
    assert_eq!(owned(&format!("{FLAG} {GUID} 1f 5 10 8 20")), Some(None));
    assert_eq!(owned(&format!("{FLAG} {GUID} 16 5 10 8 -20")), Some(None));
    assert_eq!(owned(&format!("{FLAG} {GUID} 16 5 10 8 \"\"")), Some(None));
}

#[test]
pub(super) fn a_guid_shape_that_is_not_a_guid_is_not_ours() {
    assert_eq!(
        owned(&format!("{FLAG} not-a-guid 16 5 10 8 20")),
        Some(None)
    );
    assert_eq!(owned(&format!("{FLAG} {GUID}x 16 5 10 8 20")), Some(None));
}

#[test]
pub(super) fn a_host_path_or_flag_outside_ascii_declines_instead_of_answering() {
    assert_eq!(
        owned_exec_guid(
            &units("C:\\ProgramData\u{a0}\\RuntimeHost.exe"),
            &units("C:\\ProgramData\u{a0}\\RuntimeHost.exe"),
            &units(&guard_arguments(" ")),
            &units(FLAG)
        ),
        None
    );
    assert_eq!(
        owned_exec_guid(
            &units(HOST),
            &units(HOST),
            &units(&guard_arguments(" ")),
            &units("--guard\u{a0}")
        ),
        None
    );
}

#[test]
pub(super) fn success_needs_a_complete_record_and_the_expected_guid() {
    let line = format!("[24.11.2026 07:00:00] OK guid={GUID} repaired=2 attempt=1");
    assert!(status_line_is_successful(
        &units(&line),
        &units(GUID.to_uppercase().as_str()),
        true
    ));
    assert!(!status_line_is_successful(
        &units(&line),
        &units(GUID),
        false
    ));
    assert!(!status_line_is_successful(
        &units(&line),
        &units("00000000-0000-0000-0000-000000000000"),
        true
    ));
}

#[test]
pub(super) fn a_partial_or_retailored_line_is_not_success() {
    let ok = format!("[x] OK guid={GUID} repaired=2 attempt=1");
    assert!(status_line_is_successful(&units(&ok), &units(GUID), true));
    for tail in [
        " repaired=2 attempt=1 ",
        " repaired=01234567890 attempt=1",
        " repaired=2 attempt=4",
        " repaired=2 attempt=0",
        " repaired= attempt=1",
        " repaired=2 attempts=1",
    ] {
        let line = format!("[x] OK guid={GUID}{tail}");
        assert!(
            !status_line_is_successful(&units(&line), &units(GUID), true),
            "tail {tail:?}"
        );
    }
}

#[test]
pub(super) fn the_stamp_window_is_one_hundred_units_and_stops_at_the_bracket() {
    let stamp = "a".repeat(100);
    let line = format!("[{stamp}] OK guid={GUID} repaired=1 attempt=3");
    assert!(status_line_is_successful(&units(&line), &units(GUID), true));
    let line = format!("[{}a] OK guid={GUID} repaired=1 attempt=3", "a".repeat(100));
    assert!(!status_line_is_successful(
        &units(&line),
        &units(GUID),
        true
    ));
    let line = format!("[a\nb] OK guid={GUID} repaired=1 attempt=3");
    assert!(!status_line_is_successful(
        &units(&line),
        &units(GUID),
        true
    ));
}

#[test]
pub(super) fn a_blank_line_or_a_non_canonical_expectation_answers_no() {
    assert!(!status_line_is_successful(
        &units("\u{a0}"),
        &units(GUID),
        true
    ));
    assert!(!status_line_is_successful(
        &units("x"),
        &units("{12345678-1234-5678-1234-567812345678}"),
        true
    ));
}

#[test]
pub(super) fn the_bcd_read_back_finds_the_setting_only_as_a_line_head() {
    let text = "Some Latin text\r\n    disabledynamictick   Yes\r\nother\r\n";
    assert_eq!(
        setting_line_present(&units(text), &units("DisabledynamicTick")),
        Some(true)
    );
    let text = "identifier {current}\r\nother\r\n";
    assert_eq!(
        setting_line_present(&units(text), &units("current")),
        Some(false)
    );
    // A value-less line still ends in spacing, so the rule reads it as
    // present; the managed regex has no stricter requirement.
    let text = "description  x\r\n";
    assert_eq!(
        setting_line_present(&units(text), &units("description")),
        Some(true)
    );
    let text = "description\r\n";
    assert_eq!(
        setting_line_present(&units(text), &units("description")),
        Some(true)
    );
    let text = "description";
    assert_eq!(
        setting_line_present(&units(text), &units("description")),
        Some(false)
    );
}

#[test]
pub(super) fn the_bcd_spacing_is_the_one_set_trim_and_regex_share() {
    // Measured unit by unit over the basic plane: `\s` is
    // `[\f\n\r\t\v\x85\p{Z}]`, so U+205F (Zs), U+2028 (Zl) and U+2029 (Zp)
    // all space the name off, exactly as `char.IsWhiteSpace` does.
    for sep in ['\u{205f}', '\u{2028}', '\u{2029}', '\u{a0}', '\u{1680}'] {
        let text = format!("\u{3000}useplatformclock{sep}\r\nYes");
        assert_eq!(
            setting_line_present(&units(&text), &units("useplatformclock")),
            Some(true),
            "separator {:X}",
            sep as u32
        );
    }
    let text = "\u{3000}useplatformclock\u{200b}\r\nYes";
    assert_eq!(
        setting_line_present(&units(text), &units("useplatformclock")),
        Some(false)
    );
}

#[test]
pub(super) fn a_non_ascii_setting_name_declines() {
    assert_eq!(
        setting_line_present(&units("x\r\n"), &units("p\u{159}\u{00ed}kaz")),
        None
    );
}

#[test]
pub(super) fn an_empty_setting_name_is_not_an_answer() {
    assert_eq!(setting_line_present(&units("  x\r\n"), &[]), None);
}

#[test]
pub(super) fn status_line_steps_refuse_their_own_bad_shapes() {
    // Expected GUID: a blank line and an all-zero GUID are no answer.
    assert_eq!(
        expected_status_guid(
            &units("   "),
            &units("11111111-1111-1111-1111-111111111111")
        ),
        None
    );
    assert_eq!(
        expected_status_guid(
            &units("[x]"),
            &units("00000000-0000-0000-0000-000000000000")
        ),
        None
    );
    assert!(expected_status_guid(
        &units("[x]"),
        &units("11111111-1111-1111-1111-111111111111")
    )
    .is_some());

    // The stamp bracket accepts up to 100 units and needs a closing bracket.
    assert_eq!(bracket_end(&units("[stamp]")), Some(7));
    assert_eq!(bracket_end(&units("stamp]")), None);
    assert_eq!(
        bracket_end(&units(
            "[stam
p]"
        )),
        None
    );
    let mut long = vec![BRACKET_OPEN as u8 as u16];
    long.extend(std::iter::repeat_n(0x41u16, 101));
    long.push(BRACKET_CLOSE);
    assert_eq!(bracket_end(&long), None);

    // Repaired digits must exist and stay within ten.
    assert_eq!(repaired_count_end(&units(" repaired=12x"), 0), Some(12));
    assert_eq!(repaired_count_end(&units(" repaired=x"), 0), None);
    assert_eq!(repaired_count_end(&units(" repaired=12345678901"), 0), None);

    // The attempt suffix is one digit 1..=3 and nothing after it.
    assert!(attempt_suffix_matches(&units(" attempt=1"), 0));
    assert!(attempt_suffix_matches(&units(" attempt=3"), 0));
    assert!(!attempt_suffix_matches(&units(" attempt=0"), 0));
    assert!(!attempt_suffix_matches(&units(" attempt=4"), 0));
    assert!(!attempt_suffix_matches(&units(" attempt=1x"), 0));
    assert!(!attempt_suffix_matches(&units(" attempt="), 0));
}
