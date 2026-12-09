use super::*;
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

pub(super) fn epp_inconclusive(value: &[u16]) -> bool {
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

pub(super) fn epp_inconclusive_evidence(value: &[u16]) -> bool {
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

pub(super) fn parse_epp_number(number: &[u16]) -> Option<f64> {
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

#[no_mangle]
pub extern "C" fn spanky_ai_epp_timing(query: u32, previous: i64, now: i64, frequency: i64) -> i32 {
    match query {
        0 => i32::from(
            previous <= 0
                || frequency <= 0
                || now < previous
                || (now as f64 - previous as f64) / frequency as f64 > 360.0,
        ),
        1 => i32::from(
            frequency > 0
                && now >= 0
                && (previous <= 0
                    || (now >= previous
                        && (now as f64 - previous as f64) / frequency as f64 >= 5.0)),
        ),
        _ => -1,
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_epp_activate(statistical: u8, thermal: u8, persisted: u8) -> i32 {
    if statistical > 1 || thermal > 1 || persisted > 1 {
        return -1;
    }
    i32::from(statistical == 1 && thermal == 1 && persisted == 1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_epp_thermal(baseline: f64, candidate: f64, reference: f64) -> i32 {
    i32::from(
        !baseline.is_nan() && !reference.is_nan() && candidate <= baseline.min(reference) + 3.0,
    )
}

pub(super) fn epp_plausible(checked: i64, now: i64) -> i32 {
    const MAX_DATE: i64 = 3_155_378_975_999_999_999;
    const FIVE_MINUTES: i64 = 3_000_000_000;
    if !(0..=MAX_DATE).contains(&checked) || !(0..=MAX_DATE).contains(&now) {
        return -1;
    }
    if checked == 0 {
        return 0;
    }
    if now > MAX_DATE - FIVE_MINUTES {
        return -3;
    }
    i32::from(checked <= now + FIVE_MINUTES)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_epp_time(
    query: u32,
    checked: i64,
    now: i64,
    evidence: *const u16,
    evidence_len: i32,
) -> i32 {
    let plausible = epp_plausible(checked, now);
    if query == 0 || plausible != 1 {
        return plausible;
    }
    if query != 1 {
        return -1;
    }
    let Some(evidence) = epp_text(evidence, evidence_len) else {
        return -1;
    };
    i32::from(now - checked < i64::from(epp_cooldown(evidence)) * TICKS_PER_SECOND)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_epp_early_abort(
    phase: *const u16,
    phase_len: i32,
    baseline: i32,
    candidate: i32,
    reference: i32,
    reason: *const u16,
    reason_len: i32,
) -> i32 {
    let (Some(phase), Some(reason)) = (epp_text(phase, phase_len), epp_text(reason, reason_len))
    else {
        return -1;
    };
    if baseline < 0 || candidate < 0 || reference < 0 {
        return -1;
    }
    i32::from(
        epp_exact(phase, b"A1")
            && baseline < 6
            && candidate == 0
            && reference == 0
            && !epp_failure(reason),
    )
}

#[repr(C)]
pub struct EppApproval {
    pub(super) plan: *const u16,
    pub(super) current_plan: *const u16,
    pub(super) cpu: *const u16,
    pub(super) plan_len: i32,
    pub(super) current_plan_len: i32,
    pub(super) cpu_len: i32,
    pub(super) epp: i32,
    pub(super) build: i32,
    pub(super) current_build: i32,
    pub(super) checked: i64,
    pub(super) now: i64,
}

// Managed RustNativeCore.EppApproval mirrors this layout field by field.

const _: () = assert!(std::mem::size_of::<EppApproval>() == 64);

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_epp_approval(value: *const EppApproval) -> i32 {
    if value.is_null() || !value.is_aligned() {
        return -1;
    }
    let value = &*value;
    if value.epp != 12 || value.build != value.current_build {
        return 0;
    }
    let time = epp_plausible(value.checked, value.now);
    if time != 1 {
        return time;
    }
    let (Some(plan), Some(current), Some(cpu)) = (
        epp_text(value.plan, value.plan_len),
        epp_text(value.current_plan, value.current_plan_len),
        epp_text(value.cpu, value.cpu_len),
    ) else {
        return -1;
    };
    i32::from(
        (value.plan_len == -1) == (value.current_plan_len == -1)
            && crate::ai_candidates::ordinal_equal(plan, current)
            && !cpu.iter().all(|&c| {
                char::from_u32(c as u32).is_some_and(crate::net_semantics::is_cs_whitespace)
            }),
    )
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_epp_identity(
    cpu: *const u16,
    cpu_len: i32,
    current: *const u16,
    current_len: i32,
    evidence: *const u16,
    evidence_len: i32,
) -> i32 {
    let (Some(cpu), Some(current), Some(evidence)) = (
        epp_text(cpu, cpu_len),
        epp_text(current, current_len),
        epp_text(evidence, evidence_len),
    ) else {
        return -1;
    };
    i32::from((cpu_len == -1) == (current_len == -1) && cpu == current && epp_verified(evidence))
}
