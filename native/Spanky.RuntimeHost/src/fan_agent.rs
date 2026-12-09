//! Pure-Rust FanAgent/AI-Agent runtime.
//!
//! Fan safety and HID polling stay on the agent thread. Optional AI maintenance
//! runs in one coalescing lane and is always drained before the singleton mutex
//! is released.

use std::fs;
use std::io;
use std::panic::{catch_unwind, AssertUnwindSafe};
use std::sync::{mpsc, Arc, Mutex, MutexGuard};
use std::time::{Duration, Instant, SystemTime};

use crate::adaptive_power::AdaptivePowerRuntimeService;
use crate::ai_smart::{AiSmartRuntimeDecision, AiSmartRuntimeService};
use crate::ai_system::{AiSystemResourceManagerService, AiSystemTickInput};
use crate::cancel::{CancellationToken, WaitOutcome};
use crate::fan_curve::{
    control_mode, rpm_change_is_material, rpm_refresh_is_due, temperature_is_usable,
    FanControlMode, FourPointCurve, AUTO65_MINIMUM_RPM, AUTO65_SELF_HEAL_MARGIN_RPM, MAXIMUM_RPM,
    MINIMUM_SAFE_RPM,
};
use crate::fan_health::{FanAgentHealth, FanAgentHealthPublisher};
use crate::fan_profile::FanProfile;
use crate::hardware_bridge::{self, HardwareTelemetrySnapshotReader};
use crate::latest_only_lane::LatestOnlyLane;
use crate::lianli_hid;
use crate::logging;
use crate::native::NativeCore;
use crate::paths;
use crate::process;
use crate::scheduler_evidence::AiSchedulerAutoEvidenceService;
use crate::smoothness::AiSystemSmoothnessGuardService;
use crate::startup_registration::StartupRegistration;
use crate::sync;
use crate::telemetry::CpuTelemetrySample;
use crate::time::{DotNetDateTime, TICKS_PER_SECOND};
use crate::tray::{self, FanTrayState, TrayCommand, TrayHandle, TrayUpdate};
use crate::watchdog;
use crate::watchdog_runtime;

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

pub use entry::{run_agent, run_ai_agent};

pub const FAN_AGENT_MUTEX_NAME: &str = r"Local\SpankyhoOptimizer.FanAgent.SingleInstance";
pub const AI_AGENT_MUTEX_NAME: &str = r"Local\SpankyhoOptimizer.AiAgent.SingleInstance";

pub(super) const TELEMETRY_MAX_AGE_TICKS: i64 = 6 * TICKS_PER_SECOND;
pub(super) const AI_TICK_TIMEOUT: Duration = Duration::from_secs(60);
pub(super) const PROFILE_APPLY_ATTEMPTS: usize = 12;
pub(super) const PROFILE_APPLY_BACKOFF: Duration = Duration::from_millis(2500);
pub(super) const HEARTBEAT_ERROR_INTERVAL: Duration = Duration::from_secs(30);
pub(super) const HID_ERROR_INTERVAL: Duration = Duration::from_secs(30);
pub(super) const FAN_ERROR_INTERVAL: Duration = Duration::from_secs(30);
pub(super) const POWER_ERROR_INTERVAL: Duration = Duration::from_secs(60);
pub(super) const AI_ERROR_INTERVAL: Duration = Duration::from_secs(60);
pub(super) const TELEMETRY_ERROR_INTERVAL: Duration = Duration::from_secs(30);
pub(super) const RESTART_ERROR_INTERVAL: Duration = Duration::from_secs(60);
pub(super) const TRAY_RETRY: Duration = Duration::from_secs(10);
pub(super) const INITIAL_TRAY_RETRY: Duration = Duration::from_secs(5);
pub(super) const TOOLTIP_INTERVAL: Duration = Duration::from_secs(5);
pub(super) const HEALTH_INTERVAL: Duration = Duration::from_secs(5);
pub(super) const AI_MAINTENANCE_GAME_INTERVAL: Duration = Duration::from_secs(30);
pub(super) const AI_MAINTENANCE_BUSY_INTERVAL: Duration = Duration::from_secs(20);
pub(super) const AI_MAINTENANCE_QUIET_INTERVAL: Duration = Duration::from_secs(15);
pub(super) const RESTART_DELAY: Duration = Duration::from_millis(350);
/// Kolikrát za život procesu obnovit smyčku po panicu. Horní mez musí zůstat:
/// deterministická panika by jinak spawnila restartovací bouř procesů.
pub(super) const AGENT_LOOP_PANIC_RESTARTS: u32 = 3;

type ErrorLog = Option<(String, Instant)>;
