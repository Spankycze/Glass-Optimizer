//! ASCII and ordinal case-insensitive UTF-16 matching helpers.

fn to_ascii_lower(unit: u16) -> u16 {
    if (b'A' as u16..=b'Z' as u16).contains(&unit) {
        unit + 32
    } else {
        unit
    }
}

pub(super) fn equals_ascii_ci_bytes(units: &[u16], ascii_lower: &[u8]) -> bool {
    if units.len() != ascii_lower.len() {
        return false;
    }
    units
        .iter()
        .zip(ascii_lower.iter())
        .all(|(&u, &b)| to_ascii_lower(u) == b as u16)
}

pub(super) fn equals_ordinal_ci(a: &[u16], b: &[u16]) -> Option<bool> {
    if a.len() != b.len() {
        return Some(false);
    }
    if a == b {
        return Some(true);
    }
    if a.iter().all(|&u| u < 0x0080) && b.iter().all(|&u| u < 0x0080) {
        return Some(
            a.iter()
                .zip(b.iter())
                .all(|(&x, &y)| to_ascii_lower(x) == to_ascii_lower(y)),
        );
    }
    None
}
