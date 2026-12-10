use super::*;

pub(super) fn clamp_i32(value: i32, lo: i32, hi: i32) -> i32 {
    if value < lo {
        lo
    } else if value > hi {
        hi
    } else {
        value
    }
}

pub(super) unsafe fn text<'a>(ptr: *const u16) -> Option<&'a [u16]> {
    if ptr.is_null() {
        return Some(&[]);
    }
    borrow_utf16_capped(ptr, MAX_TEXT_UNITS)
}

/// The bonus of the first band whose threshold the value reaches.
pub(super) fn band_bias(value: f64, bands: &[(f64, i32)]) -> i32 {
    bands
        .iter()
        .find(|(threshold, _)| value >= *threshold)
        .map_or(0, |(_, bias)| *bias)
}

/// Heat the trend, the current temperature and the forecast each add.
pub(super) fn thermal_bias(temp: f64, predicted_temp10s: f64, trend: f64) -> i32 {
    band_bias(trend, TREND_BANDS)
        + band_bias(temp, TEMPERATURE_BANDS)
        + band_bias(predicted_temp10s, PREDICTED_BANDS)
}

/// Load bias, damped while the machine works in the background and dropped
/// while it is idle.
pub(super) fn load_bias(load: f64, workload: i32) -> i32 {
    if workload == WORKLOAD_IDLE {
        return 0;
    }
    let bias = band_bias(load, LOAD_BANDS);
    if workload == WORKLOAD_BACKGROUND {
        return round_digits(f64::from(bias) * 0.35, 0) as i32;
    }
    bias
}

pub(super) fn game_bias(game_phase: i32) -> i32 {
    match game_phase {
        1 => 100,
        2 => 50,
        _ => 0,
    }
}

/// An unconfident decision is scaled back rather than dropped.
pub(super) fn scale_by_confidence(bias: i32, confidence: f64) -> i32 {
    let factor = if confidence < 45.0 {
        0.45
    } else if confidence < 70.0 {
        0.75
    } else {
        return bias;
    };
    round_digits(f64::from(bias) * factor, 0) as i32
}

pub(super) fn adaptive_bias(
    power: f64,
    load: f64,
    anomaly: f64,
    game_phase: i32,
    confidence: f64,
    workload: i32,
) -> i32 {
    let bias = band_bias(power, POWER_BANDS)
        + load_bias(load, workload)
        + band_bias(anomaly, ANOMALY_BANDS)
        + game_bias(game_phase);
    scale_by_confidence(bias, confidence)
}

/// A cool machine that is still cooling down earns a small credit.
pub(super) fn cooling_credit(temp: f64, predicted_temp10s: f64, trend: f64, anomaly: f64) -> i32 {
    if temp <= 58.0 && predicted_temp10s <= 58.5 && trend <= -0.35 && anomaly < 30.0 {
        return -75;
    }
    0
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
    let heat = thermal_bias(temp, predicted_temp10s, trend);
    let adaptive = adaptive_bias(power, load, anomaly, game_phase, confidence, workload);
    let credit = cooling_credit(temp, predicted_temp10s, trend, anomaly);
    clamp_i32(heat + adaptive + credit, -100, 520)
}

pub(super) fn temperature_is_present(temp_c: f64) -> bool {
    !temp_c.is_nan()
}

/// Heat that must never be rate-limited on the way up.
pub(super) fn is_emergency(temp_c: f64, predicted_temp10s: f64, anomaly_score: f64) -> bool {
    (temperature_is_present(temp_c) && temp_c >= EMERGENCY_TEMPERATURE_C)
        || predicted_temp10s >= EMERGENCY_PREDICTED_C
        || anomaly_score >= EMERGENCY_ANOMALY
}

/// Heat that still needs a quick response on the way down.
pub(super) fn is_still_warm(temp_c: f64, predicted_temp10s: f64, anomaly_score: f64) -> bool {
    (temperature_is_present(temp_c) && temp_c >= WARM_TEMPERATURE_C)
        || predicted_temp10s >= WARM_PREDICTED_C
        || anomaly_score >= WARM_ANOMALY
}

/// How far one step may raise the RPM at the given confidence.
pub(super) fn upward_step(confidence: f64) -> i32 {
    if confidence < 45.0 {
        100
    } else if confidence < 70.0 {
        160
    } else {
        240
    }
}

/// How far one step may lower the RPM while the machine is not warm.
pub(super) fn base_downward_step(workload: i32) -> i32 {
    match workload {
        WORKLOAD_GAME => 90,
        WORKLOAD_INTERACTIVE => 110,
        WORKLOAD_BACKGROUND => 150,
        WORKLOAD_IDLE => 190,
        _ => 120,
    }
}

pub(super) fn downward_step(workload: i32, temp_c: f64, predicted_temp10s: f64, anomaly_score: f64) -> i32 {
    let step = base_downward_step(workload);
    if is_still_warm(temp_c, predicted_temp10s, anomaly_score) {
        return step.min(WARM_DOWNWARD_CAP_RPM);
    }
    step
}
