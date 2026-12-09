//! Pure scalar math and single-value recommendation primitives.

use crate::net_semantics::round_digits;

pub(super) fn min(a: f64, b: f64) -> f64 {
    if a.is_nan() || a < b || (a == b && a.is_sign_negative()) {
        a
    } else {
        b
    }
}
pub(super) fn max(a: f64, b: f64) -> f64 {
    if a.is_nan() || a > b || (a == b && !a.is_sign_negative()) {
        a
    } else {
        b
    }
}
pub(super) fn clamp(v: f64, lo: f64, hi: f64) -> f64 {
    if v < lo {
        lo
    } else if v > hi {
        hi
    } else {
        v
    }
}
pub(super) fn ewma(current: f64, next: f64, alpha: f64) -> f64 {
    current + (next - current) * alpha
}
pub(super) fn round_one(value: f64) -> f64 {
    if value.abs() >= 1e16 {
        value
    } else {
        round_digits(value, 1)
    }
}
pub(super) fn deficit(target: i32, rpm: f64) -> bool {
    target >= 1000 && rpm > 100.0 && rpm < (target - 220) as f64
}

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

#[no_mangle]
pub extern "C" fn spanky_ai_smart_adjust_target(
    base: i32,
    enabled: i32,
    bias: i32,
    anomaly: f64,
    maximum: i32,
) -> i32 {
    let mut target = base as i64;
    if enabled != 0 {
        target += bias as i64;
        if anomaly >= 85.0 {
            target = target.max(1950);
        }
    }
    target.clamp(1620, maximum as i64) as i32
}

#[no_mangle]
pub extern "C" fn spanky_ai_smart_direction(trend: f64) -> i32 {
    if trend >= 0.7 {
        1
    } else if trend >= 0.2 {
        2
    } else if trend <= -0.5 {
        3
    } else {
        0
    }
}
