//! Optional-sensor validity: NaN crosses the ABI as "sensor absent".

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
