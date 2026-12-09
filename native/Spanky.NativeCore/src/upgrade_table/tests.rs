use super::*;

/// Managed text arrives as UTF-16 units, so every fixture crosses the boundary
/// the same way a .NET string does.
fn units(value: &str) -> Vec<u16> {
    value.encode_utf16().collect()
}

#[test]
fn the_whitespace_table_is_exactly_the_net_char_set() {
    // The table is measured from `char.IsWhiteSpace`, so an exhaustive scan of
    // the BMP is the only check that keeps it honest against the runtime.
    let measured: Vec<u16> = (0..=u16::MAX).filter(|unit| is_space(*unit)).collect();
    assert_eq!(measured, WHITESPACE.to_vec());
    assert_eq!(WHITESPACE.len(), 25);
    // The units the doc comment calls out: zero-width space stays out, U+0085
    // and U+00A0 stay in.
    assert!(!is_space(0x200B), "U+200B is a format unit, not a space");
    assert!(is_space(0x0085) && is_space(0x00A0));
    // Field separators are not whitespace here, unlike in Rust.
    assert!((0x001C..=0x001F).all(|unit| !is_space(unit)));
}

#[test]
fn trimming_drops_the_net_whitespace_units_and_keeps_the_rest() {
    // The ideographic space, the next-line unit and the no-break space are all
    // padding the managed `Trim` removes.
    assert_eq!(
        trim(&units("\u{3000}\u{00A0}\u{0085}winget\u{2028}\u{0020}")),
        units("winget").as_slice()
    );
    // Interior whitespace is data, not padding.
    assert_eq!(
        trim(&units(" winget\tupgrade ")),
        units("winget\tupgrade").as_slice()
    );
    // A zero-width space is not whitespace, so it holds the edges in place.
    assert_eq!(
        trim(&units("\u{200B} winget \u{200B}")),
        units("\u{200B} winget \u{200B}").as_slice()
    );
    assert_eq!(trim(&units("x")), units("x").as_slice());
}

#[test]
fn trimming_answers_an_empty_slice_for_text_that_is_all_padding() {
    assert_eq!(trim(&[]), &[][..]);
    assert_eq!(trim(&units(" \u{00A0}\u{2028}\t\r\n")), &[][..]);
    // All-space text is answered empty rather than as the whole run, which is
    // what makes it indistinguishable from no text at all.
    let padding = units("   ");
    assert_eq!(trim(&padding), &[][..]);
}

#[test]
fn trimming_returns_a_window_of_the_input_and_copies_nothing() {
    let padded = units("  winget upgrade  ");
    let trimmed = trim(&padded);
    assert_eq!(
        trimmed.as_ptr(),
        padded[2..padded.len() - 2].as_ptr(),
        "the trimmed slice has to point into the caller's units"
    );
    assert_eq!(trimmed, units("winget upgrade").as_slice());
}

#[test]
fn the_ascii_page_folds_by_arithmetic_and_leaves_the_rest_alone() {
    for lower in b'a'..=b'z' {
        assert_eq!(
            fold_unit(u16::from(lower)),
            u16::from(lower) - 0x20,
            "{} folds up by 0x20",
            char::from(lower)
        );
    }
    // Both edges of the lowercase span, and the units around them, have no ASCII
    // case at all.
    for unit in [
        0x0000, 0x0020, 0x0040, 0x0041, 0x005F, 0x0060, 0x007B, 0x007F,
    ] {
        assert_eq!(fold_unit(unit), unit, "{unit:#06X} keeps its value");
    }
    assert_eq!(fold_unit(u16::from(b'Z')), u16::from(b'Z'));
}

#[test]
fn a_surrogate_half_keeps_its_value() {
    // The scalar behind a pair has a case mapping, the half does not, and .NET
    // folds one unit at a time.
    for unit in [0xD800, 0xDAFF, 0xDC00, 0xDFFF] {
        assert_eq!(fold_unit(unit), unit, "{unit:#06X} keeps its value");
    }
}

#[test]
fn a_unit_with_a_single_upper_case_maps_to_it() {
    // Czech letters are what a Czech machine search actually folds.
    assert_eq!(fold_unit(0x017E), 0x017D, "z caron to Z caron");
    assert_eq!(fold_unit(0x011B), 0x011A, "e caron to E caron");
    assert_eq!(fold_unit(0x016F), 0x016E, "u ring to U ring");
    assert_eq!(fold_unit(0x010D), 0x010C, "c caron to C caron");
    assert_eq!(fold_unit(0x00E9), 0x00C9);
    // The compatibility mappings `char` carries are the managed ones too.
    assert_eq!(fold_unit(0x00B5), 0x039C, "micro sign to Greek capital mu");
    assert_eq!(fold_unit(0x0131), 0x0049, "dotless i to I");
    assert_eq!(fold_unit(0x017F), 0x0053, "long s to S");
    // A unit that is already upper case, and the one scalar whose upper case is
    // itself, stay put.
    assert_eq!(fold_unit(0x017D), 0x017D);
    assert_eq!(fold_unit(0x0130), 0x0130);
}

#[test]
fn a_unit_whose_upper_case_is_a_sequence_keeps_its_value() {
    // The expansion cannot make a needle appear, which is why the fold answers
    // the unit itself instead of the first character of the expansion.
    for unit in [0x00DF, 0xFB01, 0xFB03] {
        assert_eq!(fold_unit(unit), unit, "{unit:#06X} expands");
    }
}

#[test]
fn an_expanding_unit_never_folds_into_a_pair() {
    let have: Vec<u16> = units("stra\u{00DF}e")
        .iter()
        .map(|u| fold_unit(*u))
        .collect();
    let want: Vec<u16> = units("STRASSE").iter().map(|u| fold_unit(*u)).collect();
    assert_ne!(have, want);
    assert_eq!(have, units("STRA\u{00DF}E").as_slice());
}

#[test]
fn folding_is_idempotent_over_every_unit() {
    // The guards fold both sides and then compare, so a second fold has to
    // answer the same units as the first one.
    for unit in 0..=u16::MAX {
        assert_eq!(fold_unit(fold_unit(unit)), fold_unit(unit), "{unit:#06X}");
    }
}

#[test]
fn trimming_then_folding_answers_the_managed_guard_comparison() {
    // The shape `privileged_gate` and `safety_tiers` ask for: trim both sides,
    // then fold unit by unit, so the padding a task command carries cannot
    // change an ordinal-ignore-case verdict.
    let padded = units("  ZAK\u{00C1}ZAT ODEM\u{010C}EN\u{00CD}  ");
    let folded: Vec<u16> = trim(&padded).iter().map(|u| fold_unit(*u)).collect();
    let want: Vec<u16> = units("zak\u{00E1}zat odem\u{010D}en\u{00ED}")
        .iter()
        .map(|u| fold_unit(*u))
        .collect();
    assert_eq!(folded, want);
    // Padding alone is no command at all.
    assert_eq!(trim(&units("\u{00A0}\t")), &[][..]);
}
