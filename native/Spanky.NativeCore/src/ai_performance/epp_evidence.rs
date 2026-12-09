//! EPP evidence text predicates: verdict shape, interruption cooldown and the
//! verified-improvement format the managed callers produce.

pub(super) unsafe fn epp_text<'a>(value: *const u16, length: i32) -> Option<&'a [u16]> {
    if length == -1 || length == 0 {
        return Some(&[]);
    }
    if !(0..=1_048_576).contains(&length) || value.is_null() || !value.is_aligned() {
        return None;
    }
    Some(std::slice::from_raw_parts(value, length as usize))
}

pub(super) fn epp_exact(value: &[u16], expected: &[u8]) -> bool {
    value.len() == expected.len() && value.iter().zip(expected).all(|(&a, &b)| a == b as u16)
}

pub(super) fn epp_prefix(value: &[u16], prefix: &[u8]) -> bool {
    value.len() >= prefix.len() && epp_exact(&value[..prefix.len()], prefix)
}

pub(super) fn epp_failure(value: &[u16]) -> bool {
    value.windows(7).any(|part| {
        part.iter()
            .zip(b"failure")
            .all(|(&a, b)| a <= 127 && (a as u8).eq_ignore_ascii_case(b))
    })
}

fn epp_inconclusive(value: &[u16]) -> bool {
    [
        b"Reference CPU/workload changed".as_slice(),
        b"Reference memory/workload changed",
        b"Workload changed; reduced activity is not a gain",
        b"Foreground workload changed; lower activity is not proof of productivity",
        b"Original-state reference did not recover baseline; inconclusive",
        b"Temperature changed; inconclusive",
        b"Temperature changed between A/B/A windows; inconclusive",
        b"Reference scheduler-delay changed; inconclusive",
    ]
    .iter()
    .any(|reason| epp_exact(value, reason))
}

fn epp_inconclusive_evidence(value: &[u16]) -> bool {
    const PREFIX: &[u8] = b"Trial inconclusive: ";
    epp_inconclusive(value)
        || (epp_prefix(value, PREFIX) && epp_inconclusive(&value[PREFIX.len()..]))
}

pub(super) fn epp_cooldown(value: &[u16]) -> i32 {
    if epp_inconclusive_evidence(value) {
        1200
    } else if epp_prefix(value, b"Trial interrupted early: ") {
        if epp_failure(value) {
            3600
        } else {
            300
        }
    } else if epp_prefix(value, b"Trial interrupted:") {
        if epp_failure(value) {
            3600
        } else {
            1200
        }
    } else {
        86400
    }
}

fn parse_epp_number(number: &[u16]) -> Option<f64> {
    if number.len() <= 64 {
        let mut bytes = [0u8; 64];
        for (index, &unit) in number.iter().enumerate() {
            if unit > 127 {
                return None;
            }
            bytes[index] = if unit == u16::from(b',') {
                b'.'
            } else {
                unit as u8
            };
        }
        return std::str::from_utf8(&bytes[..number.len()])
            .ok()?
            .parse()
            .ok();
    }
    let mut numeric = String::with_capacity(number.len());
    for &unit in number {
        if unit > 127 {
            return None;
        }
        numeric.push(if unit == u16::from(b',') {
            '.'
        } else {
            unit as u8 as char
        });
    }
    numeric.parse().ok()
}

pub(super) fn epp_verified(value: &[u16]) -> bool {
    const PREFIX: &[u8] = b"A/B/A fixed-work improvement ";
    const SUFFIX: &[u8] = b"% with stable workload; memory/scheduler guards passed";
    if value.len() < PREFIX.len() + SUFFIX.len()
        || !epp_prefix(value, PREFIX)
        || !epp_exact(&value[value.len() - SUFFIX.len()..], SUFFIX)
    {
        return false;
    }
    let mut number = &value[PREFIX.len()..value.len() - SUFFIX.len()];
    while number.last() == Some(&0) {
        number = &number[..number.len() - 1];
    }
    let white = |c: &u16| *c == 32 || (9..=13).contains(c);
    while number.first().is_some_and(white) {
        number = &number[1..];
    }
    while number.last().is_some_and(white) {
        number = &number[..number.len() - 1];
    }
    if number.is_empty() {
        return false;
    }
    // The two .NET cultures permit one decimal separator, never a mixed pair.
    if number.contains(&u16::from(b',')) && number.contains(&u16::from(b'.')) {
        return false;
    }
    parse_epp_number(number).is_some_and(|v| v.is_finite() && (10.0..100.0).contains(&v))
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_epp_evidence(query: u32, value: *const u16, length: i32) -> i32 {
    let Some(value) = epp_text(value, length) else {
        return -1;
    };
    match query {
        0 => i32::from(epp_inconclusive(value)),
        1 => i32::from(epp_inconclusive_evidence(value)),
        2 => epp_cooldown(value),
        3 => i32::from(epp_verified(value)),
        4 => i32::from(epp_exact(
            value,
            b"Native process sampler busy; stale queued read skipped",
        )),
        5 => i32::from(
            epp_prefix(value, b"Trial interrupted:")
                || epp_prefix(value, b"Trial interrupted early:"),
        ),
        _ => -1,
    }
}
