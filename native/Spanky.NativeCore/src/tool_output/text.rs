//! The UTF-16 readers a rule needs: the ASCII classes, the ignore-case literal
//! and the per-unit ASCII fold both engines agree on.

use crate::upgrade_table::{fold_unit, is_space};

use super::{DIGIT_0, LINE_FEED};

pub(crate) fn is_ascii_digit(unit: u16) -> bool {
    (DIGIT_0..DIGIT_0 + 10).contains(&unit)
}

pub(crate) fn is_ascii_letter(unit: u16) -> bool {
    matches!(unit, 0x0041..=0x005A | 0x0061..=0x007A)
}

pub(super) fn is_ascii_alphanumeric(unit: u16) -> bool {
    is_ascii_digit(unit) || is_ascii_letter(unit)
}

/// `RegexOptions.Multiline` `^`: the start of the text, or the unit after LF.
pub(super) fn at_line_start(units: &[u16], at: usize) -> bool {
    at == 0 || units[at - 1] == LINE_FEED
}

/// The unit after the whitespace run that starts at `at`.
pub(super) fn space_run(units: &[u16], at: usize) -> usize {
    let mut index = at;
    while index < units.len() && is_space(units[index]) {
        index += 1;
    }
    index
}

/// `\s*$`: some stopping point of the whitespace run is the end of the text or
/// sits immediately before an LF.
pub(super) fn space_to_line_end(units: &[u16], at: usize) -> bool {
    let end = space_run(units, at);
    end == units.len() || units[at..end].contains(&LINE_FEED)
}

/// A case-insensitive literal, answered by the unit it matched through.
pub(crate) fn literal(units: &[u16], at: usize, needle: &str) -> Option<usize> {
    let mut index = at;
    for wanted in needle.encode_utf16().map(fold_unit) {
        match units.get(index) {
            Some(&here) if fold_unit(here) == wanted => index += 1,
            _ => return None,
        }
    }
    Some(index)
}

/// `String.Contains(value, StringComparison.OrdinalIgnoreCase)`.
pub(crate) fn contains_ignore_case(units: &[u16], needle: &str) -> bool {
    const STACK_NEEDLE_UNITS: usize = 64;
    let length = needle.encode_utf16().count();
    if length == 0 {
        return true;
    }
    if units.len() < length {
        return false;
    }
    if length <= STACK_NEEDLE_UNITS {
        let mut wanted = [0u16; STACK_NEEDLE_UNITS];
        for (slot, unit) in wanted[..length].iter_mut().zip(needle.encode_utf16()) {
            *slot = fold_unit(unit);
        }
        return units.windows(length).any(|window| {
            window
                .iter()
                .copied()
                .zip(wanted[..length].iter().copied())
                .all(|(here, want)| fold_unit(here) == want)
        });
    }
    let wanted: Vec<u16> = needle.encode_utf16().map(fold_unit).collect();
    units.windows(length).any(|window| {
        window
            .iter()
            .copied()
            .zip(wanted.iter().copied())
            .all(|(here, want)| fold_unit(here) == want)
    })
}

/// `String.Equals(text, StringComparison.Ordinal)`.
pub(super) fn equals_ordinal(units: &[u16], text: &str) -> bool {
    units.iter().copied().eq(text.encode_utf16())
}

/// Every unit is below U+0080. Managed rules that switch on this - an ASCII
/// fast path beside a `ToLowerInvariant` path - must be reproduced per branch,
/// because the two branches are not the same predicate.
pub(crate) fn all_ascii(units: &[u16]) -> bool {
    units.iter().all(|&unit| unit < 0x0080)
}

/// `String.Equals(text, StringComparison.OrdinalIgnoreCase)`, one unit at a
/// time, which is how a managed set built with that comparer answers membership.
pub(crate) fn equals_ignore_case(units: &[u16], text: &str) -> bool {
    const STACK_TEXT_UNITS: usize = 64;
    let length = text.encode_utf16().count();
    if units.len() != length {
        return false;
    }
    if length <= STACK_TEXT_UNITS {
        let mut wanted = [0u16; STACK_TEXT_UNITS];
        for (slot, unit) in wanted[..length].iter_mut().zip(text.encode_utf16()) {
            *slot = fold_unit(unit);
        }
        return units
            .iter()
            .copied()
            .zip(wanted[..length].iter().copied())
            .all(|(here, want)| fold_unit(here) == want);
    }
    let wanted: Vec<u16> = text.encode_utf16().map(fold_unit).collect();
    units
        .iter()
        .copied()
        .zip(wanted.iter().copied())
        .all(|(here, want)| fold_unit(here) == want)
}

/// The upper case of an ASCII unit, and `None` for every unit at or above
/// U+0080.
///
/// This is the shape an ignore-case compare has when the *needle* is ASCII,
/// which is the case for every table rule the core answers rather than declines:
/// the running runtime does not fold a unit outside ASCII onto an ASCII letter.
/// `string.Equals` and `IndexOf` with `OrdinalIgnoreCase`, and `Regex` with
/// `IgnoreCase`, all answer `false` for U+0131, U+017F, U+212A, U+212F, U+00DF
/// and U+00E9 against their ASCII letters, on the legacy and the ICU engine
/// alike, and a sweep of the whole BMP against the needles these tables name
/// found no unit that matches in one engine and not the other. `None` is
/// therefore not a refusal but the answer `false` for that position, which is
/// what the managed comparison gives too - while `fold_unit` above would read a
/// dotless i as an `I` and open a gate the caller would have closed.
pub(crate) fn ascii_fold(unit: u16) -> Option<u16> {
    if unit >= 0x0080 {
        return None;
    }
    Some(if (0x0061..=0x007A).contains(&unit) {
        unit - 0x20
    } else {
        unit
    })
}

/// A needle read from text the caller supplied, upper-cased - or `None`, which
/// is the only case the ASCII rule above cannot answer for both engines because
/// the needle itself reaches outside ASCII.
pub(crate) fn ascii_needle(units: &[u16]) -> Option<Vec<u16>> {
    units.iter().map(|&unit| ascii_fold(unit)).collect()
}

/// The same for a literal this file names. `None` says the literal is not
/// ASCII, which is a mistake in this file rather than an input, and every
/// caller declines instead of answering `true` for a needle it cannot read.
pub(crate) fn ascii_needle_of(text: &str) -> Option<Vec<u16>> {
    if !text.is_ascii() {
        return None;
    }
    Some(
        text.bytes()
            .map(|unit| u16::from(unit.to_ascii_uppercase()))
            .collect(),
    )
}

/// `ascii_needle_of` for a literal the rule names, where a needle outside ASCII
/// would be a mistake in this file: it comes back empty, which no text matches,
/// so the rule closes rather than opens.
pub(crate) fn ascii_word(literal: &str) -> Vec<u16> {
    ascii_needle_of(literal).unwrap_or_default()
}

/// Does the window starting at `at` read as the needle, ignore-case?
pub(crate) fn matches_ascii_at(text: &[u16], at: usize, needle: &[u16]) -> bool {
    at <= text.len()
        && needle.len() <= text.len() - at
        && text[at..at + needle.len()]
            .iter()
            .zip(needle.iter())
            .all(|(&here, &want)| ascii_fold(here) == Some(want))
}

/// `String.Equals(text, OrdinalIgnoreCase)` for a needle `ascii_needle` made.
///
/// An empty needle is no match: the managed `Equals("", "")` is true, but the
/// only way this file hands over an empty needle is a literal that reached
/// outside ASCII, and no gate may open on a mistake in this file.
pub(crate) fn equals_ascii(units: &[u16], needle: &[u16]) -> bool {
    !needle.is_empty() && units.len() == needle.len() && matches_ascii_at(units, 0, needle)
}

/// `String.Contains(needle, OrdinalIgnoreCase)` for the same needle, with the
/// same refusal: an empty needle matches nothing rather than everything.
pub(crate) fn contains_ascii(text: &[u16], needle: &[u16]) -> bool {
    !needle.is_empty()
        && text.len() >= needle.len()
        && (0..=text.len() - needle.len()).any(|at| matches_ascii_at(text, at, needle))
}

/// `Regex.IsMatch` or `string.Equals` against an ASCII literal, where the
/// literal's own spelling is the thing being checked.
pub(crate) fn equals_ascii_literal(units: &[u16], literal: &str) -> Option<bool> {
    if !literal.is_ascii() {
        return None;
    }
    Some(
        !literal.is_empty()
            && units.len() == literal.len()
            && units.iter().zip(literal.bytes()).all(|(&unit, expected)| {
                ascii_fold(unit) == Some(u16::from(expected.to_ascii_uppercase()))
            }),
    )
}

/// One ASCII literal window, without folding the literal into an owned needle.
pub(crate) fn matches_ascii_literal_at(text: &[u16], at: usize, literal: &str) -> bool {
    if literal.is_empty() || !literal.is_ascii() || at > text.len() {
        return false;
    }
    literal.len() <= text.len() - at
        && text[at..at + literal.len()]
            .iter()
            .zip(literal.bytes())
            .all(|(&unit, expected)| {
                ascii_fold(unit) == Some(u16::from(expected.to_ascii_uppercase()))
            })
}

/// `String.Contains` against an ASCII literal, with the same empty-needle
/// refusal as `contains_ascii`.
pub(crate) fn contains_ascii_literal(text: &[u16], literal: &str) -> bool {
    const STACK_LITERAL_UNITS: usize = 64;
    if literal.is_empty() || !literal.is_ascii() {
        return false;
    }
    if literal.len() <= STACK_LITERAL_UNITS {
        let mut needle = [0u16; STACK_LITERAL_UNITS];
        for (slot, unit) in needle[..literal.len()].iter_mut().zip(literal.bytes()) {
            *slot = u16::from(unit.to_ascii_uppercase());
        }
        return contains_ascii(text, &needle[..literal.len()]);
    }
    ascii_needle_of(literal).is_some_and(|needle| contains_ascii(text, &needle))
}
