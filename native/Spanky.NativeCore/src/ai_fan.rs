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

const TREND_BANDS: &[(f64, i32)] = &[(1.0, 220), (0.55, 140), (0.25, 75)];

const TEMPERATURE_BANDS: &[(f64, i32)] = &[(78.0, 220), (72.0, 130), (68.0, 60)];

const PREDICTED_BANDS: &[(f64, i32)] = &[(70.0, 180), (66.0, 100), (63.0, 50)];

const POWER_BANDS: &[(f64, i32)] = &[(85.0, 140), (70.0, 80)];

const LOAD_BANDS: &[(f64, i32)] = &[(70.0, 100), (45.0, 50)];

const ANOMALY_BANDS: &[(f64, i32)] = &[(75.0, 180), (50.0, 90)];

const EMERGENCY_TEMPERATURE_C: f64 = 82.0;

const EMERGENCY_PREDICTED_C: f64 = 84.0;

const EMERGENCY_ANOMALY: f64 = 90.0;

const WARM_TEMPERATURE_C: f64 = 70.0;

const WARM_PREDICTED_C: f64 = 72.0;

const WARM_ANOMALY: f64 = 60.0;

const WARM_DOWNWARD_CAP_RPM: i32 = 75;

mod part1;
mod part2;

#[allow(unused_imports)]
pub(crate) use part1::{fan_bias};
#[allow(unused_imports)]
pub use part2::{
    spanky_ai_fan_bias_compute, spanky_ai_fan_rpm_try_average_active,
    spanky_ai_fan_target_stabilize,
};
#[cfg(test)]
mod tests;
