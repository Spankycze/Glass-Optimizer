use super::*;

/// Managed strings arrive as UTF-16 units, so every fixture crosses the
/// boundary the same way.
fn wide(value: &str) -> Vec<u16> {
    value.encode_utf16().collect()
}

/// NUL-terminated units, exactly as the capped readers receive them.
fn wide_z(value: &str) -> Vec<u16> {
    value.encode_utf16().chain(std::iter::once(0)).collect()
}

#[test]
fn whitespace_matches_the_net_char_set_not_the_rust_one() {
    for blank in [
        '\u{09}', '\u{0A}', '\u{0B}', '\u{0C}', '\u{0D}', ' ', '\u{85}', '\u{A0}', '\u{1680}',
        '\u{2000}', '\u{200A}', '\u{2028}', '\u{2029}', '\u{202F}', '\u{205F}', '\u{3000}',
    ] {
        assert!(is_cs_whitespace(blank), "{blank:?} is whitespace in .NET");
        assert!(
            is_cs_whitespace_unit(blank as u16),
            "{blank:?} is whitespace as a code unit too"
        );
    }
    // U+001C..U+001F separate fields but are not whitespace, unlike in Rust.
    for separator in 0x1C..=0x1F {
        let unit = char::from_u32(separator).expect("a valid BMP scalar value");
        assert!(
            !is_cs_whitespace(unit),
            "{unit:?} is not whitespace in .NET"
        );
        assert!(!is_cs_whitespace_unit(separator as u16));
    }
    // Zero-width and format characters are not whitespace either.
    for unit in [0x200B, 0x180E, 0xFEFF, 0xD800, 0xDFFF] {
        assert!(
            !is_cs_whitespace_unit(unit),
            "{unit:#06X} is not whitespace"
        );
    }
}

#[test]
fn blank_text_matches_string_is_null_or_whitespace() {
    // `IsNullOrWhiteSpace("")` is true, and `all` over no units agrees.
    assert!(is_cs_whitespace_str(""));
    assert!(is_cs_whitespace_str(" \t\r\n\u{A0}"));
    assert!(!is_cs_whitespace_str("\u{1C}"));
    assert!(units_are_blank(&[]));
    assert!(units_are_blank(&wide(" \u{3000}\u{85}")));
    assert!(!units_are_blank(&wide(" x")));
    assert!(!units_are_blank(&wide("\u{1C}")));
    // A lone surrogate half is not whitespace, matching char.IsWhiteSpace.
    assert!(!units_are_blank(&[0x20, 0xDC00]));
}

#[test]
fn fold_unit_matches_to_upper_invariant_per_code_unit() {
    assert_eq!(fold_unit(u16::from(b'a')), u16::from(b'A'));
    assert_eq!(fold_unit(u16::from(b'A')), u16::from(b'A'));
    assert_eq!(fold_unit(0x00E9), 0x00C9);
    // Long s folds to S and MICRO SIGN folds to GREEK CAPITAL MU.
    assert_eq!(fold_unit(0x017F), 0x0053);
    assert_eq!(fold_unit(0x00B5), 0x039C);
    // .NET leaves these at themselves, which is what keeps them distinct.
    assert_eq!(fold_unit(0x0131), 0x0131);
    assert_eq!(fold_unit(0x212A), 0x212A);
    assert_eq!(fold_unit(0xD800), 0xD800);
}

#[test]
fn letter_or_digit_matches_the_generated_character_class() {
    for unit in [
        u16::from(b'A'),
        u16::from(b'z'),
        u16::from(b'0'),
        0x03A9,
        0x00AA,
        0x0660,
        0x212A,
    ] {
        assert!(
            is_letter_or_digit(unit),
            "{unit:#06X} is a letter or digit in .NET"
        );
    }
    for unit in [
        u16::from(b'-'),
        u16::from(b'_'),
        u16::from(b' '),
        0x002B,
        0x00B2,
        0x0301,
        0x2160,
        0xD800,
        0x001C,
    ] {
        assert!(
            !is_letter_or_digit(unit),
            "{unit:#06X} is not a letter or digit in .NET"
        );
    }
}

#[test]
fn ordinal_comparisons_fold_case_but_not_accents_or_symbols() {
    assert!(ordinal_eq("NVIDIA GeForce RTX", "nvidia geforce rtx"));
    assert!(ordinal_eq("", ""));
    assert!(ordinal_eq("\u{017F}", "s"));
    assert!(!ordinal_eq("ab", "abc"));
    // 'ß' has no single-unit uppercase, so OrdinalIgnoreCase never equals SS.
    assert!(!ordinal_eq("Straße", "STRASSE"));
    // The empirically verified exceptions stay distinct.
    assert!(!ordinal_eq("I", "\u{0131}"));
    assert!(!ordinal_eq("K", "\u{212A}"));
    assert!(!ordinal_eq(".", "\u{3002}"));

    assert!(ordinal_eq_units(&wide("MÜLLER"), &wide("müller")));
    assert!(!ordinal_eq_units(&wide("ab"), &wide("abc")));
    assert!(ordinal_eq_units_str(&wide("MÜLLER"), "müller"));
    assert!(!ordinal_eq_units_str(&wide("MULLER"), "müller"));
    assert!(eq_units_str(&wide("AbC"), "AbC"));
    assert!(eq_units_str(&wide("ä"), "ä"));
    assert!(!eq_units_str(&wide("AbC"), "abc"));
    assert!(!eq_units_str(&wide("ab"), "abc"));
}

#[test]
fn contains_folds_case_in_every_needle_buffer() {
    // An empty needle matches everything, as string.Contains("") does.
    assert!(ordinal_contains_units(&wide("GeForce RTX 4080"), ""));
    assert!(ordinal_contains_units(
        &wide("GeForce RTX 4080"),
        "rtx 4080"
    ));
    assert!(!ordinal_contains_units(
        &wide("GeForce RTX 4080"),
        "rtx 4090"
    ));
    assert!(!ordinal_contains_units(&wide("RTX"), "RTX 4080"));
    assert!(ordinal_contains_units(&wide("RTX"), "rtx"));

    // ASCII needles past the stack buffer take the heap comparison.
    let long_ascii = "a".repeat(70);
    assert!(ordinal_contains_units(&wide(&"A".repeat(70)), &long_ascii));
    assert!(!ordinal_contains_units(&wide(&"A".repeat(69)), &long_ascii));

    // Non-ASCII needles fold unit by unit, short and long alike.
    assert!(ordinal_contains_units(&wide("MÜLLER"), "müller"));
    assert!(!ordinal_contains_units(&wide("MULLER"), "müller"));
    let long_non_ascii = "ü".repeat(70);
    let upper = "Ü".repeat(70);
    assert!(ordinal_contains_units(
        &wide(&format!("prefix{upper}")),
        &long_non_ascii
    ));
    assert!(!ordinal_contains_units(
        &wide(&format!("prefix{}", "Ü".repeat(69))),
        &long_non_ascii
    ));
}

#[test]
fn copying_units_keeps_the_exact_units() {
    assert_eq!(copy_units(&[]), Some(Vec::new()));
    let value = wide("RTX 4080\u{212A}");
    assert_eq!(copy_units(&value).as_deref(), Some(value.as_slice()));
}

#[test]
fn borrowing_units_rejects_an_oversized_length_and_a_bad_pointer() {
    let value = wide("RTX 4080");
    unsafe {
        assert_eq!(
            borrow_utf16_units(value.as_ptr(), value.len() as u32, value.len()),
            Some(value.as_slice())
        );
        assert!(borrow_utf16_units(value.as_ptr(), value.len() as u32, value.len() - 1).is_none());
        assert!(borrow_utf16_units(std::ptr::null(), 4, 8).is_none());
        // An empty slice never reads the pointer, so a null one still yields "".
        assert_eq!(borrow_utf16_units(std::ptr::null(), 0, 8), Some(&[][..]));
        // A byte-offset pointer is not unit aligned and is refused unread.
        let odd = [0u8; 8];
        let misaligned = odd.as_ptr().add(1) as *const u16;
        assert!(borrow_utf16_units(misaligned, 2, 8).is_none());
    }
}

#[test]
fn capped_borrow_stops_at_the_terminator_and_validates_surrogates() {
    let plain = wide_z("MÜLLER");
    let pair = [0xD83D, 0xDE00, 0];
    let lone_high = [0xD800, 0x0041, 0];
    let lone_low = [0xDC00, 0];
    unsafe {
        assert_eq!(
            borrow_utf16_capped(plain.as_ptr(), plain.len()),
            Some(&plain[..plain.len() - 1])
        );
        // The cap ends before the terminator, so nothing is returned.
        assert!(borrow_utf16_capped(plain.as_ptr(), plain.len() - 1).is_none());
        assert_eq!(
            borrow_utf16_capped(pair.as_ptr(), pair.len()),
            Some(&pair[..2])
        );
        assert!(borrow_utf16_capped(lone_high.as_ptr(), lone_high.len()).is_none());
        assert!(borrow_utf16_capped(lone_low.as_ptr(), lone_low.len()).is_none());
        assert!(borrow_utf16_capped(std::ptr::null(), 8).is_none());
    }
}

#[test]
fn adding_seconds_splits_integral_and_fractional_ticks() {
    const SECOND: i64 = 10_000_000;
    assert_eq!(add_seconds_ticks(0, 1.5), SECOND + SECOND / 2);
    assert_eq!(add_seconds_ticks(0, -1.5), -(SECOND + SECOND / 2));
    assert_eq!(add_seconds_ticks(123, 0.25), 123 + SECOND / 4);
    assert_eq!(add_seconds_ticks(123, 0.0), 123);
    // Each part truncates toward zero, so a sub-tick fraction adds nothing.
    assert_eq!(add_seconds_ticks(0, 0.000_000_05), 0);
    assert_eq!(add_seconds_ticks(0, -0.000_000_05), 0);
    // 0.1 is not exact in binary, yet the split keeps the tick it sums to.
    assert_eq!(add_seconds_ticks(0, 0.1), SECOND / 10);
    assert_eq!(
        add_seconds_ticks(638_000_000_000_000_000, 1.0),
        638_000_000_000_000_000 + SECOND
    );
}

#[test]
fn rounding_keeps_net_binary_midpoint_decisions() {
    // 0.05 stores above the decimal midpoint and 0.15 below, yet both land on
    // the same tenth, exactly as Math.Round does for the stored doubles.
    assert_eq!(round_digits(0.05, 1), 0.1);
    assert_eq!(round_digits(0.15, 1), 0.1);
    assert_eq!(round_digits(52.345, 2), 52.34);
    // MidpointRounding.ToEven, not away from zero.
    assert_eq!(round_digits(2.5, 0), 2.0);
    assert_eq!(round_digits(3.5, 0), 4.0);
    assert_eq!(round_digits(-2.5, 0), -2.0);
    assert_eq!(round_digits(1.2345, 2), 1.23);
    // Non-finite values pass through untouched.
    assert!(round_digits(f64::NAN, 2).is_nan());
    assert_eq!(round_digits(f64::INFINITY, 2), f64::INFINITY);
}
