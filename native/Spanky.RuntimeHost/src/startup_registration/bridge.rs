use super::*;

pub(crate) fn ensure_hardware_bridge_registered(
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

pub(crate) fn ensure_hardware_bridge_core(
    native: &NativeCore,
    runner: &ProcessRunner,
    runtime_host: &Path,
    cancellation: &CancellationToken,
) -> io::Result<()> {
    if !bridge_source_is_usable(runtime_host) {
        return Ok(());
    }
    let runtime_host = absolute_path(runtime_host)?;
    fs::create_dir_all(paths::hardware_bridge_root())?;
    let expected = hardware_bridge::registration_value(&runtime_host)
        .ok_or_else(|| io::Error::new(io::ErrorKind::InvalidInput, "invalid bridge host path"))?;
    let current = hardware_bridge::read_registration(&paths::hardware_bridge_registration_path())?
        .unwrap_or_default();
    let created_this_call = if hardware_bridge::registration_matches(&current, &expected) {
        false
    } else {
        register_bridge_task(native, runner, &runtime_host, &expected, cancellation)?;
        true
    };
    start_bridge_task_if_stale(native, runner, created_this_call, cancellation)
}

/// Only an elevated host installed in the trusted Program Files location may own
/// the bridge task.
pub(crate) fn bridge_source_is_usable(runtime_host: &Path) -> bool {
    process::is_elevated().unwrap_or(false)
        && !runtime_host.as_os_str().is_empty()
        && runtime_host.is_file()
        && hardware_bridge::is_trusted_source_path(runtime_host)
}

/// Stops a running bridge, rewrites its task and stamps the registration this
/// call created.
pub(crate) fn register_bridge_task(
    native: &NativeCore,
    runner: &ProcessRunner,
    runtime_host: &Path,
    expected: &str,
    cancellation: &CancellationToken,
) -> io::Result<()> {
    let verdict = task_registration_verdict(native, runner, BRIDGE_TASK_NAME, cancellation)?;
    // A confirmed absence lets a fresh machine create the task; only an
    // unverifiable read must fail closed instead of replacing a task the caller
    // could not actually see.
    if verdict == TaskRegistrationVerdict::Unverifiable {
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
    let xml = build_hardware_bridge_task_xml(runtime_host)?;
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
    if let Err(error) =
        atomic_file::write_text_atomic(&paths::hardware_bridge_registration_path(), expected)
    {
        logging::error(
            "hardware",
            "Hardware bridge registration stamp write failed",
            Some(&error),
        );
    }
    Ok(())
}

/// Starts the bridge task when no fresh snapshot exists, refusing to touch a task
/// the caller cannot verify.
pub(crate) fn start_bridge_task_if_stale(
    native: &NativeCore,
    runner: &ProcessRunner,
    created_this_call: bool,
    cancellation: &CancellationToken,
) -> io::Result<()> {
    let reader = HardwareTelemetrySnapshotReader::new(paths::hardware_bridge_snapshot_path());
    if hardware_bridge::try_read_fresh(&reader, 6 * TICKS_PER_SECOND, true)?.is_some() {
        return Ok(());
    }
    if !created_this_call {
        let verdict = task_registration_verdict(native, runner, BRIDGE_TASK_NAME, cancellation)?;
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
