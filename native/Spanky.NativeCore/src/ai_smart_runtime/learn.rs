//! Baseline learning and sanitization: EWMA model updates, global/workload
//! rollback guards and persisted-model acceptance.

use super::scalars::ewma;
use super::Baseline;

const FIVE_MINUTES: i64 = 3_000_000_000;
const MAX_DATE: i64 = 3_155_378_975_999_999_999;

#[no_mangle]
pub extern "C" fn spanky_ai_smart_baseline_eligible(samples: i32, updated: i64, now: i64) -> i32 {
    i32::from(samples >= 20 && updated != 0 && now >= updated && now - updated <= 6_048_000_000_000)
}

fn learn(b: Baseline, present: bool, sample: Baseline, global: bool) -> Baseline {
    if !present
        || (if global {
            b.samples == 0
        } else {
            b.samples <= 0
        })
    {
        return Baseline {
            samples: 1,
            rpm: if sample.rpm > 100.0 {
                sample.rpm
            } else {
                1620.0
            },
            clock: if sample.clock > 100.0 {
                sample.clock
            } else {
                2800.0
            },
            ..sample
        };
    }
    let alpha = if b.samples < 50 { 0.10 } else { 0.025 };
    Baseline {
        samples: 500000.min(b.samples.wrapping_add(1)),
        temp: ewma(b.temp, sample.temp, alpha),
        power: ewma(b.power, sample.power, alpha),
        load: ewma(b.load, sample.load, alpha),
        rpm: if sample.rpm > 100.0 {
            ewma(b.rpm, sample.rpm, alpha)
        } else {
            b.rpm
        },
        clock: if sample.clock > 100.0 {
            ewma(b.clock, sample.clock, alpha)
        } else {
            b.clock
        },
        updated: sample.updated,
        reserved: 0,
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_smart_learn(
    current: *const Baseline,
    present: i32,
    sample: *const Baseline,
    result: *mut Baseline,
) {
    *result = learn(*current, present != 0, *sample, false);
}

// .NET `!(v > limit)` also admits NaN, so an unread sample falls back
// to the global baseline instead of poisoning the workload model.
fn not_above(v: f64, limit: f64) -> bool {
    v.partial_cmp(&limit).is_none_or(|order| order.is_le())
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_smart_model_update(
    global: *mut Baseline,
    workload: *mut Baseline,
    workload_present: i32,
    sample: *const Baseline,
) {
    *global = learn(*global, true, *sample, true);
    let mut s = *sample;
    if not_above(s.rpm, 100.0) {
        s.rpm = (*global).rpm;
    }
    if not_above(s.clock, 100.0) {
        s.clock = (*global).clock;
    }
    *workload = learn(*workload, workload_present != 0, s, false);
}

fn safe(v: f64, lo: f64, hi: f64, fallback: f64) -> f64 {
    if v.is_finite() && v >= lo && v <= hi {
        v
    } else {
        fallback
    }
}
fn valid(v: f64, lo: f64, hi: f64) -> bool {
    v.is_finite() && v >= lo && v <= hi
}

// Global: 1=accepted; workload: 0=drop, 1=accepted. -3 only at the exact
// short-circuit point where original now.AddMinutes(5) was evaluated.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_smart_sanitize(
    b: *mut Baseline,
    workload: i32,
    present: i32,
    now: i64,
) -> i32 {
    let b = &mut *b;
    if workload != 0 && (present == 0 || b.samples <= 0 || b.updated == 0) {
        return 0;
    }
    if b.updated != 0 {
        if now > MAX_DATE - FIVE_MINUTES {
            return -3;
        }
        if b.updated > now + FIVE_MINUTES {
            if workload != 0 {
                return 0;
            }
            b.updated = 0;
        }
    }
    if workload != 0 {
        if !valid(b.temp, 5.0, 120.0)
            || !valid(b.power, 0.0, 300.0)
            || !valid(b.load, 0.0, 100.0)
            || !valid(b.rpm, 0.0, 5000.0)
            || !valid(b.clock, 100.0, 8000.0)
        {
            return 0;
        }
        b.samples = b.samples.clamp(1, 500000);
    } else {
        b.samples = b.samples.clamp(0, 500000);
        b.temp = safe(b.temp, 5.0, 120.0, 55.0);
        b.power = safe(b.power, 0.0, 300.0, 55.0);
        b.load = safe(b.load, 0.0, 100.0, 20.0);
        b.rpm = safe(b.rpm, 0.0, 5000.0, 1620.0);
        b.clock = safe(b.clock, 100.0, 8000.0, 2800.0);
    }
    1
}
