use super::*;

pub(crate) fn ensure_fan_agent_task_registered(
    native: &NativeCore,
    runner: &ProcessRunner,
    executable: &Path,
    cancellation: &CancellationToken,
) -> bool {
    match register_fan_agent_task(native, runner, executable, cancellation) {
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

/// Registers the fan task unless the store already carries a current one.
pub(crate) fn register_fan_agent_task(
    native: &NativeCore,
    runner: &ProcessRunner,
    executable: &Path,
    cancellation: &CancellationToken,
) -> io::Result<bool> {
    let sid = process::current_user_sid()?;
    if sid.is_empty() {
        return Ok(false);
    }
    let task_path = format!(r"\{FAN_TASK_NAME}");
    match existing_fan_task(native, &task_path, executable) {
        Some(true) => return Ok(true),
        Some(false) => {}
        None => return Ok(false),
    }
    let xml = build_fan_agent_task_xml(executable, &sid)?;
    if native.register_task_from_xml(FAN_TASK_NAME, &xml) == 0 {
        return Ok(true);
    }
    register_fan_task_via_schtasks(runner, &xml, cancellation)
}

/// `Some(true)` when the stored task already matches this executable and its
/// policy, `Some(false)` when it must be registered, and `None` when the task
/// store could not be read well enough to decide.
pub(crate) fn existing_fan_task(
    native: &NativeCore,
    task_path: &str,
    executable: &Path,
) -> Option<bool> {
    match native.get_task_xml(task_path) {
        TaskXmlRead::Found(existing) => Some(fan_task_is_current(&existing, executable)),
        TaskXmlRead::Missing => Some(false),
        TaskXmlRead::Refused(_) | TaskXmlRead::NoVerdict => None,
    }
}

/// The markers a current fan task carries; a task missing any of them is
/// replaced instead of trusted.
pub(crate) fn fan_task_is_current(xml: &str, executable: &Path) -> bool {
    !xml.trim().is_empty()
        && contains_ignore_case(xml, &executable.display().to_string())
        && contains_ignore_case(xml, "--fan-agent")
        && contains_ignore_case(xml, "RestartOnFailure")
        && contains_ignore_case(xml, "LogonTrigger")
}

/// Writes the task XML where `schtasks` can read it and creates the task.
pub(crate) fn register_fan_task_via_schtasks(
    runner: &ProcessRunner,
    xml: &str,
    cancellation: &CancellationToken,
) -> io::Result<bool> {
    let xml_path = paths::local_app_data_root().join("fan-agent-task.xml");
    write_utf16_atomic(&xml_path, xml)?;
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
