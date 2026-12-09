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

const TREND_BANDS: &[(f64, i32)] = &[(1.0, 220), (0.55, 140), (0.25, 75)];
const TEMPERATURE_BANDS: &[(f64, i32)] = &[(78.0, 220), (72.0, 130), (68.0, 60)];
const PREDICTED_BANDS: &[(f64, i32)] = &[(70.0, 180), (66.0, 100), (63.0, 50)];
const POWER_BANDS: &[(f64, i32)] = &[(85.0, 140), (70.0, 80)];
const LOAD_BANDS: &[(f64, i32)] = &[(70.0, 100), (45.0, 50)];
const ANOMALY_BANDS: &[(f64, i32)] = &[(75.0, 180), (50.0, 90)];

/// The bonus of the first band whose threshold the value reaches.
fn band_bias(value: f64, bands: &[(f64, i32)]) -> i32 {
    bands
        .iter()
        .find(|(threshold, _)| value >= *threshold)
        .map_or(0, |(_, bias)| *bias)
}

/// Heat the trend, the current temperature and the forecast each add.
fn thermal_bias(temp: f64, predicted_temp10s: f64, trend: f64) -> i32 {
    band_bias(trend, TREND_BANDS)
        + band_bias(temp, TEMPERATURE_BANDS)
        + band_bias(predicted_temp10s, PREDICTED_BANDS)
}

/// Load bias, damped while the machine works in the background and dropped
/// while it is idle.
fn load_bias(load: f64, workload: i32) -> i32 {
    if workload == WORKLOAD_IDLE {
        return 0;
    }
    let bias = band_bias(load, LOAD_BANDS);
    if workload == WORKLOAD_BACKGROUND {
        return round_digits(f64::from(bias) * 0.35, 0) as i32;
    }
    bias
}

fn game_bias(game_phase: i32) -> i32 {
    match game_phase {
        1 => 100,
        2 => 50,
        _ => 0,
    }
}

/// An unconfident decision is scaled back rather than dropped.
fn scale_by_confidence(bias: i32, confidence: f64) -> i32 {
    let factor = if confidence < 45.0 {
        0.45
    } else if confidence < 70.0 {
        0.75
    } else {
        return bias;
    };
    round_digits(f64::from(bias) * factor, 0) as i32
}

fn adaptive_bias(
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
fn cooling_credit(temp: f64, predicted_temp10s: f64, trend: f64, anomaly: f64) -> i32 {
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

const EMERGENCY_TEMPERATURE_C: f64 = 82.0;
const EMERGENCY_PREDICTED_C: f64 = 84.0;
const EMERGENCY_ANOMALY: f64 = 90.0;
const WARM_TEMPERATURE_C: f64 = 70.0;
const WARM_PREDICTED_C: f64 = 72.0;
const WARM_ANOMALY: f64 = 60.0;
const WARM_DOWNWARD_CAP_RPM: i32 = 75;

fn temperature_is_present(temp_c: f64) -> bool {
    !temp_c.is_nan()
}

/// Heat that must never be rate-limited on the way up.
fn is_emergency(temp_c: f64, predicted_temp10s: f64, anomaly_score: f64) -> bool {
    (temperature_is_present(temp_c) && temp_c >= EMERGENCY_TEMPERATURE_C)
        || predicted_temp10s >= EMERGENCY_PREDICTED_C
        || anomaly_score >= EMERGENCY_ANOMALY
}

/// Heat that still needs a quick response on the way down.
fn is_still_warm(temp_c: f64, predicted_temp10s: f64, anomaly_score: f64) -> bool {
    (temperature_is_present(temp_c) && temp_c >= WARM_TEMPERATURE_C)
        || predicted_temp10s >= WARM_PREDICTED_C
        || anomaly_score >= WARM_ANOMALY
}

/// How far one step may raise the RPM at the given confidence.
fn upward_step(confidence: f64) -> i32 {
    if confidence < 45.0 {
        100
    } else if confidence < 70.0 {
        160
    } else {
        240
    }
}

/// How far one step may lower the RPM while the machine is not warm.
fn base_downward_step(workload: i32) -> i32 {
    match workload {
        WORKLOAD_GAME => 90,
        WORKLOAD_INTERACTIVE => 110,
        WORKLOAD_BACKGROUND => 150,
        WORKLOAD_IDLE => 190,
        _ => 120,
    }
}

fn downward_step(workload: i32, temp_c: f64, predicted_temp10s: f64, anomaly_score: f64) -> i32 {
    let step = base_downward_step(workload);
    if is_still_warm(temp_c, predicted_temp10s, anomaly_score) {
        return step.min(WARM_DOWNWARD_CAP_RPM);
    }
    step
}

/// The previous applied RPM, clamped, or `None` before the first write.
fn applied_rpm(current_applied_rpm: i32) -> Option<i32> {
    if current_applied_rpm < 0 {
        return None;
    }
    Some(clamp_i32(current_applied_rpm, MIN_RPM, MAX_RPM))
}

fn rate_limited_move(current: i32, requested: i32, up: i32, down: i32) -> i32 {
    match requested.cmp(&current) {
        std::cmp::Ordering::Greater => requested.min(current + up),
        std::cmp::Ordering::Less => requested.max(current - down),
        std::cmp::Ordering::Equal => current,
    }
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
    let Some(current) = applied_rpm(current_applied_rpm) else {
        return requested;
    };
    // Never rate-limit an urgent cooling increase.
    if is_emergency(temp_c, predicted_temp10s, anomaly_score) && requested > current {
        return requested;
    }
    rate_limited_move(
        current,
        requested,
        upward_step(confidence),
        downward_step(workload, temp_c, predicted_temp10s, anomaly_score),
    )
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

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_first_write_takes_the_clamped_request_and_an_equal_request_keeps_the_current() {
        assert_eq!(
            fan_target_stabilize(-1, 1800, 60.0, 60.0, 0.0, 90.0, WORKLOAD_INTERACTIVE),
            1800
        );
        assert_eq!(
            fan_target_stabilize(-1, 5000, 60.0, 60.0, 0.0, 90.0, WORKLOAD_INTERACTIVE),
            2100
        );
        assert_eq!(
            fan_target_stabilize(1800, 1800, 60.0, 60.0, 0.0, 90.0, WORKLOAD_INTERACTIVE),
            1800
        );
    }

    #[test]
    fn an_emergency_increase_is_never_rate_limited_but_a_decrease_still_is() {
        assert_eq!(
            fan_target_stabilize(1620, 2100, 82.0, 60.0, 0.0, 10.0, WORKLOAD_IDLE),
            2100
        );
        assert_eq!(
            fan_target_stabilize(1620, 2100, 60.0, 84.0, 0.0, 10.0, WORKLOAD_IDLE),
            2100
        );
        assert_eq!(
            fan_target_stabilize(1620, 2100, 60.0, 60.0, 90.0, 10.0, WORKLOAD_IDLE),
            2100
        );
        assert_eq!(
            fan_target_stabilize(1900, 1620, 82.0, 60.0, 0.0, 90.0, WORKLOAD_IDLE),
            1825
        );
        assert_eq!(
            fan_target_stabilize(1900, 1620, f64::NAN, 60.0, 0.0, 90.0, WORKLOAD_IDLE),
            1710
        );
    }

    #[test]
    fn the_upward_step_follows_the_confidence() {
        assert_eq!(
            fan_target_stabilize(1620, 2100, 60.0, 60.0, 0.0, 44.0, WORKLOAD_IDLE),
            1720
        );
        assert_eq!(
            fan_target_stabilize(1620, 2100, 60.0, 60.0, 0.0, 69.0, WORKLOAD_IDLE),
            1780
        );
        assert_eq!(
            fan_target_stabilize(1620, 2100, 60.0, 60.0, 0.0, 70.0, WORKLOAD_IDLE),
            1860
        );
    }

    #[test]
    fn the_downward_step_follows_the_workload_and_is_capped_while_warm() {
        assert_eq!(
            fan_target_stabilize(2100, 1620, 60.0, 60.0, 0.0, 90.0, WORKLOAD_GAME),
            2010
        );
        assert_eq!(
            fan_target_stabilize(2100, 1620, 60.0, 60.0, 0.0, 90.0, WORKLOAD_INTERACTIVE),
            1990
        );
        assert_eq!(
            fan_target_stabilize(2100, 1620, 60.0, 60.0, 0.0, 90.0, WORKLOAD_IDLE),
            1910
        );
        assert_eq!(
            fan_target_stabilize(2100, 1620, 60.0, 60.0, 0.0, 90.0, 99),
            1980
        );
        assert_eq!(
            fan_target_stabilize(2100, 1620, 70.0, 60.0, 0.0, 90.0, WORKLOAD_IDLE),
            2025
        );
        assert_eq!(
            fan_target_stabilize(2100, 1620, 60.0, 60.0, 60.0, 90.0, WORKLOAD_IDLE),
            2025
        );
    }

    #[test]
    fn a_band_answers_the_first_reached_threshold() {
        assert_eq!(band_bias(1.2, TREND_BANDS), 220);
        assert_eq!(band_bias(0.55, TREND_BANDS), 140);
        assert_eq!(band_bias(0.3, TREND_BANDS), 75);
        assert_eq!(band_bias(0.1, TREND_BANDS), 0);
        assert_eq!(band_bias(f64::NAN, TREND_BANDS), 0);
    }

    #[test]
    fn heat_sums_the_trend_the_temperature_and_the_forecast() {
        assert_eq!(thermal_bias(78.0, 70.0, 1.0), 220 + 220 + 180);
        assert_eq!(thermal_bias(68.0, 63.0, 0.25), 60 + 50 + 75);
        assert_eq!(thermal_bias(50.0, 50.0, 0.0), 0);
    }

    #[test]
    fn an_idle_machine_earns_no_load_bias_and_a_background_one_earns_a_third() {
        assert_eq!(load_bias(90.0, WORKLOAD_IDLE), 0);
        assert_eq!(load_bias(90.0, WORKLOAD_BACKGROUND), 35);
        assert_eq!(load_bias(90.0, WORKLOAD_INTERACTIVE), 100);
        assert_eq!(load_bias(50.0, WORKLOAD_BACKGROUND), 18);
        assert_eq!(load_bias(10.0, WORKLOAD_INTERACTIVE), 0);
    }

    #[test]
    fn a_game_phase_answers_its_own_bonus() {
        assert_eq!(game_bias(1), 100);
        assert_eq!(game_bias(2), 50);
        assert_eq!(game_bias(0), 0);
        assert_eq!(game_bias(3), 0);
    }

    #[test]
    fn low_confidence_scales_the_bias_back_instead_of_dropping_it() {
        assert_eq!(scale_by_confidence(200, 44.0), 90);
        assert_eq!(scale_by_confidence(200, 69.0), 150);
        assert_eq!(scale_by_confidence(200, 70.0), 200);
        assert_eq!(scale_by_confidence(200, 100.0), 200);
        assert_eq!(scale_by_confidence(200, f64::NAN), 200);
    }

    #[test]
    fn a_cool_machine_that_is_cooling_down_earns_a_credit() {
        assert_eq!(cooling_credit(58.0, 58.5, -0.35, 29.0), -75);
        assert_eq!(cooling_credit(58.5, 58.5, -0.35, 29.0), 0);
        assert_eq!(cooling_credit(58.0, 59.0, -0.35, 29.0), 0);
        assert_eq!(cooling_credit(58.0, 58.5, -0.3, 29.0), 0);
        assert_eq!(cooling_credit(58.0, 58.5, -0.35, 30.0), 0);
    }

    #[test]
    fn a_hot_confident_reading_saturates_at_the_ceiling() {
        assert_eq!(
            fan_bias(
                78.0,
                70.0,
                85.0,
                70.0,
                1.0,
                75.0,
                1,
                100.0,
                WORKLOAD_INTERACTIVE
            ),
            520
        );
    }

    #[test]
    fn a_calm_reading_costs_the_cooling_credit_and_nothing_else() {
        assert_eq!(
            fan_bias(
                55.0,
                55.0,
                10.0,
                10.0,
                -0.5,
                5.0,
                0,
                100.0,
                WORKLOAD_INTERACTIVE
            ),
            -75
        );
        assert_eq!(
            fan_bias(
                60.0,
                60.0,
                10.0,
                10.0,
                0.0,
                5.0,
                0,
                100.0,
                WORKLOAD_INTERACTIVE
            ),
            0
        );
    }

    #[test]
    fn a_single_warm_band_answers_its_own_bonus() {
        assert_eq!(
            fan_bias(68.0, 60.0, 10.0, 10.0, 0.0, 5.0, 0, 100.0, WORKLOAD_IDLE),
            60
        );
    }
}
