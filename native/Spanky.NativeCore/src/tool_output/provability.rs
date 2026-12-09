//! The per-unit guards that decide whether the managed expression and this
//! module could answer differently, so a rule refuses instead of guessing.

use crate::upgrade_table::fold_unit;

use super::text::is_ascii_letter;
use super::LINE_FEED;

const CARRIAGE_RETURN: u16 = 0x000D;

/// A non-ASCII unit whose upper and lower case models could answer an
/// ignore-case match differently, which is where .NET's `IgnoreCase` and a
/// per-unit fold part. A surrogate unit is one of them: `Regex` compares the
/// units it holds, while only a scalar fold would see the character behind them.
pub(super) fn fold_is_uncertain(unit: u16) -> bool {
    if unit < 0x0080 {
        return false;
    }
    if (0xD800..=0xDFFF).contains(&unit) {
        return true;
    }
    let Some(character) = char::from_u32(u32::from(unit)) else {
        return true;
    };
    let upper = fold_unit(unit);
    let mut lower = character.to_lowercase();
    let (Some(first), None) = (lower.next(), lower.next()) else {
        return true;
    };
    let lower_fits_one_unit = u32::from(first) <= u32::from(u16::MAX);
    let lower_unit = first as u16;
    let upper_is_ascii_letter = is_ascii_letter(upper);
    let lower_is_ascii_letter = lower_fits_one_unit && is_ascii_letter(lower_unit);
    upper_is_ascii_letter != lower_is_ascii_letter
        || (upper_is_ascii_letter && (!lower_fits_one_unit || lower_unit != upper))
}

/// `\d` counts Unicode decimal digits, so a non-ASCII digit changes how many
/// units a `{3}` needs.
pub(super) fn digit_is_uncertain(unit: u16) -> bool {
    if unit < 0x0080 || (0xD800..=0xDFFF).contains(&unit) {
        return false;
    }
    char::from_u32(u32::from(unit)).is_some_and(|character| character.is_numeric())
}

pub(crate) fn characters_are_provable(units: &[u16]) -> bool {
    !units.iter().any(|&unit| fold_is_uncertain(unit))
}

/// The two per-unit guards a text capture needs, walked in one pass: an ASCII
/// unit answers certain for both lookups, so a scan of mostly-ASCII text costs
/// one branch per unit instead of two passes over it.
pub(crate) fn fold_and_digit_are_provable(units: &[u16]) -> bool {
    units
        .iter()
        .all(|&unit| !fold_is_uncertain(unit) && !digit_is_uncertain(unit))
}

/// The line terminators `^` and `$` are known to split on here; any other one
/// would have to be measured before the anchors could be trusted.
pub(super) fn terminators_are_provable(units: &[u16]) -> bool {
    let mut index = 0;
    while index < units.len() {
        match units[index] {
            CARRIAGE_RETURN => {
                if units.get(index + 1) != Some(&LINE_FEED) {
                    return false;
                }
                index += 2;
            }
            0x0085 | 0x2028 | 0x2029 => return false,
            _ => index += 1,
        }
    }
    true
}
