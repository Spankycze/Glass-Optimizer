//! The word boundary `\b` needs one fact per UTF-16 code unit: whether the
//! boundary counts it a word character. The table beside this module is the
//! running runtime's own answer, asked unit by unit with `[regex]'\b='`, so a
//! boundary here is that same boundary there.
//!
//! That predicate is not the `\w` class: the boundary also counts U+200C and
//! U+200D as word units, which is the only difference across the BMP and the
//! reason a table generated from `\w` disagreed with `Regex` on those two.
//!
//! .NET reads a surrogate pair as two units, and a half is category Cs, which
//! is not a word character - the table carries that too, so no pair needs to be
//! assembled here and none is guessed.

use crate::word_class_table::WORD_UNITS;

/// Whether `\b` counts one UTF-16 unit as a word character.
pub(crate) fn is_word_unit(unit: u16) -> bool {
    let byte = WORD_UNITS[usize::from(unit) >> 3];
    (byte >> (usize::from(unit) & 7)) & 1 != 0
}

/// `\b` at `at`: the units either side of that position disagree about being
/// word units, and outside the text there is no unit to disagree with. A
/// position past the end asks about nothing and answers no boundary.
pub(crate) fn is_word_boundary(units: &[u16], at: usize) -> bool {
    let before = at != 0 && units.get(at - 1).is_some_and(|&unit| is_word_unit(unit));
    let after = units.get(at).is_some_and(|&unit| is_word_unit(unit));
    before != after
}

#[cfg(test)]
mod tests {
    use super::*;

    fn units(text: &str) -> Vec<u16> {
        text.encode_utf16().collect()
    }

    #[test]
    fn a_word_unit_is_a_letter_a_digit_or_an_underscore() {
        for unit in "aZ09_".encode_utf16() {
            assert!(is_word_unit(unit), "{unit:#X}");
        }
        for unit in " \t\n.:,-+/'\"()[]{}=<>!?@#$%^&*|~`\\{};"
            .encode_utf16()
            .chain([0x00A0, 0x200B, 0xD835, 0xDE00])
        {
            assert!(!is_word_unit(unit), "{unit:#X}");
        }
        // Letters and marks outside ASCII, and the halfwidth underline, are
        // word units because their categories say so.
        for unit in [0x00E9u16, 0x015B, 0x0301, 0x0410, 0x4E2D, 0xFF3F, 0x0660] {
            assert!(is_word_unit(unit), "{unit:#X}");
        }
    }

    #[test]
    fn a_boundary_needs_exactly_one_word_side() {
        let text = units("ab c");
        assert!(is_word_boundary(&text, 0));
        assert!(!is_word_boundary(&text, 1));
        assert!(is_word_boundary(&text, 2));
        assert!(is_word_boundary(&text, 3));
        assert!(is_word_boundary(&text, 4));
        assert!(!is_word_boundary(&text, 5));
        let empty: Vec<u16> = Vec::new();
        assert!(!is_word_boundary(&empty, 0));
    }

    #[test]
    fn a_surrogate_pair_holds_no_boundary_inside() {
        // Both halves are non-word, so `\b` does not sit inside or outside a
        // pair the way it would around a letter.
        let alone = units("\u{1F600}");
        assert!(!is_word_boundary(&alone, 0));
        assert!(!is_word_boundary(&alone, 1));
        assert!(!is_word_boundary(&alone, 2));
        let mixed = units("a\u{1F600}b");
        assert!(is_word_boundary(&mixed, 0));
        assert!(is_word_boundary(&mixed, 1));
        assert!(!is_word_boundary(&mixed, 2));
        assert!(is_word_boundary(&mixed, 3));
        assert!(is_word_boundary(&mixed, 4));
    }

    #[test]
    fn the_joiners_are_word_units_although_the_class_is_not() {
        // Regenerating the table from `\w` instead of from `\b` flips exactly
        // these two bits, and then the boundary stops matching `Regex`.
        for unit in [0x200Cu16, 0x200D] {
            assert!(is_word_unit(unit), "{unit:#X}");
        }
        for unit in [0x00ADu16, 0x2060, 0x180E, 0x200B] {
            assert!(!is_word_unit(unit), "{unit:#X}");
        }
        let text = units("\u{200C}NTFS");
        assert!(!is_word_boundary(&text, 1));
    }

    #[test]
    fn the_table_covers_every_code_unit() {
        assert_eq!(WORD_UNITS.len(), 8_192);
        assert!(!is_word_unit(0));
        assert!(!is_word_unit(u16::MAX));
    }
}
