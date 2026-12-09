//! Little-endian ASCII helpers for the UTF-16 texts the ABI passes in.

pub(super) fn to_ascii_lower(unit: u16) -> u16 {
    if (b'A' as u16..=b'Z' as u16).contains(&unit) {
        unit + 32
    } else {
        unit
    }
}

pub(super) fn is_ascii_whitespace(unit: u16) -> bool {
    matches!(unit, 0x0009..=0x000D | 0x0020)
}

pub(super) fn trim_ascii(units: &[u16]) -> &[u16] {
    let start = units
        .iter()
        .position(|&u| !is_ascii_whitespace(u))
        .unwrap_or(units.len());
    let end = units
        .iter()
        .rposition(|&u| !is_ascii_whitespace(u))
        .map_or(start, |pos| pos + 1);
    &units[start..end]
}

pub(super) fn equals_ascii_ignore_case(units: &[u16], needle: &str) -> bool {
    units.len() == needle.len()
        && units
            .iter()
            .zip(needle.bytes())
            .all(|(&u, b)| to_ascii_lower(u) == u16::from(b))
}

pub(super) fn starts_with_ascii_ignore_case(units: &[u16], prefix: &str) -> bool {
    units.len() >= prefix.len()
        && units[..prefix.len()]
            .iter()
            .zip(prefix.bytes())
            .all(|(&u, b)| to_ascii_lower(u) == u16::from(b))
}

pub(super) fn contains_ascii_ignore_case(haystack: &[u16], needle: &str) -> bool {
    let needle_bytes = needle.as_bytes();
    if needle_bytes.is_empty() {
        return true;
    }
    if haystack.len() < needle_bytes.len() {
        return false;
    }
    haystack.windows(needle_bytes.len()).any(|window| {
        window
            .iter()
            .zip(needle_bytes.iter())
            .all(|(&u, &b)| to_ascii_lower(u) == u16::from(b))
    })
}
