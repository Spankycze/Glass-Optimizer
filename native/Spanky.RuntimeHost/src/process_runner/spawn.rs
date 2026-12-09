//! Command construction, environment hardening and tree termination.

use std::ffi::OsString;
use std::io;
use std::os::windows::process::CommandExt;
use std::path::{Path, PathBuf};
use std::process::{Child, Command, ExitStatus, Stdio};
use std::thread;
use std::time::{Duration, Instant};

use windows::Win32::System::Threading::CREATE_NO_WINDOW;

use crate::cancel::CancellationToken;
use crate::logging;

use super::result::{stop_reason, StopReason};
use super::tools::{resolve_executable, ResolvedTool, ToolKind};
use super::{POLL_INTERVAL, TERMINATION_TIMEOUT};

const TASKKILL_TIMEOUT: Duration = Duration::from_secs(3);

pub(super) fn spawn_tool(
    tool: &ResolvedTool,
    arguments: &[&str],
    capture_output: bool,
    environment: &[(&str, Option<&str>)],
    working_directory: Option<&Path>,
) -> io::Result<Child> {
    let mut command = Command::new(&tool.path);
    let working_directory = working_directory
        .map(Path::to_path_buf)
        .or_else(|| tool.path.parent().map(Path::to_path_buf))
        .unwrap_or_else(crate::paths::executable_directory);
    command
        .stdin(Stdio::null())
        .creation_flags(CREATE_NO_WINDOW.0)
        .current_dir(working_directory);
    if capture_output {
        command.stdout(Stdio::piped()).stderr(Stdio::piped());
    } else {
        command.stdout(Stdio::null()).stderr(Stdio::null());
    }
    for (name, value) in environment {
        if ["PATH", "PATHEXT", "SystemRoot", "WINDIR", "PSModulePath"]
            .iter()
            .any(|protected| name.eq_ignore_ascii_case(protected))
        {
            return Err(io::Error::new(
                io::ErrorKind::InvalidInput,
                format!("cannot override protected environment variable {name}"),
            ));
        }
        match value {
            Some(value) => command.env(name, value),
            None => command.env_remove(name),
        };
    }
    // Chráněné proměnné se nastavují až poslední, aby volající nemohl oslabit
    // prostředí důvěryhodného systémového nástroje.
    if tool.trusted {
        harden_environment(&mut command, tool);
    }

    command.args(command_arguments(tool.kind, arguments));
    command.spawn()
}

fn command_arguments<'a>(kind: ToolKind, arguments: &[&'a str]) -> Vec<&'a str> {
    let mut arguments = arguments.to_vec();
    if kind == ToolKind::Cmd
        && !arguments
            .first()
            .and_then(|argument| argument.get(..2))
            .is_some_and(|prefix| prefix.eq_ignore_ascii_case("/d"))
    {
        arguments.insert(0, "/D");
    }
    arguments
}

fn harden_environment(command: &mut Command, tool: &ResolvedTool) {
    let system32 = &tool.directories.system32;
    let windows = &tool.directories.windows;
    let powershell = system32.join("WindowsPowerShell").join("v1.0");
    let path_entries = [
        system32.clone(),
        windows.clone(),
        system32.join("Wbem"),
        powershell.clone(),
    ];
    command.env("PATH", join_path_list(&path_entries));
    command.env("PATHEXT", ".COM;.EXE;.BAT;.CMD");
    command.env("SystemRoot", windows);
    command.env("WINDIR", windows);
    if tool.kind == ToolKind::PowerShell {
        command.env("PSModulePath", powershell.join("Modules"));
    }
}

fn join_path_list(paths: &[PathBuf]) -> OsString {
    let mut value = OsString::new();
    for (index, path) in paths.iter().enumerate() {
        if index > 0 {
            value.push(";");
        }
        value.push(path.as_os_str());
    }
    value
}

pub(super) fn wait_for_process(
    child: &mut Child,
    cancellation: &CancellationToken,
    deadline: Option<Instant>,
) -> io::Result<(Option<ExitStatus>, Option<StopReason>)> {
    loop {
        if let Some(status) = child.try_wait()? {
            return Ok((Some(status), None));
        }
        if let Some(reason) = stop_reason(cancellation, deadline) {
            return Ok((None, Some(reason)));
        }

        let mut delay = POLL_INTERVAL;
        if let Some(deadline) = deadline {
            let remaining = deadline.saturating_duration_since(Instant::now());
            if remaining.is_zero() {
                return Ok((None, Some(StopReason::TimedOut)));
            }
            delay = delay.min(remaining);
        }
        // The token sleep wakes immediately on cancellation and blocks between
        // process checks; it is not a busy loop.
        let _ = cancellation.sleep(delay);
    }
}

pub(super) fn terminate_tree(child: &mut Child) -> Option<ExitStatus> {
    if let Ok(Some(status)) = child.try_wait() {
        return Some(status);
    }

    let pid = child.id().to_string();
    let taskkill_result = resolve_executable("taskkill.exe").and_then(|tool| {
        let mut killer = spawn_tool(&tool, &["/PID", &pid, "/T", "/F"], false, &[], None)?;
        let deadline = Instant::now() + TASKKILL_TIMEOUT;
        loop {
            match killer.try_wait()? {
                Some(status) => return Ok(Some(status)),
                None if Instant::now() >= deadline => {
                    let _ = killer.kill();
                    let _ = killer.wait();
                    return Ok(None);
                }
                None => thread::sleep(POLL_INTERVAL),
            }
        }
    });
    match taskkill_result {
        Ok(Some(status)) if status.success() => {}
        Ok(status) => logging::error(
            "process",
            format!(
                "TASKKILL FAIL pid={pid} status={:?}",
                status.and_then(|status| status.code())
            ),
            None,
        ),
        Err(error) => logging::error(
            "process",
            format!("TASKKILL START/WAIT FAIL pid={pid}"),
            Some(&error),
        ),
    }

    let deadline = Instant::now() + TERMINATION_TIMEOUT;
    loop {
        match child.try_wait() {
            Ok(Some(status)) => return Some(status),
            Ok(None) if Instant::now() >= deadline => {
                // taskkill is the tree-kill mechanism. This is only a last
                // resort for the root process if the trusted helper failed.
                let _ = child.kill();
                break;
            }
            Ok(None) => thread::sleep(POLL_INTERVAL),
            Err(error) => {
                logging::error(
                    "process",
                    format!("PROCESS WAIT FAIL pid={pid}"),
                    Some(&error),
                );
                let _ = child.kill();
                break;
            }
        }
    }

    let deadline = Instant::now() + TERMINATION_TIMEOUT;
    loop {
        match child.try_wait() {
            Ok(Some(status)) => return Some(status),
            Ok(None) if Instant::now() >= deadline => return None,
            Ok(None) => thread::sleep(POLL_INTERVAL),
            Err(_) => return None,
        }
    }
}

#[cfg(test)]
mod tests;
