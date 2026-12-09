//! EPP (Energy Performance Preference) trial guards: preflight, opportunity,
//! timing, activation, early abort, approval and identity.

use super::epp_evidence::{epp_cooldown, epp_exact, epp_failure, epp_text, epp_verified};
use super::samples::{sample_blocker, samples, workload_equal};
use super::{EppApproval, PerformanceSample, TICKS_PER_SECOND};

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_epp_preflight(
    first: *const PerformanceSample,
    first_kind: u8,
    second: *const PerformanceSample,
    second_kind: u8,
    monotonic: u8,
) -> i32 {
    if first_kind > 2 || second_kind > 2 || monotonic > 1 {
        return -1;
    }
    let (Some(first), Some(second)) = (samples(first, 1), samples(second, 1)) else {
        return -1;
    };
    let (first, second) = (&first[0], &second[0]);
    if sample_blocker(first) != 0
        || sample_blocker(second) != 0
        || first_kind != 1
        || second_kind != 1
    {
        return 0;
    }
    if monotonic == 0 {
        const MAX_DATE: i64 = 3_155_378_975_999_999_999;
        if first.ticks > MAX_DATE - 50_000_000 {
            return -3;
        }
        if second.ticks < first.ticks + 50_000_000 {
            return 0;
        }
        if first.ticks > MAX_DATE - 350_000_000 {
            return -3;
        }
        if second.ticks > first.ticks + 350_000_000 {
            return 0;
        }
    }
    i32::from(
        workload_equal(first, second)
            && (second.foreground - first.foreground).abs() <= 1.0_f64.max(first.foreground * 0.20)
            && (second.cpu - first.cpu).abs() <= 4.0_f64.max(first.cpu * 0.25)
            && (second.fixed_work - first.fixed_work).abs()
                <= 0.15_f64.max(first.fixed_work * 0.15),
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_epp_opportunity_timing(
    query: u32,
    first: i64,
    now: i64,
    frequency: i64,
    desired: u8,
    actual: u8,
    first_kind: u8,
    now_kind: u8,
) -> i32 {
    if desired > 1 || actual > 1 || first_kind > 2 || now_kind > 2 {
        return -1;
    }
    let elapsed = (now as f64 - first as f64) / frequency as f64;
    match query {
        0 => {
            i32::from(first > 0 && frequency > 0 && now >= first && (5.0..=35.0).contains(&elapsed))
        }
        1 => i32::from(now > 0 && first >= 0 && (first == 0 || now >= first)),
        2 => i32::from(
            desired == 1
                && actual == 1
                && first > 0
                && frequency > 0
                && now >= first
                && elapsed >= 15.0,
        ),
        3 => i32::from(
            desired == 1
                && actual == 1
                && first_kind == 1
                && now_kind == 1
                && first != 0
                && now >= first
                && (now as i128 - first as i128) >= 150_000_000,
        ),
        _ => -1,
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_epp_preflight_deadline(
    current: i64,
    frequency: i64,
    delay_ticks: i64,
) -> i64 {
    if current > 0 && frequency > 0 && delay_ticks > 0 {
        let offset = delay_ticks as f64 / 10_000_000.0 * frequency as f64;
        if offset < (i64::MAX - current) as f64 {
            return current.wrapping_add(offset.ceil() as i64);
        }
    }
    i64::MAX
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_epp_preflight_delay(
    valid: u8,
    cpu: f64,
    reason: *const u16,
    reason_len: i32,
) -> i32 {
    if valid > 1 {
        return -1;
    }
    let Some(reason) = epp_text(reason, reason_len) else {
        return -1;
    };
    if valid == 0
        && cpu.is_nan()
        && epp_exact(
            reason,
            b"Native CPU counters require a fresh comparable sample",
        )
    {
        5
    } else {
        60
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_epp_opportunity(
    query: u32,
    flags: u32,
    cpu: f64,
    temperature: f64,
) -> i32 {
    if flags & !0x1ff != 0 {
        return -1;
    }
    let enabled = flags & 1 != 0;
    let balanced = flags & 2 != 0;
    let game = flags & 4 != 0;
    let idle = flags & 8 != 0;
    let scheme = flags & 16 != 0;
    let stable = flags & 32 != 0;
    let cooldown = flags & 64 != 0;
    let trial = flags & 128 != 0;
    let has_temperature = flags & 256 != 0;
    if query == 1 {
        return i32::from(
            enabled
                && balanced
                && !game
                && !idle
                && scheme
                && cpu.is_finite()
                && (3.0..=35.0).contains(&cpu)
                && has_temperature
                && temperature < 70.0
                && crate::ai_power::spanky_ai_power_usable_cpu_temperature(temperature) == 1,
        );
    }
    if query != 0 {
        return -1;
    }
    if !scheme {
        1
    } else if !enabled {
        2
    } else if game {
        3
    } else if !balanced {
        4
    } else if idle {
        5
    } else if !cpu.is_finite() || !(3.0..=35.0).contains(&cpu) {
        6
    } else if !has_temperature || !temperature.is_finite() || temperature >= 70.0 {
        7
    } else if trial {
        8
    } else if cooldown {
        9
    } else if !stable {
        10
    } else {
        0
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
