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

fn folded_units(s: &str) -> Vec<u16> {
    units(s).map(fold_unit).collect()
}

pub fn cs_trim(s: &str) -> &str {
    s.trim_matches(is_cs_whitespace)
}

pub fn is_cs_whitespace_str(s: &str) -> bool {
    s.chars().all(is_cs_whitespace)
}

/// `string.IsNullOrWhiteSpace` read over the units a managed string is made of,
/// which is what a boundary crossing receives. A UTF-16 unit is the same code
/// point as the `char` the managed test is given, so a surrogate half is not
/// whitespace here either, and an empty text is blank - as `all` is vacuously
/// true and `IsNullOrWhiteSpace("")` is.
pub fn units_are_blank(units: &[u16]) -> bool {
    units
        .iter()
        .all(|&unit| char::from_u32(u32::from(unit)).is_some_and(is_cs_whitespace))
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

/// string.StartsWith(prefix, StringComparison.OrdinalIgnoreCase).
pub fn ordinal_starts_with(s: &str, prefix: &str) -> bool {
    let mut ip = units(prefix);
    let mut is = units(s);
    loop {
        match ip.next() {
            None => return true,
            Some(p) => match is.next() {
                Some(c) if fold_unit(c) == fold_unit(p) => {}
                _ => return false,
            },
        }
    }
}

/// string.Contains(needle, StringComparison.OrdinalIgnoreCase).
pub fn ordinal_contains(s: &str, needle: &str) -> bool {
    let n = folded_units(needle);
    if n.is_empty() {
        return true;
    }
    let h = folded_units(s);
    h.windows(n.len()).any(|w| w == n.as_slice())
}

/// Reads a NUL-terminated UTF-16 string of at most `cap` units. Returns None
/// for a null pointer, an over-long/unterminated buffer, or invalid UTF-16.
pub unsafe fn read_utf16_capped(ptr: *const u16, cap: usize) -> Option<String> {
    if ptr.is_null() {
        return None;
    }
    let mut len = 0usize;
    while len < cap && *ptr.add(len) != 0 {
        len += 1;
    }
    if len == cap {
        return None;
    }
    String::from_utf16(std::slice::from_raw_parts(ptr, len)).ok()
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
