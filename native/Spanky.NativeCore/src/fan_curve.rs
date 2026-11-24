use std::cmp::Ordering;

use crate::net_semantics::round_digits;

const AUTO65_MINIMUM_RPM: i32 = 1620;
const MINIMUM_SAFE_RPM: i32 = 500;
const MAXIMUM_RPM: i32 = 2100;

#[derive(Clone, Copy)]
struct Curve {
    temperatures: [i32; 4],
    rpms: [i32; 4],
    fallback: i32,
}

fn interpolate_segment(temperature: f64, from_t: i32, from_r: i32, to_t: i32, to_r: i32) -> i32 {
    // C# integer subtraction is unchecked on this x64 target.
    let span = to_t.wrapping_sub(from_t).max(1) as f64;
    let ratio = (temperature - from_t as f64) / span;
    let rpm = round_digits(from_r as f64 + to_r.wrapping_sub(from_r) as f64 * ratio, 0) as i32;
    rpm.clamp(MINIMUM_SAFE_RPM, MAXIMUM_RPM)
}

fn interpolate(temperature: f64, curve: Curve) -> i32 {
    if temperature <= curve.temperatures[0] as f64 {
        return curve.rpms[0];
    }
    if temperature >= curve.temperatures[3] as f64 {
        return curve.rpms[3];
    }
    if !matches!(
        temperature.partial_cmp(&(curve.temperatures[1] as f64)),
        Some(Ordering::Greater)
    ) {
        return interpolate_segment(
            temperature,
            curve.temperatures[0],
            curve.rpms[0],
            curve.temperatures[1],
            curve.rpms[1],
        );
    }
    if !matches!(
        temperature.partial_cmp(&(curve.temperatures[2] as f64)),
        Some(Ordering::Greater)
    ) {
        return interpolate_segment(
            temperature,
            curve.temperatures[1],
            curve.rpms[1],
            curve.temperatures[2],
            curve.rpms[2],
        );
    }
    if !matches!(
        temperature.partial_cmp(&(curve.temperatures[3] as f64)),
        Some(Ordering::Greater)
    ) {
        return interpolate_segment(
            temperature,
            curve.temperatures[2],
            curve.rpms[2],
            curve.temperatures[3],
            curve.rpms[3],
        );
    }
    curve.fallback
}

fn target_temperature_rpm(
    current_rpm: i32,
    temperature: f64,
    target_c: i32,
    trend_per_tick: f64,
) -> i32 {
    let target_c = target_c.clamp(50, 85);
    let current_rpm = current_rpm.clamp(AUTO65_MINIMUM_RPM, MAXIMUM_RPM);
    let delta = temperature - target_c as f64;
    let mut step = match delta {
        value if value >= 6.0 => 350,
        value if value >= 3.0 => 250,
        value if value >= 1.0 => 150,
        value if value >= 0.0 => 100,
        value if value <= -10.0 => -120,
        value if value <= -7.0 => -100,
        value if value <= -4.0 => -75,
        _ => 0,
    };

    if trend_per_tick >= 0.8 {
        step += 150;
    } else if trend_per_tick >= 0.4 {
        step += 75;
    } else if trend_per_tick <= -0.8 && step < 0 {
        step = (step as f64 * 0.5).ceil() as i32;
    }

    (current_rpm + step).clamp(AUTO65_MINIMUM_RPM, MAXIMUM_RPM)
}

#[allow(clippy::too_many_arguments)]
#[no_mangle]
pub extern "C" fn spanky_fan_curve_interpolate(
    temperature: f64,
    t1: i32,
    r1: i32,
    t2: i32,
    r2: i32,
    t3: i32,
    r3: i32,
    t4: i32,
    r4: i32,
    fallback: i32,
) -> i32 {
    interpolate(
        temperature,
        Curve {
            temperatures: [t1, t2, t3, t4],
            rpms: [r1, r2, r3, r4],
            fallback,
        },
    )
}

#[no_mangle]
pub extern "C" fn spanky_fan_target_temperature_rpm(
    current_rpm: i32,
    temperature: f64,
    target_c: i32,
    trend_per_tick: f64,
) -> i32 {
    target_temperature_rpm(current_rpm, temperature, target_c, trend_per_tick)
}
