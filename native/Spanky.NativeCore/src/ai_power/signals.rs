//! Idle admission, performance demand, thermal guard and transition vote gains.

use super::validity::{
    usable_anomaly, usable_clock, usable_confidence, usable_power, usable_predicted_temperature,
};
use super::{WL_BACKGROUND, WL_GAME, WL_IDLE, WL_INTERACTIVE};

fn conservative(workload: i32) -> bool {
    workload == WL_BACKGROUND || workload == WL_IDLE
}

#[no_mangle]
pub extern "C" fn spanky_ai_adaptive_idle_is_real(cpu_percent: f64, user_input_idle: u8) -> i32 {
    i32::from(
        user_input_idle != 0 && cpu_percent.is_finite() && (0.0..=10.0).contains(&cpu_percent),
    )
}

pub(super) fn idle_allows_suggested(
    prefer_idle: u8,
    workload: i32,
    confidence: f64,
    anomaly_score: f64,
    load_percent: f64,
    package_power_present: u8,
    package_power_w: f64,
) -> bool {
    if prefer_idle == 0
        || (workload != WL_IDLE && workload != WL_BACKGROUND)
        || !confidence.is_finite()
        || confidence < 70.0
        || confidence > 100.0
        || !anomaly_score.is_finite()
        || anomaly_score < 0.0
        || anomaly_score >= 35.0
        || !load_percent.is_finite()
        || load_percent < 0.0
        || load_percent > 15.0
    {
        return false;
    }
    // An absent package sensor (present=0) is normal on many platforms. A
    // present-but-corrupt (NaN/Infinity) or measured high package power is not
    // evidence of idle. Presence is explicit because a NaN-valued nullable is
    // distinct from null in the managed `is double power` pattern.
    if package_power_present != 0
        && (!package_power_w.is_finite() || package_power_w < 0.0 || package_power_w > 55.0)
    {
        return false;
    }
    true
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_has_performance_demand(
    game_active: u8,
    load_percent: f64,
    package_power_w: f64,
    clock_mhz: f64,
    anomaly_score: f64,
    workload: i32,
    confidence: f64,
) -> i32 {
    // An invalid CPU sample cannot justify an economical plan; retain performance.
    if !load_percent.is_finite() || load_percent < 0.0 || load_percent > 100.0 {
        return 1;
    }
    let load = load_percent;
    if game_active != 0 || workload == WL_GAME {
        return 1;
    }
    let cons = conservative(workload);
    let load_threshold = if cons {
        68.0
    } else if workload == WL_INTERACTIVE {
        40.0
    } else {
        45.0
    };
    let power_threshold = if cons { 88.0 } else { 75.0 };
    let clock_threshold = if cons { 4000.0 } else { 3600.0 };
    let supporting_load = if cons { 40.0 } else { 25.0 };

    if load >= load_threshold {
        return 1;
    }
    if usable_power(package_power_w)
        && package_power_w >= power_threshold
        && load >= supporting_load
    {
        return 1;
    }
    if usable_clock(clock_mhz) && clock_mhz >= clock_threshold && load >= supporting_load {
        return 1;
    }
    if !cons
        && usable_confidence(confidence)
        && usable_anomaly(anomaly_score)
        && confidence >= 60.0
        && anomaly_score >= 75.0
        && load >= 50.0
    {
        return 1;
    }
    0
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_should_thermal_guard(
    game_active: u8,
    predicted_temp10s: f64,
    load_percent: f64,
    confidence: f64,
) -> i32 {
    if game_active != 0
        || !usable_confidence(confidence)
        || confidence < 55.0
        || !usable_predicted_temperature(predicted_temp10s)
        || !load_percent.is_finite()
        || load_percent < 0.0
        || load_percent > 100.0
    {
        return 0;
    }
    let load = load_percent.clamp(0.0, 100.0);
    i32::from(predicted_temp10s >= 78.0 && load < 60.0)
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_fallback_interactive_vote_gain(
    workload: i32,
    cpu_load_percent: f64,
) -> i32 {
    if workload == WL_INTERACTIVE
        && cpu_load_percent.is_finite()
        && (60.0..=100.0).contains(&cpu_load_percent)
    {
        2
    } else {
        1
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_performance_vote_gain(
    performance_signal: u8,
    workload: i32,
    confidence: f64,
    load_percent: f64,
    package_power_w: f64,
) -> i32 {
    if performance_signal == 0 {
        return 0;
    }
    // Missing load telemetry must not delay an already signaled request.
    if !load_percent.is_finite() || load_percent < 0.0 || load_percent > 100.0 {
        return 3;
    }
    let load = load_percent;
    let conf = if confidence.is_finite() {
        confidence.clamp(0.0, 100.0)
    } else {
        0.0
    };
    if workload == WL_GAME {
        return 3;
    }
    let urgent_measured_demand =
        load >= 75.0 || (usable_power(package_power_w) && package_power_w >= 100.0 && load >= 35.0);
    if urgent_measured_demand {
        return 3;
    }
    if workload == WL_INTERACTIVE && load >= 60.0 {
        return 2;
    }
    if workload == WL_INTERACTIVE {
        if conf >= 60.0 {
            2
        } else {
            1
        }
    } else {
        1
    }
}
