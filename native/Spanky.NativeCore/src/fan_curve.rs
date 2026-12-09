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

const RISE_STEPS: &[(f64, i32)] = &[(6.0, 350), (3.0, 250), (1.0, 150), (0.0, 100)];
const FALL_STEPS: &[(f64, i32)] = &[(-10.0, -120), (-7.0, -100), (-4.0, -75)];

/// The step the distance from the target asks for.
fn delta_step(delta: f64) -> i32 {
    if let Some((_, step)) = RISE_STEPS.iter().find(|(threshold, _)| delta >= *threshold) {
        return *step;
    }
    FALL_STEPS
        .iter()
        .find(|(threshold, _)| delta <= *threshold)
        .map_or(0, |(_, step)| *step)
}

/// A rising trend adds a step, and a falling trend halves an already negative one.
fn trend_step(step: i32, trend_per_tick: f64) -> i32 {
    if trend_per_tick >= 0.8 {
        return step + 150;
    }
    if trend_per_tick >= 0.4 {
        return step + 75;
    }
    if trend_per_tick <= -0.8 && step < 0 {
        return (f64::from(step) * 0.5).ceil() as i32;
    }
    step
}

fn target_temperature_rpm(
    current_rpm: i32,
    temperature: f64,
    target_c: i32,
    trend_per_tick: f64,
) -> i32 {
    let target_c = target_c.clamp(50, 85);
    let current_rpm = current_rpm.clamp(AUTO65_MINIMUM_RPM, MAXIMUM_RPM);
    let step = trend_step(
        delta_step(temperature - f64::from(target_c)),
        trend_per_tick,
    );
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

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_delta_picks_its_own_step_from_the_rise_and_fall_tables() {
        assert_eq!(delta_step(6.0), 350);
        assert_eq!(delta_step(3.0), 250);
        assert_eq!(delta_step(1.0), 150);
        assert_eq!(delta_step(0.0), 100);
        assert_eq!(delta_step(-1.0), 0);
        assert_eq!(delta_step(-4.0), -75);
        assert_eq!(delta_step(-7.0), -100);
        assert_eq!(delta_step(-10.0), -120);
        assert_eq!(delta_step(-30.0), -120);
        assert_eq!(delta_step(f64::NAN), 0);
    }

    #[test]
    fn a_trend_adds_or_halves_the_step() {
        assert_eq!(trend_step(100, 0.8), 250);
        assert_eq!(trend_step(100, 0.4), 175);
        assert_eq!(trend_step(100, 0.0), 100);
        assert_eq!(trend_step(-75, -0.8), -37);
        assert_eq!(trend_step(-75, -0.5), -75);
        assert_eq!(trend_step(100, -0.8), 100);
    }

    #[test]
    fn the_target_and_the_current_rpm_are_clamped_before_the_step() {
        // Target 40 clamps to 50: 60 °C is +10, so the step is 350.
        assert_eq!(target_temperature_rpm(1620, 60.0, 40, 0.0), 1970);
        // Current 500 clamps to 1620 before the step.
        assert_eq!(target_temperature_rpm(500, 50.0, 50, 0.0), 1720);
        // The answer never leaves the safe range.
        assert_eq!(target_temperature_rpm(2100, 90.0, 50, 1.0), 2100);
        // The halved negative step still stops at the auto65 floor.
        assert_eq!(target_temperature_rpm(1620, 40.0, 85, -1.0), 1620);
    }

    #[test]
    fn a_missing_temperature_leaves_the_current_rpm_alone() {
        assert_eq!(target_temperature_rpm(1800, f64::NAN, 65, 0.0), 1800);
    }

    #[test]
    fn the_export_answers_the_same_value() {
        assert_eq!(
            spanky_fan_target_temperature_rpm(1620, 60.0, 40, 0.0),
            target_temperature_rpm(1620, 60.0, 40, 0.0)
        );
        assert!(
            spanky_fan_curve_interpolate(70.0, 40, 500, 60, 1200, 80, 1800, 90, 2100, 1620) > 0
        );
    }
}
