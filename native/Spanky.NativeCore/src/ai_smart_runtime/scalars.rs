//! AI Smart runtime arithmetic/state machine. C# owns records, dictionaries and I/O.
//! ABI v1: repr(C), doubles/i64/i32 only, DateTime ticks (Kind ignored).
//! No fast-math/FMA; min/max propagate NaN like System.Math. Status -3 is
//! DateTime.AddMinutes(5) overflow, -1 invalid ABI, 0 success (unless boolean).

use crate::net_semantics::round_digits;

use super::*;

pub(crate) fn min(a: f64, b: f64) -> f64 {
    if a.is_nan() || a < b || (a == b && a.is_sign_negative()) {
        a
    } else {
        b
    }
}

pub(crate) fn max(a: f64, b: f64) -> f64 {
    if a.is_nan() || a > b || (a == b && !a.is_sign_negative()) {
        a
    } else {
        b
    }
}

pub(crate) fn clamp(v: f64, lo: f64, hi: f64) -> f64 {
    if v < lo {
        lo
    } else if v > hi {
        hi
    } else {
        v
    }
}

pub(crate) fn ewma(current: f64, next: f64, alpha: f64) -> f64 {
    current + (next - current) * alpha
}

pub(crate) fn round_one(value: f64) -> f64 {
    if value.abs() >= 1e16 {
        value
    } else {
        round_digits(value, 1)
    }
}

pub(crate) fn deficit(target: i32, rpm: f64) -> bool {
    target >= 1000 && rpm > 100.0 && rpm < (target - 220) as f64
}

pub(crate) fn reset_confidence(s: &mut State) {
    s.confidence_workload = 0;
    s.stable_samples = 0;
    s.confidence_ticks = 0;
    s.confidence_kind = 0;
}

pub(crate) fn reset_trend(s: &mut State) {
    s.previous_present = 0;
    s.previous_temp = 0.0;
    s.previous_ticks = 0;
    s.previous_kind = 0;
    s.trend = 0.0;
}

pub(crate) fn reset_anomaly(s: &mut State) {
    s.anomaly = 0.0;
    s.anomaly_votes = 0;
    s.anomaly_ticks = 0;
    s.anomaly_kind = 0;
}

// None=0, Loading/Heavy=1, Gameplay=2, Menu/AFK=3, Light=4, Detected=5.

#[no_mangle]
pub extern "C" fn spanky_ai_smart_trend(delta: f64, seconds: f64) -> f64 {
    if !delta.is_finite() || !seconds.is_finite() || seconds <= 0.0 {
        0.0
    } else {
        clamp(delta / seconds, -3.0, 3.0)
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_smart_confidence_telemetry(
    sample: f64,
    hid: i32,
    temp: i32,
    power: i32,
    fresh: i32,
) -> f64 {
    let mut c = clamp(sample, 0.0, 100.0);
    if hid == 0 {
        c *= 0.55;
    }
    if temp == 0 {
        c *= 0.25;
    }
    if power == 0 {
        c *= 0.85;
    }
    if fresh == 0 {
        c *= 0.8;
    }
    clamp(c, 0.0, 100.0)
}

#[no_mangle]
pub extern "C" fn spanky_ai_smart_confidence_stability(
    value: f64,
    workload: i32,
    samples: i32,
) -> f64 {
    let c = clamp(value, 0.0, 100.0);
    if workload == 4 {
        return c;
    }
    if workload == 0 {
        return c * 0.75;
    }
    let factor = match samples {
        i32::MIN..=0 => 0.65,
        1 => 0.78,
        2 => 0.90,
        _ => 1.0,
    };
    clamp(c * factor, 0.0, 100.0)
}

pub(crate) fn not_above(v: f64, limit: f64) -> bool {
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

pub(crate) fn safe(v: f64, lo: f64, hi: f64, fallback: f64) -> f64 {
    if v.is_finite() && v >= lo && v <= hi {
        v
    } else {
        fallback
    }
}

pub(crate) fn valid(v: f64, lo: f64, hi: f64) -> bool {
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
