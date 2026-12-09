//! Pure fan profile validation, smoothing, hysteresis, pacing, and watchdog
//! decision rules for `FanProfileService.Core.cs` and `FanProfileService.Watchdog.cs`
//! (Wave 9, ABI `0x000D8D00`).
//!
//! Curve interpolation and target-temperature stepping live in `fan_curve.rs`;
//! primitive periodic/timestamp watchdog checks live in `fan_watchdog_service_start.rs`.

pub(super) const MAX_DATE_TICKS: i64 = 3_155_378_975_999_999_999;
pub(super) const CLOCK_SKEW_TICKS: i64 = 20_000_000; // 2 seconds in 100ns ticks
pub(super) const TICKS_PER_SECOND: i64 = 10_000_000;
pub(super) const TICKS_PER_DAY: i64 = 864_000_000_000;

pub(super) const MIN_TARGET_MODE_RPM: i32 = 700;
pub(super) const MIN_AUTO65_BASE_RPM: i32 = 1620;
pub(super) const ACTIVE_CHANNEL_RPM_THRESHOLD: i32 = 100;
pub(super) const ZERO_RPM_FAULT_VOTES: i32 = 3;
pub(super) const MATERIAL_RPM_DELTA: i64 = 75;
pub(super) const UNDER_TARGET_MARGIN_RPM: i64 = 220;
pub(super) const UNDER_TARGET_SELF_HEAL_VOTES: i32 = 3;
pub(super) const MAX_HEARTBEAT_BYTES: usize = 96;
pub(super) const MAX_PROCESS_NAME_UNITS: usize = 256;

pub(super) const ALLOWED_PROCESS_RUNTIME_HOST: &str = "SpankyhoOptimizer.RuntimeHost";
pub(super) const ALLOWED_PROCESS_MAIN: &str = "SpankyhoOptimizer";

mod exports;
mod heartbeat;
mod rules;
#[cfg(test)]
mod tests;
