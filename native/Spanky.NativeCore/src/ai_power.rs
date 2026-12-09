//! AI Power Engine decision core (NativeCore-only, fail-closed).
//!
//! Pure telemetry-validity, idle-admission, performance-demand, transition-vote
//! and anti-oscillation hysteresis logic ported 1:1 from the managed policies.
//! Telemetry acquisition and the stateful FanAgent dwell clock stay in C#.
//! Nullable optional sensors cross the ABI as NaN == null. AiWorkloadClass is
//! Unknown=0, Idle=1, Background=2, Interactive=3, Game=4. DateTime crosses as
//! ticks(i64) + kind(u8: 0 Unspecified, 1 Utc, 2 Local); DateTime equality
//! compares ticks only, so `!= default` is `ticks != 0`.

// AiWorkloadClass

const WL_IDLE: i32 = 1;
const WL_BACKGROUND: i32 = 2;
const WL_INTERACTIVE: i32 = 3;
const WL_GAME: i32 = 4;

// TimeSpan dwell limits in 100ns ticks.
const MINIMUM_PERFORMANCE_DWELL_TICKS: i64 = 180_000_000;
const BALANCED_RECOVERY_DWELL_TICKS: i64 = 250_000_000;
const IDLE_REENTRY_DWELL_TICKS: i64 = 300_000_000;

pub use signals::spanky_ai_power_has_performance_demand;
pub use status::spanky_ai_power_status_fresh;
pub use validity::{
    spanky_ai_power_usable_clock, spanky_ai_power_usable_cpu_temperature,
    spanky_ai_power_usable_power,
};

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
