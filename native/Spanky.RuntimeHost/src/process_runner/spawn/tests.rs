//! Unit coverage for the `spawn.rs` pieces that need no live child.

use std::path::PathBuf;
use std::process::Command;

use super::super::tools::{ResolvedTool, SystemDirectories, ToolKind};
use super::*;

fn directories() -> SystemDirectories {
    SystemDirectories {
        windows: PathBuf::from("C:\\Windows"),
        system32: PathBuf::from("C:\\Windows\\System32"),
        canonical_system32: PathBuf::from("C:\\Windows\\System32"),
    }
}

fn tool(kind: ToolKind, trusted: bool) -> ResolvedTool {
    ResolvedTool {
        path: PathBuf::from("C:\\Windows\\System32\\cmd.exe"),
        kind,
        trusted,
        directories: directories(),
    }
}

fn environment_value(command: &Command, name: &str) -> Option<String> {
    command
        .get_envs()
        .find(|(key, _)| key.eq_ignore_ascii_case(name))
        .and_then(|(_, value)| value)
        .map(|value| value.to_string_lossy().into_owned())
}

#[test]
fn a_trusted_tool_gets_its_own_environment_pinned() {
    let mut command = Command::new("cmd.exe");
    harden_environment(&mut command, &tool(ToolKind::Cmd, true));

    assert_eq!(
        environment_value(&command, "PATH").as_deref(),
        Some(
            "C:\\Windows\\System32;C:\\Windows;C:\\Windows\\System32\\Wbem;C:\\Windows\\System32\\WindowsPowerShell\\v1.0"
        )
    );
    assert_eq!(
        environment_value(&command, "PATHEXT").as_deref(),
        Some(".COM;.EXE;.BAT;.CMD")
    );
    assert_eq!(
        environment_value(&command, "SystemRoot").as_deref(),
        Some("C:\\Windows")
    );
    assert_eq!(
        environment_value(&command, "WINDIR").as_deref(),
        Some("C:\\Windows")
    );
    assert_eq!(environment_value(&command, "PSModulePath"), None);
}

#[test]
fn powershell_also_gets_its_module_path() {
    let mut command = Command::new("powershell.exe");
    harden_environment(&mut command, &tool(ToolKind::PowerShell, true));

    assert_eq!(
        environment_value(&command, "PSModulePath").as_deref(),
        Some("C:\\Windows\\System32\\WindowsPowerShell\\v1.0\\Modules")
    );
}

#[test]
fn a_caller_cannot_override_a_protected_variable() {
    let error = spawn_tool(
        &tool(ToolKind::Cmd, true),
        &["/C", "echo"],
        true,
        &[("path", Some("C:\\Temp"))],
        None,
    )
    .expect_err("protected variable");

    assert_eq!(error.kind(), std::io::ErrorKind::InvalidInput);
}

#[test]
fn cmd_gets_the_quiet_prefix_once() {
    assert_eq!(
        command_arguments(ToolKind::Cmd, &["/C", "ver"]),
        ["/D", "/C", "ver"]
    );
    assert_eq!(
        command_arguments(ToolKind::Cmd, &["/d", "/C", "ver"]),
        ["/d", "/C", "ver"]
    );
    assert_eq!(command_arguments(ToolKind::Other, &["-h"]), ["-h"]);
}
