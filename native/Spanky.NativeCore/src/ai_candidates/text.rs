//! Bounded UTF-16 slices, ASCII probes and .NET Ordinal(IgnoreCase) folding.

use crate::net_semantics::fold_unit;

pub(super) unsafe fn text<'a>(ptr: *const u16, len: u32, limit: usize) -> Option<&'a [u16]> {
    if len as usize > limit || ptr.is_null() || !ptr.is_aligned() {
        return None;
    }
    Some(std::slice::from_raw_parts(ptr, len as usize))
}

pub(super) fn exact_ascii(value: &[u16], expected: &[u8]) -> bool {
    value.len() == expected.len() && value.iter().zip(expected).all(|(&a, &b)| a == b as u16)
}

pub(super) fn ascii_equal(value: &[u16], expected: &[u8]) -> bool {
    value.len() == expected.len()
        && value
            .iter()
            .zip(expected)
            .all(|(&a, &b)| a <= 0x7f && (a as u8).eq_ignore_ascii_case(&b))
}

pub(super) fn ascii_contains(value: &[u16], expected: &[u8]) -> bool {
    expected.is_empty()
        || value
            .windows(expected.len())
            .any(|w| ascii_equal(w, expected))
}

// OrdinalIgnoreCase is NOT char.ToUpperInvariant for U+0131/U+017F.
// Keep unpaired surrogates verbatim; fold supplementary scalar pairs together.
pub(super) fn ordinal_unit(value: &[u16], index: &mut usize) -> (u16, Option<u16>) {
    let unit = value[*index];
    *index += 1;
    if (0xd800..=0xdbff).contains(&unit) && *index < value.len() {
        let low = value[*index];
        if (0xdc00..=0xdfff).contains(&low) {
            *index += 1;
            let scalar = 0x10000 + (((unit as u32 - 0xd800) << 10) | (low as u32 - 0xdc00));
            if let Some(ch) = char::from_u32(scalar) {
                let mut upper = ch.to_uppercase();
                if let Some(first) = upper.next() {
                    if upper.next().is_none() && first as u32 >= 0x10000 {
                        let folded = first as u32 - 0x10000;
                        return (
                            0xd800 + (folded >> 10) as u16,
                            Some(0xdc00 + (folded & 0x3ff) as u16),
                        );
                    }
                }
            }
            return (unit, Some(low));
        }
    }
    (
        if matches!(unit, 0x0131 | 0x017f) {
            unit
        } else {
            fold_unit(unit)
        },
        None,
    )
}

pub(crate) fn ordinal_equal(left: &[u16], right: &[u16]) -> bool {
    if left.len() != right.len() {
        return false;
    }
    let (mut l, mut r) = (0, 0);
    while l < left.len() && r < right.len() {
        if ordinal_unit(left, &mut l) != ordinal_unit(right, &mut r) {
            return false;
        }
    }
    l == left.len() && r == right.len()
}
