//! Pure sensor classification, missing-sensor log transition, and NVAPI buffer
//! plausibility/cooldown/retirement rules for `CpuTemperatureService` and
//! `GpuNvapiUsageService`.
//!
//! Deliberately does not duplicate the streaming telemetry reducers in
//! `cpu_telemetry.rs` or `gpu_telemetry.rs`.

use std::panic::{catch_unwind, AssertUnwindSafe};


use crate::net_semantics::{ordinal_contains_units, ordinal_eq_units_str};

use crate::read_bounded_utf16_units;


const MAX_NAME_UNITS: usize = 4_096;

/// `HardwareTelemetryLogPolicy.MissingSensorLogInterval` = 5 minutes in .NET ticks (100 ns).
const MISSING_SENSOR_LOG_INTERVAL_TICKS: i64 = 5 * 60 * 10_000_000;

/// Hardware classification bitmask flags returned by `spanky_sensor_classify_hardware`.
pub(crate) const SENSOR_HW_FLAG_GPU: i32 = 1 << 0;

pub(crate) const SENSOR_HW_FLAG_BOARD: i32 = 1 << 1;

/// Action codes returned by `spanky_sensor_eval_missing_temp_transition`.
pub(crate) const SENSOR_TEMP_ACTION_NONE: i32 = 0;

pub(crate) const SENSOR_TEMP_ACTION_LOG_MISSING: i32 = 1;

pub(crate) const SENSOR_TEMP_ACTION_LOG_RECOVERED: i32 = 2;

/// NVAPI ABI layout constants (from NVIDIA public SDK, matching `GpuNvapiUsageService`).
const NVAPI_DYNAMIC_PSTATES_BYTES: usize = 72; // 2x u32 + 8x {u32 present, u32 percent}
const NVAPI_THERMAL_SETTINGS_BYTES: usize = 68; // 2x u32 + 3x {5x i32}
const NVAPI_EXPECTED_PSTATES_HEADER: i32 = 0x10048;

const NVAPI_EXPECTED_THERMAL_HEADER: i32 = 0x20044;

const NVAPI_PROBE_COOLDOWN_SECONDS: i128 = 60;

const NVAPI_FAILURE_RETIRE_THRESHOLD: i32 = 3;

mod part1;
mod part2;

#[cfg(test)]
mod tests;
