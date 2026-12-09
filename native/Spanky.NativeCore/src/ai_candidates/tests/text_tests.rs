use super::super::text::*;
use super::units;

#[test]
fn ascii_helpers_compare_exactly_and_loosely() {
    assert!(exact_ascii(&units("Abc"), b"Abc"));
    assert!(!exact_ascii(&units("abc"), b"Abc"));
    assert!(!exact_ascii(&units("Abcd"), b"Abc"));

    assert!(ascii_equal(&units("ABC"), b"abc"));
    assert!(!ascii_equal(&units("AB"), b"abc"));
    // A unit above ASCII never matches a byte, even after folding.
    assert!(!ascii_equal(&[0x00C4], b"a"));

    assert!(ascii_contains(&units("xxSearchHostyy"), b"searchhost"));
    assert!(ascii_contains(&units("anything"), b""));
    assert!(!ascii_contains(&units("short"), b"a longer needle"));
}

#[test]
fn ordinal_equality_folds_ascii_but_keeps_turkish_and_long_s() {
    assert!(ordinal_equal(&units("abc"), &units("ABC")));
    assert!(!ordinal_equal(&units("abc"), &units("abd")));
    assert!(!ordinal_equal(&units("abc"), &units("ab")));

    // OrdinalIgnoreCase is not Unicode upper-casing for these two.
    assert!(!ordinal_equal(&[0x0131], &[u16::from(b'I')]));
    assert!(!ordinal_equal(&[0x017F], &[u16::from(b'S')]));

    // A supplementary pair folds as one scalar.
    assert!(ordinal_equal(&[0xD801, 0xDC28], &[0xD801, 0xDC00]));

    // An unpaired surrogate compares verbatim.
    assert!(ordinal_equal(&[0xD800], &[0xD800]));
    assert!(!ordinal_equal(&[0xD800], &[0xD801]));
}
