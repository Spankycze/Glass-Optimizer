//! AI workload decision core (NativeCore-only, fail-closed).
//!
//! Pure decision logic ported 1:1 from the managed AI policy layer. No Windows
//! mutation lives here. DateTime values cross the ABI as (ticks, kind) where
//! kind matches System.DateTimeKind: 0 Unspecified, 1 Utc, 2 Local. Reason
//! strings are returned as stable codes mapped back to text by the C# facade;
//! code 255 means "pass through the producer's own context reason".

const TICKS_PER_SECOND: i64 = 10_000_000;
const MIN_SAMPLE_GAP: i64 = 20 * TICKS_PER_SECOND;
const MAX_SAMPLE_GAP: i64 = 300 * TICKS_PER_SECOND;
const MIN_WINDOW: i64 = 120 * TICKS_PER_SECOND;
const MAX_WINDOW: i64 = 1200 * TICKS_PER_SECOND;
const MAX_QUIET_LOAD: f64 = 5.0;
const REQUIRED_SAMPLES: u32 = 4;
const MAX_SAMPLES: u32 = 4096;
const SMALL_SAMPLE_CAPACITY: usize = 32;
const MAX_NAME_UNITS: usize = 256;
// Workload ordinals match AiWorkloadClass.
const WL_UNKNOWN: i32 = 0;
const WL_IDLE: i32 = 1;
const WL_BACKGROUND: i32 = 2;
const WL_INTERACTIVE: i32 = 3;
const WL_GAME: i32 = 4;
// Reason codes shared with the C# reason table.
const R_STABLE: u8 = 0;
const R_INTERACTIVE: u8 = 1;
const R_GAME: u8 = 2;
const R_USER_ACTIVITY: u8 = 3;
const R_HIGH_LOAD: u8 = 4;
const R_SELF_PRESSURE: u8 = 5;
const R_UNKNOWN_WORKLOAD: u8 = 6;
const R_INVALID_LOAD: u8 = 7;
const R_INVALID_TIMESTAMP: u8 = 8;
const R_SELF_TELEMETRY: u8 = 9;
const R_STABLE_WINDOW: u8 = 10;
const R_ROUNDED_BOUNDARY: u8 = 11;
const R_STALE_CONTEXT: u8 = 12;
const R_INVALID_METADATA: u8 = 13;
const R_INVALID_TELEMETRY: u8 = 14;
const R_SYSTEM_PRESSURE: u8 = 15;
const R_USER_PROTECTED: u8 = 16;
const R_FOREGROUND_PROTECTED: u8 = 17;
const R_EXPERIMENT_ACTIVE: u8 = 18;
const R_MEASURED_WINDOW: u8 = 19;
// 20 = native core unavailable (emitted only by the C# fail-closed facade).
const R_PASSTHROUGH: u8 = 255;
const KIND_UTC: u8 = 1;

mod engine;
mod phases;
mod publish;
mod quiet;
mod signals;
mod workload;

#[cfg(test)]
mod tests;

pub use quiet::spanky_ai_quiet_append_decision;
pub use workload::spanky_ai_workload_flags;
