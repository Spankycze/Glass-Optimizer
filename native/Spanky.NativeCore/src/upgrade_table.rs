//! Shared UTF-16 text helpers for managed-compatible guards and codecs.
//!
//! Everything here is index arithmetic over `u16` on purpose. A .NET string is
//! a sequence of UTF-16 units, so trimming and ordinal-ignore-case folding must
//! count the same units rather than re-encoding through UTF-8.

/// Characters `char.IsWhiteSpace` accepts, and therefore the ones `Trim`
/// removes. Measured from the runtime rather than copied from a table: U+200B
/// is deliberately absent, U+0085 and U+00A0 are deliberately present.
pub(crate) const WHITESPACE: [u16; 25] = [
    0x0009, 0x000A, 0x000B, 0x000C, 0x000D, 0x0020, 0x0085, 0x00A0, 0x1680, 0x2000, 0x2001, 0x2002,
    0x2003, 0x2004, 0x2005, 0x2006, 0x2007, 0x2008, 0x2009, 0x200A, 0x2028, 0x2029, 0x202F, 0x205F,
    0x3000,
];

pub(crate) fn is_space(unit: u16) -> bool {
    WHITESPACE.contains(&unit)
}

/// `String.Trim()` over a unit slice.
pub(crate) fn trim(units: &[u16]) -> &[u16] {
    let start = units
        .iter()
        .position(|u| !is_space(*u))
        .unwrap_or(units.len());
    let end = units
        .iter()
        .rposition(|u| !is_space(*u))
        .map_or(start, |last| last + 1);
    if end <= start {
        return &[];
    }
    &units[start..end]
}

/// The upper case an ordinal-ignore-case comparison used, one unit at a time.
///
/// .NET folds each UTF-16 unit on its own, so a surrogate half keeps its value
/// even though the scalar it belongs to has a case mapping. A unit whose upper
/// case is a sequence (`ß`, the ligatures) also keeps its value, which is the
/// managed behaviour and the reason a needle can never appear through
/// expansion alone.
pub(crate) fn fold_unit(unit: u16) -> u16 {
    // ASCII is the only page where the per-unit rule is arithmetic: a lowercase
    // letter maps up by 0x20 and every other unit below 0x80 has no case at all.
    // A page-sized scan calls this once per unit, so it is settled without the
    // character lookup.
    if unit < 0x0080 {
        return if (0x0061..=0x007A).contains(&unit) {
            unit - 0x20
        } else {
            unit
        };
    }
    if (0xD800..=0xDFFF).contains(&unit) {
        return unit;
    }
    let Some(character) = char::from_u32(u32::from(unit)) else {
        return unit;
    };
    let mut upper = character.to_uppercase();
    match (upper.next(), upper.next()) {
        (Some(one), None) if one as u32 <= u32::from(u16::MAX) => one as u16,
        _ => unit,
    }
}

#[cfg(test)]
mod tests;
