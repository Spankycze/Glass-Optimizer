//! Unit constants and the ASCII folding helpers every guard rule shares.

use crate::tool_output::{all_ascii, ascii_fold, is_ascii_digit};

pub(super) const SPACE: u16 = 0x20;
pub(super) const TAB: u16 = 0x09;
pub(super) const CR: u16 = 0x0D;
pub(super) const LF: u16 = 0x0A;
pub(super) const QUOTE: u16 = 0x22;
pub(super) const AMPERSAND: u16 = 0x26;
pub(super) const PERCENT: u16 = 0x25;
pub(super) const BANG: u16 = 0x21;
pub(super) const HYPHEN: u16 = 0x2D;
pub(super) const SLASH: u16 = 0x2F;
pub(super) const LESS: u16 = 0x3C;
pub(super) const GREATER: u16 = 0x3E;
pub(super) const CARET: u16 = 0x5E;
pub(super) const BRACKET_OPEN: u16 = 0x5B;
pub(super) const BRACKET_CLOSE: u16 = 0x5D;
pub(super) const PIPE: u16 = 0x7C;
pub(super) const ZERO: u16 = 0x30;
pub(super) const ONE: u16 = 0x31;
pub(super) const THREE: u16 = 0x33;
pub(super) const HEX_A: u16 = 0x61;
pub(super) const HEX_F: u16 = 0x66;
pub(super) const HEX_A_UPPER: u16 = 0x41;
pub(super) const HEX_F_UPPER: u16 = 0x46;
/// The bit that turns an ASCII upper-case letter into its lower case, which is
/// also the whole of what the production ignore-case comparer folds.
pub(super) const LOWER_MASK: u16 = 0x20;

/// The white space a caller of this module means, in either spelling:
/// `char.IsWhiteSpace` (which `string.Trim`, `TrimEnd` and
/// `IsNullOrWhiteSpace` consult) and the regex class `\s` are the *same* set of
/// UTF-16 units, measured over every basic-plane code point - `\s` is
/// `[\f\n\r\t\v\x85\p{Z}]` and `\p{Z}` contains the line and paragraph
/// separators U+2028 and U+2029, which `char.IsWhiteSpace` accepts too.
/// A surrogate never qualifies, so the BMP table covers every unit.
pub(crate) fn is_whitespace(unit: u16) -> bool {
    matches!(
        unit,
        0x0009..=0x000D
            | 0x0020
            | 0x0085
            | 0x00A0
            | 0x1680
            | 0x2000..=0x200A
            | 0x2028
            | 0x2029
            | 0x202F
            | 0x205F
            | 0x3000
    )
}

pub(super) fn is_ascii_hex(unit: u16) -> bool {
    is_ascii_digit(unit) || matches!(unit, HEX_A..=HEX_F | HEX_A_UPPER..=HEX_F_UPPER)
}

/// `Guid.TryParseExact(text, "D", ...)`: thirty-six units of `8-4-4-4-12`
/// hexadecimal with hyphens at the four separators, nothing before or after.
pub(super) fn guid_exact(text: &[u16]) -> Option<[u16; 36]> {
    const SEPS: [usize; 4] = [8, 13, 18, 23];
    if text.len() != 36 {
        return None;
    }
    let mut canonical = [0u16; 36];
    for (at, &unit) in text.iter().enumerate() {
        if SEPS.contains(&at) {
            if unit != HYPHEN {
                return None;
            }
            canonical[at] = unit;
        } else if is_ascii_hex(unit) {
            canonical[at] = unit | LOWER_MASK;
        } else {
            return None;
        }
    }
    Some(canonical)
}

pub(super) fn is_empty_guid(canonical: &[u16]) -> bool {
    canonical.iter().all(|&unit| unit == ZERO || unit == HYPHEN)
}

/// `[ \t]*` - the two runs the guard switch pattern allows to be empty.
pub(super) fn ascii_space_run(text: &[u16], mut at: usize) -> usize {
    while at < text.len() && matches!(text[at], SPACE | TAB) {
        at += 1;
    }
    at
}

/// `[ \t]+` - the same run when the pattern demands at least one.
pub(super) fn ascii_space_run_required(text: &[u16], at: usize) -> Option<usize> {
    let ended = ascii_space_run(text, at);
    (ended > at).then_some(ended)
}

/// The caller has already established that `needle` is ASCII.
pub(super) fn ascii_units_equal_at(text: &[u16], at: usize, needle: &[u16]) -> bool {
    at <= text.len()
        && needle.len() <= text.len() - at
        && text[at..at + needle.len()]
            .iter()
            .zip(needle)
            .all(|(&here, &want)| ascii_fold(here) == ascii_fold(want))
}

/// Unit-for-unit equality, no case folding: the caller has already established
/// that `needle` is ASCII, so this is the exact spelling test.
pub(super) fn ascii_units_exact_at(text: &[u16], at: usize, needle: &[u16]) -> bool {
    at <= text.len() && needle.len() <= text.len() - at && text[at..at + needle.len()] == *needle
}

pub(super) fn equals_ascii_units(text: &[u16], needle: &[u16]) -> Option<bool> {
    if needle.is_empty() {
        return Some(false);
    }
    if !all_ascii(needle) {
        return None;
    }
    Some(text.len() == needle.len() && ascii_units_equal_at(text, 0, needle))
}

/// `[ \t]*--power-plan-guard[ \t]+` - where the guard's own parameters begin,
/// which is where the managed rule slices the arguments.
///
/// The letters must match exactly, unlike the old `/D /S /C` run, which folded
/// case because `cmd.exe` accepts `/d`. The proof answers "may this action be
/// replaced because it is ours", and only the spelling the application emits is
/// ours: the managed rule is a case-sensitive `RegexOptions.CultureInvariant`
/// pattern, so folding here would let the core claim a task the managed reader
/// denies. The host binary itself still accepts a case variant (an argument is
/// not an identity), which is why a variant loses replacement rights rather than
/// protection semantics.
pub(super) fn guard_flag_run(text: &[u16], flag: &[u16]) -> Option<usize> {
    if flag.is_empty() || !all_ascii(flag) {
        return None;
    }
    let at = ascii_space_run(text, 0);
    if !ascii_units_exact_at(text, at, flag) {
        return None;
    }
    ascii_space_run_required(text, at + flag.len())
}

pub(super) fn trim_units(text: &[u16], both_ends: bool) -> &[u16] {
    let mut start = 0;
    while start < text.len() && is_whitespace(text[start]) {
        start += 1;
    }
    let mut end = text.len();
    if both_ends {
        while end > start && is_whitespace(text[end - 1]) {
            end -= 1;
        }
    }
    &text[start..end]
}

/// The shell metacharacters the managed rule rejects anywhere in the payload.
pub(super) fn has_shell_meta(text: &[u16]) -> bool {
    text.iter().any(|&unit| {
        matches!(
            unit,
            CR | LF | AMPERSAND | PIPE | LESS | GREATER | CARET | PERCENT | BANG | QUOTE
        )
    })
}

/// An ordinal literal - the managed pattern was compiled without `IgnoreCase`.
pub(super) fn literal_units(text: &[u16], at: usize, needle: &[u8]) -> Option<usize> {
    let end = at.checked_add(needle.len())?;
    if end > text.len() {
        return None;
    }
    for (offset, &byte) in needle.iter().enumerate() {
        if text[at + offset] != byte as u16 {
            return None;
        }
    }
    Some(end)
}
