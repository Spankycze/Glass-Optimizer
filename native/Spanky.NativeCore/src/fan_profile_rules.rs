//! Pure fan profile validation, smoothing, hysteresis, pacing, and watchdog
//! decision rules for `FanProfileService.Core.cs` and `FanProfileService.Watchdog.cs`
//! (Wave 9, ABI `0x000D8D00`).
//!
//! Curve interpolation and target-temperature stepping live in `fan_curve.rs`;
//! primitive periodic/timestamp watchdog checks live in `fan_watchdog_service_start.rs`.
//!
//! Split along its seams: the RPM/temperature decision rules, the heartbeat
//! evidence and process-name checks, the `#[no_mangle]` wrappers, and the tests.
//! Every export and its ABI stays unchanged.

mod exports;
mod heartbeat;
mod rules;

#[cfg(test)]
mod tests;
