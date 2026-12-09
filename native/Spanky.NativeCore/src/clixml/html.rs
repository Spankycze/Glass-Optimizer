use super::entities::ENTITIES;
use super::*;
use crate::tool_output::is_ascii_digit;
use crate::upgrade_table::is_space;

/// `WebUtility.HtmlDecode` over the units of one record.
pub(crate) fn html_decode(units: &[u16]) -> Option<Vec<u16>> {
    let mut out: Vec<u16> = Vec::with_capacity(units.len());
    let mut index = 0usize;
    while index < units.len() {
        if units[index] != AMPERSAND {
            out.push(units[index]);
            index += 1;
            continue;
        }
        let rest = &units[index + 1..];
        let Some(stop) = first_of(rest, AMPERSAND, SEMICOLON) else {
            out.push(AMPERSAND);
            index += 1;
            continue;
        };
        if rest[stop] != SEMICOLON {
            // Another `&` came first, so this one starts no entity and the next
            // one might.
            out.push(AMPERSAND);
            index += 1;
            continue;
        }
        let after_semicolon = index + 1 + stop + 1;
        if stop > 1 && rest[0] == HASH {
            match numeric_scalar(&rest[1..stop])? {
                Some(scalar) => {
                    append_scalar(&mut out, scalar)?;
                    index = after_semicolon;
                    continue;
                }
                None => {
                    out.push(AMPERSAND);
                    index += 1;
                    continue;
                }
            }
        }
        let entity = &rest[..stop];
        match entity_unit(entity) {
            Some(decoded) => out.push(decoded),
            None => {
                out.push(AMPERSAND);
                out.extend_from_slice(entity);
                out.push(SEMICOLON);
            }
        }
        index = after_semicolon;
    }
    Some(out)
}

/// `uint.TryParse` with `NumberStyles.AllowHexSpecifier` for the `x` form and
/// `NumberStyles.Integer` for the plain one, then the scalar validity check.
///
/// `Some(None)` is what the managed parse answers as a failure or as a value
/// that is not a Unicode scalar: the `&` is text after all. `None` is this
/// codec's own refusal, held back for the bodies whose parse was not measured.
fn numeric_scalar(body: &[u16]) -> Option<Option<u32>> {
    let hexadecimal = matches!(body[0], LOWER_X | UPPER_X);
    let digits = &body[if hexadecimal { 1 } else { 0 }..];
    if digits
        .iter()
        .any(|&unit| is_space(unit) || unit == PLUS || unit == HYPHEN)
    {
        // `NumberStyles.Integer` accepts leading and trailing whitespace and a
        // leading sign; none of that is measured here, so the message keeps the
        // managed pipeline rather than guess at it.
        return None;
    }
    let radix = if hexadecimal { 16 } else { 10 };
    if digits.is_empty()
        || !digits.iter().all(|&unit| {
            if hexadecimal {
                is_ascii_hex(unit)
            } else {
                is_ascii_digit(unit)
            }
        })
    {
        return Some(None);
    }
    let mut value: u64 = 0;
    for unit in digits {
        let Some(digit) = digit_value(*unit) else {
            return Some(None);
        };
        let Some(scaled) = value.checked_mul(radix) else {
            return Some(None);
        };
        let Some(next) = scaled.checked_add(u64::from(digit)) else {
            return Some(None);
        };
        value = next;
    }
    if value > u64::from(u32::MAX) {
        return Some(None);
    }
    let scalar = value as u32;
    if scalar > MAXIMUM_SCALAR || (0xD800..=0xDFFF).contains(&scalar) {
        return Some(None);
    }
    Some(Some(scalar))
}

/// `output.Append((char)parsed)` for the basic plane, the surrogate pair for
/// everything above it.
fn append_scalar(out: &mut Vec<u16>, scalar: u32) -> Option<()> {
    if scalar == 0 {
        // The managed text really does carry NUL here, and the ABI reads a
        // NUL-terminated string, so this message cannot cross the boundary.
        return None;
    }
    if scalar <= u32::from(u16::MAX) {
        out.push(scalar as u16);
        return Some(());
    }
    let shifted = scalar - 0x0001_0000;
    out.push(0xD800 + (shifted >> 10) as u16);
    out.push(0xDC00 + (shifted & 0x03FF) as u16);
    Some(())
}

/// `HtmlEntities.Lookup`: the packed key of at most eight units, none above
/// 0x00FF, answered by the table the runtime itself holds.
fn entity_unit(entity: &[u16]) -> Option<u16> {
    if entity.len() > 8 {
        return None;
    }
    let mut key: u64 = 0;
    for &unit in entity {
        if unit > 0x00FF {
            key = 0;
            break;
        }
        key = (key << 8) | u64::from(unit);
    }
    ENTITIES
        .binary_search_by_key(&key, |(entry, _)| *entry)
        .ok()
        .map(|found| ENTITIES[found].1)
}

/// The earlier of the two units the managed scan stops on.
fn first_of(units: &[u16], first: u16, second: u16) -> Option<usize> {
    units
        .iter()
        .position(|&unit| unit == first || unit == second)
}

pub(super) fn is_ascii_hex(unit: u16) -> bool {
    is_ascii_digit(unit) || matches!(unit, 0x0041..=0x0046 | 0x0061..=0x0066)
}

fn digit_value(unit: u16) -> Option<u32> {
    if is_ascii_digit(unit) {
        return Some(u32::from(unit - 0x0030));
    }
    match unit {
        0x0041..=0x0046 => Some(u32::from(unit - 0x0041) + 10),
        0x0061..=0x0066 => Some(u32::from(unit - 0x0061) + 10),
        _ => None,
    }
}
