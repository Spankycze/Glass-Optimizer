//! Shared .NET semantics helpers with exact per-code-unit parity.
//!
//! OrdinalIgnoreCase in .NET compares char.ToUpperInvariant per UTF-16 unit;
//! the fold and letter/digit tables are generated from the live .NET runtime
//! (see net_tables.rs) so comparisons match by construction, including the
//! empirically verified quirks (U+0131 remains distinct from 'I', U+017F folds
//! to 'S', and U+212F remains distinct from 'K').

use crate::net_tables::{FOLD, LETTER_DIGIT};

/// C# char.IsWhiteSpace set (U+001C..U+001F are NOT whitespace in .NET).
pub fn is_cs_whitespace(c: char) -> bool {
    matches!(c,
        '\u{09}'..='\u{0D}' | ' ' | '\u{85}' | '\u{A0}'
        | '\u{1680}' | '\u{2000}'..='\u{200A}' | '\u{2028}' | '\u{2029}'
        | '\u{202F}' | '\u{205F}' | '\u{3000}')
}

pub fn fold_unit(u: u16) -> u16 {
    if u <= 0x7F {
        return (u as u8).to_ascii_uppercase() as u16;
    }
    match FOLD.binary_search_by_key(&u, |&(k, _)| k) {
        Ok(i) => FOLD[i].1,
        Err(_) => u,
    }
}

pub fn ordinal_contains_units(value: &[u16], needle: &str) -> bool {
    const STACK_NEEDLE_UNITS: usize = 64;
    let length: usize = needle.chars().map(char::len_utf16).sum();
    if length == 0 {
        return true;
    }
    if value.len() < length {
        return false;
    }
    if needle.is_ascii() {
        let expected = needle.as_bytes();
        if length <= STACK_NEEDLE_UNITS {
            let mut folded = [0u8; STACK_NEEDLE_UNITS];
            for (slot, &unit) in folded[..length].iter_mut().zip(expected) {
                *slot = unit.to_ascii_uppercase();
            }
            return value.windows(length).any(|window| {
                window
                    .iter()
                    .copied()
                    .zip(folded[..length].iter().copied())
                    .all(|(unit, expected)| fold_unit(unit) == u16::from(expected))
            });
        }
        return value.windows(length).any(|window| {
            window
                .iter()
                .copied()
                .zip(expected.iter().copied())
                .all(|(unit, expected)| fold_unit(unit) == u16::from(expected.to_ascii_uppercase()))
        });
    }
    if length <= STACK_NEEDLE_UNITS {
        let mut folded = [0u16; STACK_NEEDLE_UNITS];
        for (slot, unit) in folded[..length].iter_mut().zip(needle.encode_utf16()) {
            *slot = fold_unit(unit);
        }
        return value.windows(length).any(|window| {
            window
                .iter()
                .copied()
                .map(fold_unit)
                .eq(folded[..length].iter().copied())
        });
    }
    value.windows(length).any(|window| {
        window
            .iter()
            .copied()
            .map(fold_unit)
            .eq(needle.encode_utf16().map(fold_unit))
    })
}

pub fn copy_units(value: &[u16]) -> Option<Vec<u16>> {
    let mut result = Vec::new();
    result.try_reserve_exact(value.len()).ok()?;
    result.extend_from_slice(value);
    Some(result)
}

/// Borrows validated UTF-16 units without copying.
///
/// # Safety
/// `pointer` must reference `length` initialized `u16` values and remain valid
/// for the returned borrow; `length` must not exceed `max_units`.
pub unsafe fn borrow_utf16_units<'a>(
    pointer: *const u16,
    length: u32,
    max_units: usize,
) -> Option<&'a [u16]> {
    let length = length as usize;
    if length > max_units {
        return None;
    }
    if length == 0 {
        return Some(&[]);
    }
    if pointer.is_null() || !pointer.is_aligned() {
        return None;
    }
    Some(std::slice::from_raw_parts(pointer, length))
}

/// Borrows a NUL-terminated UTF-16 string after validating its contents.
///
/// # Safety
/// `pointer` must reference a readable NUL-terminated buffer containing at most
/// `max_units` units before the terminator.
pub unsafe fn borrow_utf16_capped<'a>(pointer: *const u16, max_units: usize) -> Option<&'a [u16]> {
    if pointer.is_null() || !pointer.is_aligned() {
        return None;
    }
    let mut length = 0usize;
    let mut pending_high = None;
    while length < max_units {
        let unit = *pointer.add(length);
        if unit == 0 {
            return if pending_high.is_some() {
                None
            } else {
                Some(std::slice::from_raw_parts(pointer, length))
            };
        }
        if pending_high.is_some() {
            if !(0xdc00..=0xdfff).contains(&unit) {
                return None;
            }
            pending_high = None;
        } else if (0xdc00..=0xdfff).contains(&unit) {
            return None;
        } else if (0xd800..=0xdbff).contains(&unit) {
            pending_high = Some(unit);
        }
        length += 1;
    }
    None
}

pub fn is_letter_or_digit(u: u16) -> bool {
    LETTER_DIGIT
        .binary_search_by(|&(lo, hi)| {
            if u < lo {
                std::cmp::Ordering::Greater
            } else if u > hi {
                std::cmp::Ordering::Less
            } else {
                std::cmp::Ordering::Equal
            }
        })
        .is_ok()
}

fn units(s: &str) -> impl Iterator<Item = u16> + '_ {
    s.chars().flat_map(|c| {
        let mut buf = [0u16; 2];
        let n = c.encode_utf16(&mut buf).len();
        buf.into_iter().take(n)
    })
}

pub fn is_cs_whitespace_str(s: &str) -> bool {
    s.chars().all(is_cs_whitespace)
}

/// `string.IsNullOrWhiteSpace` read over the units a managed string is made of,
/// which is what a boundary crossing receives. A UTF-16 unit is the same code
/// point as the `char` the managed test is given, so a surrogate half is not
/// whitespace here either, and an empty text is blank - as `all` is vacuously
/// true and `IsNullOrWhiteSpace("")` is.
pub fn is_cs_whitespace_unit(unit: u16) -> bool {
    if unit < 0x80 {
        return matches!(unit, 0x09..=0x0d | 0x20);
    }
    char::from_u32(u32::from(unit)).is_some_and(is_cs_whitespace)
}

pub fn units_are_blank(units: &[u16]) -> bool {
    units.iter().copied().all(is_cs_whitespace_unit)
}

/// string.Equals(a, b, StringComparison.OrdinalIgnoreCase).
pub fn ordinal_eq(a: &str, b: &str) -> bool {
    if a.is_ascii() && b.is_ascii() {
        return a.eq_ignore_ascii_case(b);
    }
    let mut ia = units(a);
    let mut ib = units(b);
    loop {
        match (ia.next(), ib.next()) {
            (None, None) => return true,
            (Some(x), Some(y)) if fold_unit(x) == fold_unit(y) => {}
            _ => return false,
        }
    }
}

pub fn ordinal_eq_units(a: &[u16], b: &[u16]) -> bool {
    a.iter()
        .copied()
        .map(fold_unit)
        .eq(b.iter().copied().map(fold_unit))
}

pub fn ordinal_eq_units_str(a: &[u16], b: &str) -> bool {
    if b.is_ascii() {
        return a.len() == b.len()
            && a.iter()
                .copied()
                .zip(b.as_bytes().iter().copied())
                .all(|(unit, expected)| {
                    fold_unit(unit) == u16::from(expected.to_ascii_uppercase())
                });
    }
    a.iter().copied().map(fold_unit).eq(units(b).map(fold_unit))
}

pub fn eq_units_str(a: &[u16], b: &str) -> bool {
    a.iter().copied().eq(b.encode_utf16())
}

/// .NET Math.Round(value, digits) with MidpointRounding.ToEven. Scaling can
/// land on an exact .5 tie even when the original double is slightly above or
/// below the true decimal midpoint (0.05 stores above, 0.15 below); .NET
/// resolves those by the exact binary value. Compare the mantissa against the
/// odd/(2*10^digits) midpoint with integer arithmetic:
/// value = M * 2^(e-1075) vs (2n+1)/(2*10^d)
/// <=> M * 5^d * 2^(e-1074+d) vs (2n+1).
/// A fractional .5 after scaling forces e-1074+d < 0 and bounds both sides
/// well inside u128.
pub fn round_digits(value: f64, digits: u32) -> f64 {
    if !value.is_finite() {
        return value;
    }
    let scale = 10f64.powi(digits as i32);
    let scaled = value * scale;
    let mut rounded = scaled.round_ties_even();
    if (scaled - scaled.trunc()).abs() == 0.5 {
        let neg = value < 0.0;
        let av = value.abs();
        let bits = av.to_bits();
        let e = ((bits >> 52) & 0x7FF) as i32;
        let shift = e - 1074 + digits as i32;
        if e != 0 && shift < 0 {
            let m = (bits & 0xF_FFFF_FFFF_FFFF) | (1u64 << 52);
            let n = scaled.trunc().abs();
            let lhs = (m as u128) * 5u128.pow(digits);
            let odd = (2.0 * n + 1.0) as u128;
            let rhs = odd << (-shift);
            if lhs > rhs {
                rounded = n + 1.0;
            } else if lhs < rhs {
                rounded = n;
            } else {
                rounded = (n + 0.5).round_ties_even();
            }
            if neg {
                rounded = -rounded;
            }
        }
    }
    rounded / scale
}

/// DateTime.AddSeconds exactly as modern .NET (Core/5+ through 11) AddUnits:
/// split into truncated integral seconds and the fractional remainder, convert
/// each to ticks separately (both truncate toward zero), then sum. Sub-tick
/// precision and the integral/fractional double rounding are preserved.
pub fn add_seconds_ticks(ticks: i64, seconds: f64) -> i64 {
    let integral = seconds.trunc();
    let fractional = seconds - integral;
    let delta = (integral as i64) * 10_000_000 + (fractional * 10_000_000.0) as i64;
    ticks + delta
}

#[cfg(test)]
mod tests;
