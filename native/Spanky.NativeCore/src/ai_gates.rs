//! AI admission / cadence gates (NativeCore-only, fail-closed).
//!
//! Pure EPP window-retry, monotonic tweak-timing and logical-core pressure
//! streak logic ported 1:1 from the managed policies. Counter acquisition,
//! PDH provider registration and the functional smoke harness stay in C#.
//! Without the core every gate fails closed (no retry, no elapsed admission,
//! no queue, no pressure streak).

use crate::net_semantics::{borrow_utf16_capped, eq_units_str};

const MAX_TEXT_UNITS: usize = 256;
const MAX_RETRIES_PER_PHASE: i32 = 2;
const MAX_RETRIES_PER_TRIAL: i32 = 3;
const MINIMUM_PEAK_PERCENT: f64 = 92.0;
const MAXIMUM_OVERALL_PERCENT: f64 = 74.9;
const REQUIRED_CONSECUTIVE_SAMPLES: i32 = 3;

fn smart_learning_interval(query: u32, workload: i32) -> i64 {
    let seconds = match query {
        0 => match workload {
            3 | 4 => 5,
            2 => 8,
            _ => 10,
        },
        1 => match workload {
            4 => 300,
            1 | 2 => 60,
            _ => 120,
        },
        _ => return -1,
    };
    seconds * 10_000_000
}

#[no_mangle]
pub extern "C" fn spanky_ai_smart_learning_due(
    query: u32,
    dirty: u8,
    last: i64,
    last_workload: i32,
    workload: i32,
    now: i64,
) -> i32 {
    let interval = smart_learning_interval(query, workload);
    if interval < 0 || dirty > 1 {
        return -1;
    }
    if query == 1 && dirty == 0 {
        return 0;
    }
    i32::from(
        last == 0
            || (query == 0 && last_workload != workload)
            || now < last
            || now.saturating_sub(last) >= interval,
    )
}

fn has_elapsed(since: i64, now: i64, frequency: i64, required_seconds: f64) -> bool {
    if since <= 0 || now < since || frequency <= 0 || required_seconds < 0.0 {
        return false;
    }
    (now as f64 - since as f64) / frequency as f64 >= required_seconds
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_epp_window_can_retry(
    window_blocker: *const u16,
    previous_phase_retries: i32,
    previous_trial_retries: i32,
) -> i32 {
    let recoverable = match borrow_utf16_capped(window_blocker, MAX_TEXT_UNITS) {
        Some(blocker) => {
            eq_units_str(blocker, "Measurements too noisy")
                || eq_units_str(blocker, "Insufficient observation window")
                || eq_units_str(blocker, "Duplicate/out-of-order/gapped measurements")
                // Přepnutí aplikace uvnitř okna okno znehodnotí, ale neznehodnotí
                // celý pokus: stále měříme ve stejné fázi a se stejnou hodnotou
                // EPP. Bez opakování by i ten nejkratší Alt-Tab zahodil celou
                // A/B/A a učení se na reálném stroji neskončilo nikdy.
                || eq_units_str(blocker, "Workload changed within window")
        }
        None => false,
    };
    i32::from(
        recoverable
            && (0..MAX_RETRIES_PER_PHASE).contains(&previous_phase_retries)
            && (0..MAX_RETRIES_PER_TRIAL).contains(&previous_trial_retries),
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_tweak_has_elapsed(
    since: i64,
    now: i64,
    frequency: i64,
    required_seconds: f64,
) -> i32 {
    i32::from(has_elapsed(since, now, frequency, required_seconds))
}

#[no_mangle]
pub extern "C" fn spanky_ai_tweak_may_queue(last: i64, now: i64, frequency: i64) -> i32 {
    if last == 0 {
        i32::from(now > 0 && frequency > 0)
    } else {
        i32::from(has_elapsed(last, now, frequency, 5.0))
    }
}


#[no_mangle]
pub extern "C" fn spanky_ai_logical_core_next_streak(
    previous: i32,
    peak_percent: f64,
    overall_cpu_percent: f64,
) -> i32 {
    // NaN == null: an absent or corrupt peak is not a busy logical core.
    if !peak_percent.is_finite()
        || !overall_cpu_percent.is_finite()
        || peak_percent < MINIMUM_PEAK_PERCENT
        || peak_percent > 100.0
        || overall_cpu_percent < 0.0
        || overall_cpu_percent > MAXIMUM_OVERALL_PERCENT
    {
        return 0;
    }
    REQUIRED_CONSECUTIVE_SAMPLES.min(previous.max(0).wrapping_add(1))
}

#[no_mangle]
pub extern "C" fn spanky_ai_logical_core_is_sustained(streak: i32) -> i32 {
    i32::from(streak >= REQUIRED_CONSECUTIVE_SAMPLES)
}

#[cfg(test)]
mod tests;
