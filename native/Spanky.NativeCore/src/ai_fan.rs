//! AI fan/thermal decision core (NativeCore-only, fail-closed).
//!
//! Pure advisory and rate-limit decision logic ported 1:1 from the managed fan
//! policy layer. Sensor acquisition, fan writes and readback voting stay in the
//! C# facade; every bias, stabilization and averaging decision lives here.
//! Without the core the facade grants no AI bias (0), honors the clamped request
//! without stabilization (the same value as the non-AI branch), and reports no
//! readback average. Nullable temperature crosses the ABI as NaN == null.

use crate::net_semantics::{borrow_utf16_capped, eq_units_str, round_digits};

const MAX_TEXT_UNITS: usize = 256;
const MAX_RPM_CHANNELS: u32 = 4096;
const MIN_RPM: i32 = 1620;
// LianLiSlInfinityService.MaximumRpm
const MAX_RPM: i32 = 2100;

// AiWorkloadClass (Unknown=0, Idle=1, Background=2, Interactive=3, Game=4)
const WORKLOAD_IDLE: i32 = 1;
const WORKLOAD_BACKGROUND: i32 = 2;
const WORKLOAD_INTERACTIVE: i32 = 3;
const WORKLOAD_GAME: i32 = 4;

fn clamp_i32(value: i32, lo: i32, hi: i32) -> i32 {
    if value < lo {
        lo
    } else if value > hi {
        hi
    } else {
        value
    }
}

unsafe fn text<'a>(ptr: *const u16) -> Option<&'a [u16]> {
    if ptr.is_null() {
        return Some(&[]);
    }
    borrow_utf16_capped(ptr, MAX_TEXT_UNITS)
}

#[allow(clippy::too_many_arguments)]
pub(crate) fn fan_bias(
    temp: f64,
    predicted_temp10s: f64,
    power: f64,
    load: f64,
    trend: f64,
    anomaly: f64,
    game_phase: i32,
    confidence: f64,
    workload: i32,
) -> i32 {
    let mut thermal_bias = 0i32;
    if trend >= 1.0 {
        thermal_bias += 220;
    } else if trend >= 0.55 {
        thermal_bias += 140;
    } else if trend >= 0.25 {
        thermal_bias += 75;
    }

    if temp >= 78.0 {
        thermal_bias += 220;
    } else if temp >= 72.0 {
        thermal_bias += 130;
    } else if temp >= 68.0 {
        thermal_bias += 60;
    }

    if predicted_temp10s >= 70.0 {
        thermal_bias += 180;
    } else if predicted_temp10s >= 66.0 {
        thermal_bias += 100;
    } else if predicted_temp10s >= 63.0 {
        thermal_bias += 50;
    }

    let mut adaptive_bias = 0i32;
    if power >= 85.0 {
        adaptive_bias += 140;
    } else if power >= 70.0 {
        adaptive_bias += 80;
    }

    let mut load_bias = if load >= 70.0 {
        100
    } else if load >= 45.0 {
        50
    } else {
        0
    };
    if workload == WORKLOAD_BACKGROUND {
        load_bias = round_digits(load_bias as f64 * 0.35, 0) as i32;
    } else if workload == WORKLOAD_IDLE {
        load_bias = 0;
    }
    adaptive_bias += load_bias;

    if anomaly >= 75.0 {
        adaptive_bias += 180;
    } else if anomaly >= 50.0 {
        adaptive_bias += 90;
    }

    if game_phase == 1 {
        adaptive_bias += 100;
    } else if game_phase == 2 {
        adaptive_bias += 50;
    }

    if confidence < 45.0 {
        adaptive_bias = round_digits(adaptive_bias as f64 * 0.45, 0) as i32;
    } else if confidence < 70.0 {
        adaptive_bias = round_digits(adaptive_bias as f64 * 0.75, 0) as i32;
    }

    let mut bias = thermal_bias + adaptive_bias;
    if temp <= 58.0 && predicted_temp10s <= 58.5 && trend <= -0.35 && anomaly < 30.0 {
        bias -= 75;
    }
    clamp_i32(bias, -100, 520)
}

fn fan_target_stabilize(
    current_applied_rpm: i32,
    requested_rpm: i32,
    temp_c: f64,
    predicted_temp10s: f64,
    anomaly_score: f64,
    confidence: f64,
    workload: i32,
) -> i32 {
    let requested = clamp_i32(requested_rpm, MIN_RPM, MAX_RPM);
    if current_applied_rpm < 0 {
        return requested;
    }
    let current = clamp_i32(current_applied_rpm, MIN_RPM, MAX_RPM);

    let temp_present = !temp_c.is_nan();
    let emergency =
        (temp_present && temp_c >= 82.0) || predicted_temp10s >= 84.0 || anomaly_score >= 90.0;
    // Never rate-limit an urgent cooling increase.
    if emergency && requested > current {
        return requested;
    }

    let upward_step = if confidence < 45.0 {
        100
    } else if confidence < 70.0 {
        160
    } else {
        240
    };
    let mut downward_step = match workload {
        WORKLOAD_GAME => 90,
        WORKLOAD_INTERACTIVE => 110,
        WORKLOAD_BACKGROUND => 150,
        WORKLOAD_IDLE => 190,
        _ => 120,
    };

    let still_warm =
        (temp_present && temp_c >= 70.0) || predicted_temp10s >= 72.0 || anomaly_score >= 60.0;
    if still_warm {
        downward_step = downward_step.min(75);
    }

    let delta = requested - current;
    if delta > 0 {
        return requested.min(current + upward_step);
    }
    if delta < 0 {
        return requested.max(current - downward_step);
    }
    current
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_fan_bias_compute(
    temp: f64,
    predicted_temp10s: f64,
    power: f64,
    load: f64,
    trend: f64,
    anomaly: f64,
    game_phase: *const u16,
    confidence: f64,
    workload: i32,
) -> i32 {
    let phase = text(game_phase).unwrap_or_default();
    let phase = if eq_units_str(phase, "Loading/Heavy") {
        1
    } else if eq_units_str(phase, "Gameplay") {
        2
    } else {
        0
    };
    fan_bias(
        temp,
        predicted_temp10s,
        power,
        load,
        trend,
        anomaly,
        phase,
        confidence,
        workload,
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_fan_target_stabilize(
    current_applied_rpm: i32,
    requested_rpm: i32,
    temp_c: f64,
    predicted_temp10s: f64,
    anomaly_score: f64,
    confidence: f64,
    workload: i32,
) -> i32 {
    fan_target_stabilize(
        current_applied_rpm,
        requested_rpm,
        temp_c,
        predicted_temp10s,
        anomaly_score,
        confidence,
        workload,
    )
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_fan_rpm_try_average_active(
    rpms: *const i32,
    count: u32,
    out_average: *mut f64,
) -> i32 {
    if out_average.is_null() {
        return 0;
    }
    *out_average = 0.0;
    if rpms.is_null() || count == 0 || count > MAX_RPM_CHANNELS {
        return 0;
    }
    let slice = std::slice::from_raw_parts(rpms, count as usize);
    let mut sum = 0i64;
    let mut active = 0i64;
    for &rpm in slice {
        if rpm <= 100 {
            continue;
        }
        sum += rpm as i64;
        active += 1;
    }
    if active == 0 {
        return 0;
    }
    *out_average = sum as f64 / active as f64;
    1
}
