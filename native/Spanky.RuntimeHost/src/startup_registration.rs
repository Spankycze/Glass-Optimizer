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

fn resolve_runtime_host() -> PathBuf {
    let host = paths::runtime_host_path();
    if host.is_absolute() || host.as_os_str().is_empty() {
        host
    } else {
        std::env::current_dir().map_or(host.clone(), |directory| directory.join(host))
    }
}

fn run_command(executable: &Path, argument: &str) -> String {
    format!("\"{}\" {argument}", executable.display())
}

fn ensure_fan_agent_task_registered(
    native: &NativeCore,
    runner: &ProcessRunner,
    executable: &Path,
    cancellation: &CancellationToken,
) -> bool {
    let result = (|| -> io::Result<bool> {
        let sid = process::current_user_sid()?;
        if sid.is_empty() {
            return Ok(false);
        }
        let task_path = format!(r"\{FAN_TASK_NAME}");
        match native.get_task_xml(&task_path) {
            TaskXmlRead::Found(existing)
                if !existing.trim().is_empty()
                    && contains_ignore_case(&existing, &executable.display().to_string())
                    && contains_ignore_case(&existing, "--fan-agent")
                    && contains_ignore_case(&existing, "RestartOnFailure")
                    && contains_ignore_case(&existing, "LogonTrigger") =>
            {
                return Ok(true);
            }
            TaskXmlRead::Found(_) | TaskXmlRead::Missing => {}
            TaskXmlRead::Refused(_) | TaskXmlRead::NoVerdict => return Ok(false),
        }

        let xml = build_fan_agent_task_xml(executable, &sid)?;
        if native.register_task_from_xml(FAN_TASK_NAME, &xml) == 0 {
            return Ok(true);
        }
        let xml_path = paths::local_app_data_root().join("fan-agent-task.xml");
        write_utf16_atomic(&xml_path, &xml)?;
        let path = xml_path.to_str().ok_or_else(|| {
            io::Error::new(io::ErrorKind::InvalidInput, "task XML path is not Unicode")
        })?;
        let result = runner.run(
            "schtasks.exe",
            &["/Create", "/F", "/TN", FAN_TASK_NAME, "/XML", path],
            Some(Duration::from_secs(8)),
            cancellation,
        )?;
        if !result.success() {
            let detail = process_detail(&result);
            logging::error(
                "lianli",
                format!("Fan agent scheduled task registration failed: {detail}"),
                None,
            );
        }
        Ok(result.success())
    })();
    match result {
        Ok(value) => value,
        Err(error) => {
            logging::error(
                "lianli",
                "Fan agent scheduled task registration failed",
                Some(&error),
            );
            false
        }
    }
}

pub fn build_fan_agent_task_xml(executable: &Path, user_sid: &str) -> io::Result<String> {
    if executable.as_os_str().is_empty() || user_sid.trim().is_empty() {
        return Err(io::Error::new(
            io::ErrorKind::InvalidInput,
            "fan task requires an executable and user SID",
        ));
    }
    let executable = absolute_path(executable)?;
    let command = path_text(&executable)?;
    let sid = escape_xml(user_sid);
    Ok(format!(
        r#"<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo><Description>Spankyho Optimizer fan/AI tray agent</Description></RegistrationInfo>
  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{sid}</UserId><Delay>PT3S</Delay></LogonTrigger></Triggers>
  <Principals><Principal id="Author"><UserId>{sid}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <RestartOnFailure><Count>3</Count><Interval>PT1M</Interval></RestartOnFailure>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context="Author"><Exec><Command>{command}</Command><Arguments>--fan-agent</Arguments></Exec></Actions>
</Task>
"#
    ))
}

fn ensure_hardware_bridge_registered(
    native: &NativeCore,
    runner: &ProcessRunner,
    runtime_host: &Path,
    cancellation: &CancellationToken,
) {
    if BRIDGE_REGISTRATION_RUNNING
        .compare_exchange(false, true, Ordering::AcqRel, Ordering::Acquire)
        .is_err()
    {
        return;
    }
    let result = ensure_hardware_bridge_core(native, runner, runtime_host, cancellation);
    BRIDGE_REGISTRATION_RUNNING.store(false, Ordering::Release);
    if let Err(error) = result {
        logging::error(
            "hardware",
            "Hardware bridge registration failed",
            Some(&error),
        );
    }
}

fn ensure_hardware_bridge_core(
    native: &NativeCore,
    runner: &ProcessRunner,
    runtime_host: &Path,
    cancellation: &CancellationToken,
) -> io::Result<()> {
    if !process::is_elevated().unwrap_or(false)
        || runtime_host.as_os_str().is_empty()
        || !runtime_host.is_file()
        || !hardware_bridge::is_trusted_source_path(runtime_host)
    {
        return Ok(());
    }
    let runtime_host = absolute_path(runtime_host)?;
    fs::create_dir_all(paths::hardware_bridge_root())?;
    let expected = hardware_bridge::registration_value(&runtime_host)
        .ok_or_else(|| io::Error::new(io::ErrorKind::InvalidInput, "invalid bridge host path"))?;
    let current = hardware_bridge::read_registration(&paths::hardware_bridge_registration_path())?
        .unwrap_or_default();
    let mut created_this_call = false;
    if !hardware_bridge::registration_matches(&current, &expected) {
        let verdict = task_registration_verdict(native, runner, BRIDGE_TASK_NAME, cancellation)?;
        // A confirmed absence lets a fresh machine create the task; only an
        // unverifiable read must fail closed instead of replacing a task the
        // caller could not actually see.
        if !verdict.allows_creation() {
            return Err(io::Error::new(
                io::ErrorKind::PermissionDenied,
                "Hardware bridge registration change requires task verification",
            ));
        }
        if verdict == TaskRegistrationVerdict::Present {
            let end = runner.run(
                "schtasks.exe",
                &["/End", "/TN", BRIDGE_TASK_NAME],
                Some(Duration::from_secs(4)),
                cancellation,
            )?;
            if !end.success() {
                return Err(io::Error::other(format!(
                    "Hardware bridge task stop failed; registration left unchanged: {}",
                    process_detail(&end)
                )));
            }
        }
        let xml = build_hardware_bridge_task_xml(&runtime_host)?;
        write_utf16_atomic(&paths::hardware_bridge_task_xml_path(), &xml)?;
        let xml_file = paths::hardware_bridge_task_xml_path();
        let xml_path = path_text(&xml_file)?;
        let create = runner.run(
            "schtasks.exe",
            &["/Create", "/F", "/TN", BRIDGE_TASK_NAME, "/XML", xml_path],
            Some(Duration::from_secs(8)),
            cancellation,
        )?;
        if !create.success() {
            return Err(io::Error::other(format!(
                "Hardware bridge task registration failed: {}",
                process_detail(&create)
            )));
        }
        created_this_call = true;
        if let Err(error) =
            atomic_file::write_text_atomic(&paths::hardware_bridge_registration_path(), &expected)
        {
            logging::error(
                "hardware",
                "Hardware bridge registration stamp write failed",
                Some(&error),
            );
        }
    }

    let reader = HardwareTelemetrySnapshotReader::new(paths::hardware_bridge_snapshot_path());
    if hardware_bridge::try_read_fresh(&reader, 6 * TICKS_PER_SECOND, true)?.is_none() {
        if !created_this_call {
            let verdict =
                task_registration_verdict(native, runner, BRIDGE_TASK_NAME, cancellation)?;
            if verdict == TaskRegistrationVerdict::Unverifiable {
                return Err(io::Error::new(
                    io::ErrorKind::PermissionDenied,
                    "Hardware bridge task cannot be verified",
                ));
            }
            if verdict == TaskRegistrationVerdict::Absent {
                return Err(io::Error::other(
                    "Hardware bridge task is missing; registration stamp kept for retry",
                ));
            }
        }
        let start = runner.run(
            "schtasks.exe",
            &["/Run", "/TN", BRIDGE_TASK_NAME],
            Some(Duration::from_secs(5)),
            cancellation,
        )?;
        if !start.success() {
            return Err(io::Error::other(format!(
                "Hardware bridge task start failed: {}",
                process_detail(&start)
            )));
        }
    }
    Ok(())
}

pub fn build_hardware_bridge_task_xml(runtime_host: &Path) -> io::Result<String> {
    if !hardware_bridge::is_trusted_source_path(runtime_host) {
        return Err(io::Error::new(
            io::ErrorKind::InvalidInput,
            "Hardware bridge task requires the installed trusted RuntimeHost.",
        ));
    }
    let command = escape_xml(path_text(&absolute_path(runtime_host)?)?);
    Ok(format!(
        r#"<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo><Description>Spankyho Optimizer elevated hardware telemetry bridge</Description></RegistrationInfo>
  <Triggers><BootTrigger><Enabled>true</Enabled><Delay>PT10S</Delay></BootTrigger></Triggers>
  <Principals><Principal id="Author"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>StopExisting</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <RestartOnFailure><Interval>PT1M</Interval><Count>3</Count></RestartOnFailure>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context="Author"><Exec><Command>{command}</Command><Arguments>--hardware-telemetry-bridge</Arguments></Exec></Actions>
</Task>
"#
    ))
}

/// Read-only task verdict mirroring the managed `TaskRegistrationVerdict`:
/// `Absent` means a trusted source confirmed the task does not exist, so
/// creation may proceed; `Unverifiable` keeps the fail-closed behaviour for
/// tasks the caller could not actually see.
fn task_registration_verdict(
    native: &NativeCore,
    runner: &ProcessRunner,
    name: &str,
    cancellation: &CancellationToken,
) -> io::Result<TaskRegistrationVerdict> {
    if let Some(state) = native.get_task_state(name) {
        return Ok(if state.registered {
            TaskRegistrationVerdict::Present
        } else {
            TaskRegistrationVerdict::Absent
        });
    }
    let query = runner.run(
        "schtasks.exe",
        &["/Query", "/TN", name, "/FO", "LIST"],
        Some(Duration::from_secs(5)),
        cancellation,
    )?;
    Ok(if query.success() {
        TaskRegistrationVerdict::Present
    } else {
        TaskRegistrationVerdict::Unverifiable
    })
}

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
enum TaskRegistrationVerdict {
    Present,
    Absent,
    Unverifiable,
}

impl TaskRegistrationVerdict {
    /// Only a confirmed absence authorizes creation; an unverifiable read fails closed.
    fn allows_creation(self) -> bool {
        self != Self::Unverifiable
    }
}

fn cleanup_legacy_watchdog_tasks(
    native: &NativeCore,
    runner: &ProcessRunner,
    cancellation: &CancellationToken,
) {
    if !process::is_elevated().unwrap_or(false) {
        return;
    }
    for name in LEGACY_WATCHDOG_TASKS {
        if cancellation.is_cancelled() {
            return;
        }
        if native.delete_task(name) == 0 && !delete_needs_command_retry(native.get_task_xml(name)) {
            continue;
        }
        let _ = runner.run(
            "schtasks.exe",
            &["/Delete", "/TN", name, "/F"],
            Some(Duration::from_secs(3)),
            cancellation,
        );
    }
}

/// Only a read-back that proves the task still exists may fall back to the CLI;
/// a missing or unverifiable read-back must not retry the mutation.
fn delete_needs_command_retry(readback: TaskXmlRead) -> bool {
    matches!(readback, TaskXmlRead::Found(_))
}

fn process_detail(result: &crate::process_runner::ProcessResult) -> String {
    if result.stderr.is_empty() {
        result.stdout.clone()
    } else {
        result.stderr.clone()
    }
}

fn contains_ignore_case(source: &str, value: &str) -> bool {
    let source: Vec<u16> = source.encode_utf16().collect();
    let value: Vec<u16> = value.encode_utf16().collect();
    // SAFETY: Oba UTF-16 slice žijí po celé dobu porovnání.
    unsafe { FindStringOrdinal(FIND_FROMSTART, &source, &value, true) >= 0 }
}

fn absolute_path(path: &Path) -> io::Result<PathBuf> {
    std::path::absolute(path)
}

fn path_text(path: &Path) -> io::Result<&str> {
    path.to_str().ok_or_else(|| {
        io::Error::new(
            io::ErrorKind::InvalidInput,
            "executable path is not valid Unicode",
        )
    })
}

fn escape_xml(value: &str) -> String {
    value
        .replace('&', "&amp;")
        .replace('<', "&lt;")
        .replace('>', "&gt;")
        .replace('"', "&quot;")
        .replace('\'', "&apos;")
}

fn write_utf16_atomic(path: &Path, value: &str) -> io::Result<()> {
    let mut bytes = Vec::with_capacity(2 + value.len() * 2);
    bytes.extend_from_slice(&[0xFF, 0xFE]);
    for unit in value.encode_utf16() {
        bytes.extend_from_slice(&unit.to_le_bytes());
    }
    atomic_file::write_bytes_atomic(path, &bytes)
}

fn set_run_value(name: &str, value: &str) -> io::Result<()> {
    let key = open_run_key()?;
    let name = wide(name);
    let units: Vec<u16> = value.encode_utf16().chain(std::iter::once(0)).collect();
    let bytes: Vec<u8> = units.iter().flat_map(|unit| unit.to_le_bytes()).collect();
    // SAFETY: Klíč je platný, název i data žijí po celé volání a velikost je v bajtech.
    let status = unsafe {
        RegSetValueExW(
            key.0,
            PCWSTR(name.as_ptr()),
            None,
            REG_VALUE_TYPE(REG_SZ.0),
            Some(&bytes),
        )
    };
    registry_status(status)
}

fn delete_run_value(name: &str) -> io::Result<()> {
    let key = open_run_key()?;
    let name = wide(name);
    // SAFETY: Klíč je platný a název je null-terminated UTF-16.
    let status = unsafe { RegDeleteValueW(key.0, PCWSTR(name.as_ptr())) };
    if status == ERROR_FILE_NOT_FOUND {
        Ok(())
    } else {
        registry_status(status)
    }
}

fn open_run_key() -> io::Result<RegistryKey> {
    let subkey = wide(RUN_KEY);
    let mut handle = HKEY::default();
    // SAFETY: Cesta je null-terminated UTF-16 a handle je writable lokální proměnná.
    let status = unsafe {
        RegCreateKeyExW(
            HKEY_CURRENT_USER,
            PCWSTR(subkey.as_ptr()),
            None,
            PCWSTR::null(),
            REG_OPEN_CREATE_OPTIONS(0),
            KEY_SET_VALUE,
            None,
            &mut handle,
            None,
        )
    };
    registry_status(status)?;
    Ok(RegistryKey(handle))
}

fn registry_status(status: windows::Win32::Foundation::WIN32_ERROR) -> io::Result<()> {
    if status == ERROR_SUCCESS {
        Ok(())
    } else {
        Err(io::Error::from_raw_os_error(status.0 as i32))
    }
}

fn wide(value: &str) -> Vec<u16> {
    value.encode_utf16().chain(std::iter::once(0)).collect()
}

struct RegistryKey(HKEY);

impl Drop for RegistryKey {
    fn drop(&mut self) {
        // SAFETY: Instance vlastní pouze úspěšně otevřený klíč.
        let _ = unsafe { RegCloseKey(self.0) };
    }
}

#[cfg(test)]
mod tests;
