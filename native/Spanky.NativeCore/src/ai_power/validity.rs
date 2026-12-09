use super::*;

pub(super) fn usable_power(watts: f64) -> bool {
    watts.is_finite() && (0.0..=1000.0).contains(&watts)
}

pub(super) fn usable_clock(mhz: f64) -> bool {
    mhz.is_finite() && mhz > 0.0 && mhz <= 10000.0
}

pub(super) fn usable_confidence(value: f64) -> bool {
    value.is_finite() && (0.0..=100.0).contains(&value)
}

pub(super) fn usable_anomaly(value: f64) -> bool {
    value.is_finite() && (0.0..=100.0).contains(&value)
}

pub(super) fn usable_predicted_temperature(value: f64) -> bool {
    value.is_finite() && (-10.0..=125.0).contains(&value)
}

pub(super) fn usable_cpu_temperature(value: f64) -> bool {
    value.is_finite() && (-10.0..=125.0).contains(&value)
}

pub(super) fn conservative(workload: i32) -> bool {
    workload == WL_BACKGROUND || workload == WL_IDLE
}

// Both endpoints must be Utc, the start must be non-default (ticks != 0) and
// the elapsed ticks must be non-negative and strictly below the dwell limit.

pub(super) fn during(
    last_ticks: i64,
    last_kind: u8,
    now_ticks: i64,
    now_kind: u8,
    limit_ticks: i64,
) -> bool {
    last_kind == 1
        && now_kind == 1
        && last_ticks != 0
        && now_ticks >= last_ticks
        && now_ticks - last_ticks < limit_ticks
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_usable_power(watts: f64) -> i32 {
    i32::from(usable_power(watts))
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_usable_clock(mhz: f64) -> i32 {
    i32::from(usable_clock(mhz))
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_usable_confidence(value: f64) -> i32 {
    i32::from(usable_confidence(value))
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_usable_anomaly(value: f64) -> i32 {
    i32::from(usable_anomaly(value))
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_usable_predicted_temperature(value: f64) -> i32 {
    i32::from(usable_predicted_temperature(value))
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_usable_cpu_temperature(value: f64) -> i32 {
    i32::from(usable_cpu_temperature(value))
}

#[no_mangle]
pub extern "C" fn spanky_ai_adaptive_idle_is_real(cpu_percent: f64, user_input_idle: u8) -> i32 {
    i32::from(
        user_input_idle != 0 && cpu_percent.is_finite() && (0.0..=10.0).contains(&cpu_percent),
    )
}
