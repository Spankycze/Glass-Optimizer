//! Pure snapshot freshness, compatibility, retry-backoff, IO-failure cadence,
//! and registration-gate rules for `HardwareTelemetryBridgeService.cs` and
//! `HardwareTelemetryBridgeService.Publish.cs` (Wave 10, ABI `0x000D8E00`).

use std::panic::{catch_unwind, AssertUnwindSafe};


use crate::read_bounded_utf16_units;


const MAX_DATE_TICKS: i64 = 3_155_378_975_999_999_999;

const CLOCK_SKEW_TICKS: i128 = 20_000_000; // 2 seconds in 100ns ticks
const MAX_FIELD_UNITS: usize = 4_096;

const CURRENT_SCHEMA_VERSION: i32 = 1;

const LEGACY_MIN_MAJOR: i32 = 15;

const LEGACY_MIN_MINOR: i32 = 4;

const LEGACY_MIN_BUILD: i32 = 594;

const MAX_IO_FAILURES: i32 = 1_000_000;

const RETRY_BACKOFF_STEP_MS: i32 = 40;

/// `spanky_telemetry_bridge_evaluate_task_gate` result bitflags.
pub const BRIDGE_GATE_START_VERIFIED_TASK: i32 = 1 << 0;

pub const BRIDGE_GATE_QUERY_BEFORE_START: i32 = 1 << 1;

pub const BRIDGE_GATE_REPLACE_VERIFIED_TASK: i32 = 1 << 2;

#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord)]
struct DotNetVersion {
    major: i32,
    minor: i32,
    build: i32,
    revision: i32,
}

mod part1;
mod part2;

#[cfg(test)]
mod tests;
