use std::fs;
use std::io;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant};

use windows::core::PCWSTR;
use windows::Win32::Foundation::{ERROR_FILE_NOT_FOUND, ERROR_SUCCESS};
use windows::Win32::Globalization::{FindStringOrdinal, FIND_FROMSTART};
use windows::Win32::System::Registry::{
    RegCloseKey, RegCreateKeyExW, RegDeleteValueW, RegSetValueExW, HKEY, HKEY_CURRENT_USER,
    KEY_SET_VALUE, REG_OPEN_CREATE_OPTIONS, REG_SZ, REG_VALUE_TYPE,
};

use crate::atomic_file;
use crate::cancel::CancellationToken;
use crate::hardware_bridge::{self, HardwareTelemetrySnapshotReader};
use crate::latest_only_lane::LatestOnlyLane;
use crate::logging;
use crate::native::{NativeCore, TaskXmlRead};
use crate::paths;
use crate::process;
use crate::process_runner::ProcessRunner;
use crate::time::TICKS_PER_SECOND;

const RUN_KEY: &str = r"Software\Microsoft\Windows\CurrentVersion\Run";

const FAN_RUN_VALUE: &str = "Spankyho Fan Agent";

const AI_RUN_VALUE: &str = "Glass Optimizer AI Agent";

const WATCHDOG_RUN_VALUE: &str = "Spankyho Fan Watchdog";

const FAN_TASK_NAME: &str = "SpankyhoOptimizer-FanAgent";

const BRIDGE_TASK_NAME: &str = r"\SpankyhoOptimizer-HardwareTelemetryBridge";

const LEGACY_WATCHDOG_TASKS: [&str; 3] = [
    "SpankyhoOptimizer-FanAgent-Watchdog",
    "SpankyhoOptimizer-RuntimeHost-Watchdog",
    "SpankyhoOptimizer-RuntimeHost-Watchdog-User",
];

const STABLE_RETRY: Duration = Duration::from_secs(10 * 60);

const FALLBACK_RETRY: Duration = Duration::from_secs(60);

const ERROR_RETRY: Duration = Duration::from_secs(1);

static BRIDGE_REGISTRATION_RUNNING: AtomicBool = AtomicBool::new(false);

#[derive(Debug)]
struct RegistrationState {
    next_check: Mutex<Instant>,
    running: AtomicBool,
}

pub struct StartupRegistration {
    shared: Arc<RegistrationState>,
    lane: Mutex<Option<LatestOnlyLane<bool>>>,
}

impl StartupRegistration {
    pub fn new(native: Arc<NativeCore>) -> io::Result<Self> {
        let shared = Arc::new(RegistrationState {
            next_check: Mutex::new(Instant::now()),
            running: AtomicBool::new(false),
        });
        let worker_shared = Arc::clone(&shared);
        let runner = ProcessRunner::new();
        let lane = LatestOnlyLane::new(move |fan_present, cancellation| {
            let result = ensure_core(&native, &runner, fan_present, &cancellation);
            let retry = match result {
                Ok(task_ready) => {
                    if fan_present && task_ready {
                        STABLE_RETRY
                    } else if fan_present {
                        FALLBACK_RETRY
                    } else {
                        STABLE_RETRY
                    }
                }
                Err(error) => {
                    logging::error("lianli", "Startup registration worker failed", Some(&error));
                    ERROR_RETRY
                }
            };
            *worker_shared
                .next_check
                .lock()
                .unwrap_or_else(|poisoned| poisoned.into_inner()) = Instant::now() + retry;
            worker_shared.running.store(false, Ordering::Release);
            Ok(())
        })?;
        Ok(Self {
            shared,
            lane: Mutex::new(Some(lane)),
        })
    }

    pub fn ensure(&self, fan_present: bool) {
        let now = Instant::now();
        let next = *self
            .shared
            .next_check
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner());
        if now < next {
            return;
        }
        if self
            .shared
            .running
            .compare_exchange(false, true, Ordering::AcqRel, Ordering::Acquire)
            .is_err()
        {
            return;
        }
        let submitted = self
            .lane
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner())
            .as_ref()
            .is_some_and(|lane| lane.submit(fan_present));
        if !submitted {
            self.shared.running.store(false, Ordering::Release);
        }
    }

    pub fn shutdown(&mut self) -> io::Result<()> {
        let Some(mut lane) = self
            .lane
            .get_mut()
            .unwrap_or_else(|poisoned| poisoned.into_inner())
            .take()
        else {
            return Ok(());
        };
        lane.close(false);
        lane.join()
    }
}

fn ensure_core(
    native: &NativeCore,
    runner: &ProcessRunner,
    fan_present: bool,
    cancellation: &CancellationToken,
) -> io::Result<bool> {
    let executable = resolve_runtime_host();
    if executable.as_os_str().is_empty() || !executable.is_file() {
        return Ok(false);
    }
    if !fan_present {
        set_run_value(AI_RUN_VALUE, &run_command(&executable, "--ai-agent"))?;
        return Ok(false);
    }
    if cancellation.is_cancelled() {
        return Ok(false);
    }

    cleanup_legacy_watchdog_tasks(native, runner, cancellation);
    let protected_host = paths::executable_directory().join("SpankyhoOptimizer.RuntimeHost.exe");
    ensure_hardware_bridge_registered(native, runner, &protected_host, cancellation);

    let task_ready = ensure_fan_agent_task_registered(native, runner, &executable, cancellation);
    let command = run_command(&executable, "--fan-agent");
    if task_ready {
        delete_run_value(FAN_RUN_VALUE)?;
    } else {
        set_run_value(FAN_RUN_VALUE, &command)?;
    }
    delete_run_value(WATCHDOG_RUN_VALUE)?;
    Ok(task_ready)
}

mod bridge;
mod fan;
mod fs_helpers;
mod run_values;
mod tasks;

pub use bridge::build_hardware_bridge_task_xml;
pub use fan::build_fan_agent_task_xml;

pub(crate) use bridge::ensure_hardware_bridge_registered;
pub(crate) use fan::ensure_fan_agent_task_registered;
pub(crate) use fs_helpers::{
    absolute_path, contains_ignore_case, escape_xml, path_text, process_detail,
    resolve_runtime_host, run_command, write_utf16_atomic,
};
pub(crate) use run_values::{delete_run_value, set_run_value};
pub(crate) use tasks::{
    cleanup_legacy_watchdog_tasks, task_registration_verdict, TaskRegistrationVerdict,
};

#[cfg(test)]
mod tests;
