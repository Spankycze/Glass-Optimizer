//! Focused tests for the shared UTF-16 helpers in `upgrade_table`.
//!
//! The helpers started as the internals of the winget table reader and are now
//! the trimming and case-folding contract that every ported codec and guard
//! shares. The tests keep the two leaves that changed since the port honest:
//! the whitespace set the runtime trims, and the per-unit ordinal fold - a
//! fold that never expands, so a needle cannot appear through case mapping.

use crate::upgrade_table::{fold_unit, is_space, trim, WHITESPACE};

fn units(text: &str) -> Vec<u16> {
    text.encode_utf16().collect()
}
fn units_of(codes: &[u16]) -> Vec<u16> {
    codes.to_vec()
}

const ZERO_WIDTH_SPACE: u16 = 0x200B;
const NO_BREAK_SPACE: u16 = 0x00A0;
const IDEOGRAPHIC_SPACE: u16 = 0x3000;
const LATIN_SMALL_E_ACUTE: u16 = 0x00E9;
const LATIN_CAPITAL_E_ACUTE: u16 = 0x00C9;
const SHARP_S: u16 = 0x00DF;

#[test]
fn trim_removes_the_managed_whitespace_units_on_both_edges() {
    let raw = units_of(&[0x0009, 0x0020, 0x00A0, 0x3000, 0x0078, 0x0061, 0x2028]);
    assert_eq!(trim(&raw), &units("xa")[..]);
    // `String.Trim()` on the same text keeps exactly the same two units.
    assert_eq!(trim(&units("\t xa")), &units("xa")[..]);
}

#[test]
fn trim_keeps_the_zero_width_space_the_runtime_does_not_trim() {
    let raw = units_of(&[ZERO_WIDTH_SPACE, 0x0061, ZERO_WIDTH_SPACE]);
    assert_eq!(trim(&raw), &raw[..]);
    // Everything around it is still trimmed, so the unit only survives inside.
    let padded = units_of(&[0x0020, ZERO_WIDTH_SPACE, 0x0061, 0x0020]);
    assert_eq!(trim(&padded), &units("\u{200b}a")[..]);
}

#[test]
fn trim_of_blank_and_empty_slices_is_empty() {
    assert!(trim(&[]).is_empty());
    assert!(trim(&units("   \t\r\n")).is_empty());
    assert!(trim(&[NO_BREAK_SPACE, IDEOGRAPHIC_SPACE]).is_empty());
}

#[test]
fn trim_keeps_interior_units_and_single_units_untouched() {
    let interior = units("a  b");
    assert_eq!(trim(&interior), &interior[..]);
    assert_eq!(trim(&units("a")), &[0x0061][..]);
}

#[test]
fn space_table_and_is_space_agree_in_both_directions() {
    for unit in WHITESPACE {
        assert!(is_space(unit), "table entry {unit:#06x} is not a space");
    }
    for unit in [
        ZERO_WIDTH_SPACE,
        0x3001,
        0x0000,
        0x0021,
        0x007F,
        0x200C,
        0xFEFF,
    ] {
        assert!(!is_space(unit), "{unit:#06x} must not count as whitespace");
    }
}

#[test]
fn fold_unit_maps_ascii_letters_and_leaves_the_rest_of_the_page() {
    assert_eq!(fold_unit(0x0061), 0x0041);
    assert_eq!(fold_unit(0x007A), 0x005A);
    assert_eq!(fold_unit(0x006D), 0x004D);
    for unit in [
        0x0041, 0x0030, 0x0020, 0x0040, 0x005B, 0x0060, 0x007B, 0x007F,
    ] {
        assert_eq!(fold_unit(unit), unit, "{unit:#06x} has no case");
    }
}

#[test]
fn fold_unit_switches_pages_exactly_between_ascii_and_latin_one() {
    assert_eq!(fold_unit(0x007F), 0x007F);
    assert_eq!(fold_unit(0x0080), 0x0080);
    assert_eq!(fold_unit(0x00C0), 0x00C0);
    assert_eq!(fold_unit(LATIN_SMALL_E_ACUTE), LATIN_CAPITAL_E_ACUTE);
}

#[test]
fn fold_unit_keeps_units_whose_upper_case_is_a_sequence() {
    // `char::to_uppercase` yields "SS" and "FI"; .NET folds one unit at a time.
    assert_eq!(fold_unit(SHARP_S), SHARP_S);
    assert_eq!(fold_unit(0xFB01), 0xFB01);
    assert_eq!(fold_unit(0xFB03), 0xFB03);
}

#[test]
fn fold_unit_keeps_surrogate_halves_even_though_the_scalar_has_a_case() {
    // U+1F600 keeps both halves, and a lone half must not panic the codec.
    for unit in [0xD800, 0xD83D, 0xDBFF, 0xDC00, 0xDE00, 0xDFFF] {
        assert_eq!(fold_unit(unit), unit, "{unit:#06x} is a surrogate half");
    }
}

#[test]
fn fold_unit_uses_the_single_unit_mapping_of_other_pages() {
    assert_eq!(fold_unit(0x044F), 0x042F); // я -> Я
    assert_eq!(fold_unit(0x03C9), 0x03A9); // ω -> Ω
    assert_eq!(fold_unit(0x0131), 0x0049); // ı -> I
}

#[test]
fn folding_never_lengthens_a_needle_or_a_haystack() {
    // The ports rely on the fold being unit-for-unit, so a search can run over
    // the folded bytes without re-aligning offsets afterwards.
    for text in ["Straße", "ﬁle", "İstanbul", "Ωmega", "😀 x", ""] {
        let raw = units(text);
        let folded: Vec<u16> = raw.iter().copied().map(fold_unit).collect();
        assert_eq!(folded.len(), raw.len(), "{text} changed length");
    }
    let expanded = units_of(&[SHARP_S, 0x0061]);
    let folded: Vec<u16> = expanded.iter().copied().map(fold_unit).collect();
    assert_eq!(folded, units_of(&[SHARP_S, 0x0041]));
}
