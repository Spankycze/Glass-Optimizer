use super::epp_evidence::{epp_exact, epp_text};
use super::sampling::{sample_blocker, samples, workload_equal, PerformanceSample};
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
