//! Pure-Rust FanAgent/AI-Agent runtime.
//!
//! Fan safety and HID polling stay on the agent thread. Optional AI maintenance
//! runs in one coalescing lane and is always drained before the singleton mutex
//! is released.

use std::time::{Duration, Instant};

use crate::time::TICKS_PER_SECOND;

pub use entry::{run_agent, run_ai_agent, AI_AGENT_MUTEX_NAME, FAN_AGENT_MUTEX_NAME};

const TELEMETRY_MAX_AGE_TICKS: i64 = 6 * TICKS_PER_SECOND;
const AI_TICK_TIMEOUT: Duration = Duration::from_secs(60);
const PROFILE_APPLY_ATTEMPTS: usize = 12;
const PROFILE_APPLY_BACKOFF: Duration = Duration::from_millis(2500);
const HEARTBEAT_ERROR_INTERVAL: Duration = Duration::from_secs(30);
const HID_ERROR_INTERVAL: Duration = Duration::from_secs(30);
const FAN_ERROR_INTERVAL: Duration = Duration::from_secs(30);
const POWER_ERROR_INTERVAL: Duration = Duration::from_secs(60);
const AI_ERROR_INTERVAL: Duration = Duration::from_secs(60);
const TELEMETRY_ERROR_INTERVAL: Duration = Duration::from_secs(30);
const RESTART_ERROR_INTERVAL: Duration = Duration::from_secs(60);
const TRAY_RETRY: Duration = Duration::from_secs(10);
const INITIAL_TRAY_RETRY: Duration = Duration::from_secs(5);
const TOOLTIP_INTERVAL: Duration = Duration::from_secs(5);
const HEALTH_INTERVAL: Duration = Duration::from_secs(5);
const AI_MAINTENANCE_GAME_INTERVAL: Duration = Duration::from_secs(30);
const AI_MAINTENANCE_BUSY_INTERVAL: Duration = Duration::from_secs(20);
const AI_MAINTENANCE_QUIET_INTERVAL: Duration = Duration::from_secs(15);
const RESTART_DELAY: Duration = Duration::from_millis(350);
/// Kolikrát za život procesu obnovit smyčku po panicu. Horní mez musí zůstat:
/// deterministická panika by jinak spawnila restartovací bouř procesů.
const AGENT_LOOP_PANIC_RESTARTS: u32 = 3;

type ErrorLog = Option<(String, Instant)>;

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
enum TrayLoopAction {
    Continue,
    Restart,
    Exit,
}

mod entry;
mod helpers;
mod runtime;
mod runtime_ai;
mod runtime_fans;
mod runtime_profiles;
mod runtime_tray;
mod state;

#[cfg(test)]
mod tests;
