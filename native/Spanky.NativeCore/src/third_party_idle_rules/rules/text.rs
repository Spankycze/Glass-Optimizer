//! Pure eligibility, budget, cadence, telemetry-validation, startup-identity,
//! and journal-stamp rules for `AiThirdPartyIdleAutomationService` (`.cs`,
//! `.Part03.cs`, `.Part06.cs`, `.Part11.cs`) — Wave 11c, ABI `0x000D8F00`.

use super::super::*;

pub(crate) fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

pub(crate) fn valid_ticks(value: i64) -> bool {
    (0..=MAX_DATE_TICKS).contains(&value)
}

pub(crate) fn to_ascii_lower(unit: u16) -> u16 {
    if (b'A' as u16..=b'Z' as u16).contains(&unit) {
        unit + 32
    } else {
        unit
    }
}

pub(crate) fn equals_ascii_ci_bytes(units: &[u16], ascii_lower: &[u8]) -> bool {
    if units.len() != ascii_lower.len() {
        return false;
    }
    units
        .iter()
        .zip(ascii_lower.iter())
        .all(|(&u, &b)| to_ascii_lower(u) == b as u16)
}

pub(crate) fn equals_ordinal_ci(a: &[u16], b: &[u16]) -> Option<bool> {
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

pub(crate) fn view_name_ascii(view: i32) -> Option<&'static [u8]> {
    match view {
        REGISTRY_VIEW_DEFAULT => Some(b"Default"),
        REGISTRY_VIEW_64 => Some(b"Registry64"),
        REGISTRY_VIEW_32 => Some(b"Registry32"),
        _ => None,
    }
}

pub(crate) fn build_expected_startup_id_units(
    view_ascii: &[u8],
    run_path: &[u16],
    disabled_suffix: bool,
    name: &[u16],
) -> Vec<u16> {
    let prefix = b"CurrentUser|";
    let suffix = if disabled_suffix {
        b"\\SpankyhoDisabled" as &[u8]
    } else {
        b"" as &[u8]
    };
    let cap = prefix.len() + view_ascii.len() + 1 + run_path.len() + suffix.len() + 1 + name.len();
    let mut out = Vec::with_capacity(cap);
    for &b in prefix {
        out.push(b as u16);
    }
    for &b in view_ascii {
        out.push(b as u16);
    }
    out.push(b'|' as u16);
    out.extend_from_slice(run_path);
    for &b in suffix {
        out.push(b as u16);
    }
    out.push(b'|' as u16);
    out.extend_from_slice(name);
    out
}
