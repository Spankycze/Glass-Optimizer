use super::*;

fn units_of(text: &str) -> Vec<u16> {
    text.encode_utf16().collect()
}

/// The table lookup `fold_unit` skips for ASCII; both arms must agree.
fn fold_via_table(unit: u16) -> u16 {
    crate::net_tables::fold_of(unit).unwrap_or(unit)
}

#[test]
fn the_ascii_fast_path_agrees_with_the_generated_table() {
    for unit in 0u16..=0x7F {
        assert_eq!(fold_unit(unit), fold_via_table(unit), "U+{unit:04X}");
    }
    for unit in 0x80u16..=0xFFFF {
        assert_eq!(fold_unit(unit), fold_via_table(unit), "U+{unit:04X}");
    }
    // The quirks the module documents: 'ı' stays distinct from 'I', 'ſ' folds
    // to 'S', and the script small e is not 'E'.
    assert_ne!(fold_unit(0x0131), u16::from(b'I'));
    assert_eq!(fold_unit(0x017F), u16::from(b'S'));
    assert_ne!(fold_unit(0x212F), u16::from(b'E'));
    assert_eq!(fold_unit(0x00E4), 0x00C4);
}

#[test]
fn the_contains_scan_folds_both_sides_in_every_arm() {
    // An empty needle is contained in anything, a longer one in nothing.
    assert!(ordinal_contains_units(&[], ""));
    assert!(ordinal_contains_units(&units_of("anything"), ""));
    assert!(!ordinal_contains_units(&units_of("ab"), "abc"));
    // ASCII, needle inside the stack buffer.
    assert!(ordinal_contains_units(
        &units_of("Intel(R) Ethernet Connection"),
        "ether"
    ));
    assert!(!ordinal_contains_units(&units_of("Intel"), "AMD"));
    // ASCII, needle past the stack buffer (80 units).
    let long_needle = "Q".repeat(80);
    let long_value = format!("pre-{}-post", "q".repeat(80));
    assert!(ordinal_contains_units(&units_of(&long_value), &long_needle));
    let near_value = format!("pre-{}-post", "q".repeat(79));
    assert!(!ordinal_contains_units(
        &units_of(&near_value),
        &long_needle
    ));
    // Non-ASCII, both the stack arm and the heap arm.
    assert!(ordinal_contains_units(&units_of("Ärger"), "ärg"));
    assert!(!ordinal_contains_units(&units_of("Ärger"), "arg"));
    let long_folded = "ä".repeat(70);
    let long_text = format!("x{}x", "Ä".repeat(70));
    assert!(ordinal_contains_units(&units_of(&long_text), &long_folded));
    assert!(!ordinal_contains_units(
        &units_of(&format!("x{}xy", "Ä".repeat(69))),
        &long_folded
    ));
}

#[test]
fn a_copied_run_keeps_its_units_and_its_empty_shape() {
    let value = units_of("Spanky \u{212A}elvin");
    assert_eq!(copy_units(&value).as_deref(), Some(value.as_slice()));
    assert_eq!(copy_units(&[]), Some(Vec::new()));
}

#[test]
fn a_borrow_never_reaches_past_its_cap_or_outside_the_buffer() {
    let value = units_of("Spanky");
    // SAFETY: the pointers below come from live locals that outlive the calls;
    // the null and misaligned cases are meant to be refused unread.
    unsafe {
        assert_eq!(borrow_utf16_units(value.as_ptr(), 6, 6), Some(&value[..]));
        assert_eq!(borrow_utf16_units(value.as_ptr(), 7, 6), None);
        assert_eq!(
            borrow_utf16_units(std::ptr::null(), 0, 16),
            Some(&[] as &[u16])
        );
        assert_eq!(borrow_utf16_units(std::ptr::null(), 3, 16), None);
        let misaligned = (value.as_ptr() as *const u8).add(1) as *const u16;
        assert_eq!(borrow_utf16_units(misaligned, 1, 16), None);
    }
}

#[test]
fn a_capped_read_refuses_a_broken_terminator_and_its_limits() {
    // A well-formed pair is what the boundary hands over most of the time.
    let paired = [0x0041u16, 0x00E4, 0xD83D, 0xDE00, 0];
    let unterminated = [0x0041u16, 0x0042];
    let lone_low = [0xDC00u16, 0];
    let lone_high = [0xD83Du16, 0];
    let high_then_ascii = [0xD83Du16, 0x0041, 0];
    // SAFETY: every buffer is a local that outlives the call and is either
    // terminated or deliberately cut short inside the cap.
    unsafe {
        let read = borrow_utf16_capped(paired.as_ptr(), 8);
        assert_eq!(read.map(<[u16]>::len), Some(4));
        assert_eq!(read.map(|units| units[2]), Some(0xD83D));
        assert_eq!(borrow_utf16_capped(std::ptr::null(), 8), None);
        assert_eq!(borrow_utf16_capped(unterminated.as_ptr(), 2), None);
        assert_eq!(borrow_utf16_capped(lone_low.as_ptr(), 4), None);
        assert_eq!(borrow_utf16_capped(lone_high.as_ptr(), 4), None);
        assert_eq!(borrow_utf16_capped(high_then_ascii.as_ptr(), 4), None);
        let misaligned = (paired.as_ptr() as *const u8).add(1) as *const u16;
        assert_eq!(borrow_utf16_capped(misaligned, 8), None);
    }
}

#[test]
fn a_unit_is_blank_only_where_the_managed_test_says_so() {
    let blank = [
        0x09u16, 0x0A, 0x0B, 0x0C, 0x0D, 0x20, 0x85, 0xA0, 0x1680, 0x2000, 0x200A, 0x2028, 0x2029,
        0x202F, 0x205F, 0x3000,
    ];
    for unit in blank {
        assert!(is_cs_whitespace_unit(unit), "U+{unit:04X}");
    }
    // U+001C..U+001F and the surrogate halves are not whitespace in .NET.
    for unit in [0x00u16, 0x1C, 0x1D, 0x1E, 0x1F, 0x41, 0xD800, 0xDC00] {
        assert!(!is_cs_whitespace_unit(unit), "U+{unit:04X}");
    }
    assert!(units_are_blank(&[]));
    assert!(units_are_blank(&units_of(" \t\u{A0}\u{3000}")));
    assert!(!units_are_blank(&units_of(" \tx")));
    assert!(!units_are_blank(&[0x20, 0xD800]));
}

#[test]
fn the_unit_comparisons_keep_the_three_contracts_apart() {
    let name = units_of("Intel(R) Ethernet");
    assert!(ordinal_eq_units(&name, &units_of("INTEL(R) ETHERNET")));
    assert!(!ordinal_eq_units(&name, &units_of("Intel(R) Ethernet ")));
    assert!(ordinal_eq_units_str(&name, "intel(r) ETHERNET"));
    assert!(!ordinal_eq_units_str(&name, "intel"));
    // A unit that only the table folds still matches on either side.
    assert!(ordinal_eq_units_str(&units_of("\u{017F}"), "s"));
    assert!(ordinal_eq_units_str(&units_of("s"), "\u{017F}"));
    assert!(!ordinal_eq_units_str(&units_of("\u{0131}"), "i"));
    // `eq_units_str` is the ordinal form the gates compare fingerprints with.
    assert!(eq_units_str(&units_of("DHCP"), "DHCP"));
    assert!(!eq_units_str(&units_of("DHCP"), "dhcp"));
    assert!(!eq_units_str(&units_of("DHCP "), "DHCP"));
}

#[test]
fn the_string_comparison_folds_non_ascii_and_refuses_a_shorter_tail() {
    assert!(ordinal_eq("Ethernet", "ETHERNET"));
    assert!(ordinal_eq("\u{00E4}", "\u{00C4}"));
    assert!(!ordinal_eq("Ethernet", "Etherne"));
    assert!(!ordinal_eq("Etherne", "Ethernet"));
    assert!(!ordinal_eq("\u{0131}", "i"));
    assert!(ordinal_eq("", ""));
}

#[test]
fn rounding_and_second_ticks_keep_the_managed_results() {
    // MidpointRounding.ToEven, then the two binary midpoints .NET resolves by
    // the exact stored value rather than by the scaled one.
    assert_eq!(round_digits(2.5, 0), 2.0);
    assert_eq!(round_digits(3.5, 0), 4.0);
    assert_eq!(round_digits(-2.5, 0), -2.0);
    assert_eq!(round_digits(0.05, 1), 0.1);
    assert_eq!(round_digits(0.15, 1), 0.1);
    assert_eq!(round_digits(1.234, 2), 1.23);
    assert_eq!(round_digits(f64::INFINITY, 2), f64::INFINITY);
    assert!(round_digits(f64::NAN, 2).is_nan());
    // AddUnits splits integral and fractional seconds and truncates each.
    assert_eq!(add_seconds_ticks(0, 1.5), 15_000_000);
    assert_eq!(add_seconds_ticks(0, 0.1), 1_000_000);
    assert_eq!(add_seconds_ticks(500, -1.5), 500 - 15_000_000);
}
