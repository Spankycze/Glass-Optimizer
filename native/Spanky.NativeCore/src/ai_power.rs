//! AI Power Engine decision core (NativeCore-only, fail-closed).
//!
//! Pure telemetry-validity, idle-admission, performance-demand, transition-vote
//! and anti-oscillation hysteresis logic ported 1:1 from the managed policies.
//! Telemetry acquisition and the stateful FanAgent dwell clock stay in C#.
//! Nullable optional sensors cross the ABI as NaN == null. AiWorkloadClass is
//! Unknown=0, Idle=1, Background=2, Interactive=3, Game=4. DateTime crosses as
//! ticks(i64) + kind(u8: 0 Unspecified, 1 Utc, 2 Local); DateTime equality
//! compares ticks only, so `!= default` is `ticks != 0`.

mod hysteresis;
mod mode;
mod mode_lifecycle;
mod signals;
mod status;
mod third_party;
mod third_party_evidence;
mod validity;

#[cfg(test)]
mod tests;

// Paths that other NativeCore modules use directly stay on the parent module.
pub use self::signals::spanky_ai_power_has_performance_demand;
pub use self::status::spanky_ai_power_status_fresh;
pub use self::validity::{
    spanky_ai_power_usable_clock, spanky_ai_power_usable_cpu_temperature,
    spanky_ai_power_usable_power,
};

// AiWorkloadClass
const WL_IDLE: i32 = 1;
const WL_BACKGROUND: i32 = 2;
const WL_INTERACTIVE: i32 = 3;
const WL_GAME: i32 = 4;

// TimeSpan dwell limits in 100ns ticks.
const MINIMUM_PERFORMANCE_DWELL_TICKS: i64 = 180_000_000;
const BALANCED_RECOVERY_DWELL_TICKS: i64 = 250_000_000;
const IDLE_REENTRY_DWELL_TICKS: i64 = 300_000_000;

#[repr(C)]
pub struct PowerModeInput {
    load: f64,
    raw_load: f64,
    package_power: f64,
    clock: f64,
    predicted_temperature: f64,
    confidence: f64,
    anomaly: f64,
    last_idle_exit_ticks: i64,
    last_transition_ticks: i64,
    now_ticks: i64,
    workload: i32,
    mode: i32,
    game_active: u8,
    real_idle: u8,
    user_input_idle: u8,
    smart_enabled: u8,
    prefer_idle: u8,
    package_power_present: u8,
    last_idle_exit_kind: u8,
    last_transition_kind: u8,
    now_kind: u8,
}

// Managed RustNativeCore.PowerModeInput mirrors this layout field by field.
const _: () = assert!(std::mem::size_of::<PowerModeInput>() == 104);

#[repr(C)]
#[derive(Clone, Copy)]
pub struct PowerModeState {
    performance_votes: i32,
    idle_votes: i32,
    exit_votes: i32,
    thermal_votes: i32,
    deferred_transitions: i32,
}

// Managed RustNativeCore.PowerModeState mirrors this layout field by field.
const _: () = assert!(std::mem::size_of::<PowerModeState>() == 20);
