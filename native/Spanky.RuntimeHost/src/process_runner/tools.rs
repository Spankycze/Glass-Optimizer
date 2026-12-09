//! Allowlist resolution: which tools may run and where they really live.

use std::ffi::OsString;
use std::fs;
use std::io;
use std::os::windows::ffi::{OsStrExt, OsStringExt};
use std::path::{Component, Path, PathBuf};

use windows::Win32::Foundation::GetLastError;
use windows::Win32::System::SystemInformation::{GetSystemDirectoryW, GetWindowsDirectoryW};

const TRUSTED_WINDOWS_TOOLS: &[&str] = &[
    "powercfg.exe",
    "netsh.exe",
    "pnputil.exe",
    "dism.exe",
    "sfc.exe",
    "schtasks.exe",
    "sc.exe",
    "reg.exe",
    "wevtutil.exe",
    "ipconfig.exe",
    "whoami.exe",
    "taskkill.exe",
    "cmd.exe",
    "powershell.exe",
    "bcdedit.exe",
    "fsutil.exe",
    "cleanmgr.exe",
    "defrag.exe",
];

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub(super) enum ToolKind {
    Other,
    Cmd,
    PowerShell,
}

pub(super) struct SystemDirectories {
    pub(super) windows: PathBuf,
    pub(super) system32: PathBuf,
    pub(super) canonical_system32: PathBuf,
}

pub(super) struct ResolvedTool {
    pub(super) path: PathBuf,
    pub(super) kind: ToolKind,
    pub(super) trusted: bool,
    pub(super) directories: SystemDirectories,
}

pub(super) fn resolve_executable(file: &str) -> io::Result<ResolvedTool> {
    if file.is_empty() || file.as_bytes().contains(&0) {
        return Err(invalid_tool(
            file,
            "executable path is empty or contains NUL",
        ));
    }

    let supplied = Path::new(file);
    if supplied.is_absolute() || supplied.components().count() > 1 {
        return resolve_managed_tool(supplied);
    }

    let mut components = supplied.components();
    let Some(Component::Normal(name)) = components.next() else {
        return Err(invalid_tool(file, "executable must be a bare file name"));
    };
    if components.next().is_some() {
        return Err(invalid_tool(file, "executable must be a bare file name"));
    }
    let name = name
        .to_str()
        .ok_or_else(|| invalid_tool(file, "executable name is not valid UTF-8"))?;
    if !TRUSTED_WINDOWS_TOOLS
        .iter()
        .any(|trusted| name.eq_ignore_ascii_case(trusted))
    {
        return Err(invalid_tool(file, "executable is not allowlisted"));
    }

    let directories = system_directories()?;
    let path = trusted_tool_path(name, &directories, file)?;
    Ok(ResolvedTool {
        path,
        kind: tool_kind(name),
        trusted: true,
        directories,
    })
}

fn resolve_managed_tool(file: &Path) -> io::Result<ResolvedTool> {
    let label = file.to_string_lossy();
    if file.as_os_str().is_empty() || file.as_os_str().encode_wide().any(|unit| unit == 0) {
        return Err(invalid_tool(
            &label,
            "executable path is empty or contains NUL",
        ));
    }
    let name = file
        .file_name()
        .and_then(|name| name.to_str())
        .ok_or_else(|| invalid_tool(&label, "executable name is not valid UTF-8"))?;
    let trusted_name = is_trusted_tool(name);
    if file.is_absolute() || file.components().count() > 1 {
        let absolute = if file.is_absolute() {
            file.to_path_buf()
        } else {
            crate::paths::executable_directory().join(file)
        };
        if !absolute.is_file() {
            return Err(io::Error::new(
                io::ErrorKind::NotFound,
                format!("managed executable not found: {}", absolute.display()),
            ));
        }
        let directories = system_directories()?;
        if trusted_name {
            let expected = trusted_tool_path(name, &directories, &label)?;
            let actual = fs::canonicalize(&absolute)?;
            if actual != expected {
                return Err(invalid_tool(
                    &label,
                    "trusted executable resolved outside its canonical directory",
                ));
            }
            return Ok(ResolvedTool {
                path: expected,
                kind: tool_kind(name),
                trusted: true,
                directories,
            });
        }
        return Ok(ResolvedTool {
            path: absolute,
            kind: ToolKind::Other,
            trusted: false,
            directories,
        });
    }

    if trusted_name {
        return resolve_executable(name);
    }
    let absolute = crate::paths::executable_directory().join(file);
    if !absolute.is_file() {
        return Err(io::Error::new(
            io::ErrorKind::NotFound,
            format!("managed executable not found: {}", absolute.display()),
        ));
    }
    Ok(ResolvedTool {
        path: absolute,
        kind: ToolKind::Other,
        trusted: false,
        directories: system_directories()?,
    })
}

fn is_trusted_tool(name: &str) -> bool {
    TRUSTED_WINDOWS_TOOLS
        .iter()
        .any(|trusted| name.eq_ignore_ascii_case(trusted))
}

pub(super) fn tool_kind(name: &str) -> ToolKind {
    if name.eq_ignore_ascii_case("cmd.exe") {
        ToolKind::Cmd
    } else if name.eq_ignore_ascii_case("powershell.exe") {
        ToolKind::PowerShell
    } else {
        ToolKind::Other
    }
}

fn trusted_tool_path(
    name: &str,
    directories: &SystemDirectories,
    display: &str,
) -> io::Result<PathBuf> {
    let expected_parent = if tool_kind(name) == ToolKind::PowerShell {
        directories
            .canonical_system32
            .join("WindowsPowerShell")
            .join("v1.0")
    } else {
        directories.canonical_system32.clone()
    };
    let expected_parent = fs::canonicalize(expected_parent)?;
    let path = fs::canonicalize(expected_parent.join(name))?;
    if path.parent() != Some(expected_parent.as_path()) || !path.is_file() {
        return Err(invalid_tool(
            display,
            "resolved executable left its trusted directory",
        ));
    }
    Ok(path)
}

fn invalid_tool(file: &str, detail: &str) -> io::Error {
    io::Error::new(
        io::ErrorKind::InvalidInput,
        format!("trusted Windows tool {file:?} rejected: {detail}"),
    )
}

fn system_directories() -> io::Result<SystemDirectories> {
    let windows = query_directory(GetWindowsDirectoryW, "Windows directory")?;
    let system32 = query_directory(GetSystemDirectoryW, "System32 directory")?;
    let canonical_windows = fs::canonicalize(&windows)?;
    let canonical_system32 = fs::canonicalize(&system32)?;
    let is_system32 = canonical_system32
        .file_name()
        .and_then(|name| name.to_str())
        .is_some_and(|name| name.eq_ignore_ascii_case("System32"));
    if !is_system32 || canonical_system32.parent() != Some(canonical_windows.as_path()) {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            "Windows did not report the canonical System32 directory",
        ));
    }
    Ok(SystemDirectories {
        windows,
        system32,
        canonical_system32,
    })
}

fn query_directory(api: unsafe fn(Option<&mut [u16]>) -> u32, label: &str) -> io::Result<PathBuf> {
    let mut buffer = [0_u16; 32768];
    // SAFETY: The WinAPI receives this live buffer and its exact length.
    let length = unsafe { api(Some(&mut buffer)) };
    if length == 0 {
        return Err(io::Error::other(format!(
            "could not query {label}: {}",
            last_os_error()
        )));
    }
    if length as usize >= buffer.len() {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            format!("{label} exceeds the fixed buffer"),
        ));
    }
    let path = PathBuf::from(OsString::from_wide(&buffer[..length as usize]));
    if !path.is_absolute() {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            format!("{label} is not absolute"),
        ));
    }
    Ok(path)
}

fn last_os_error() -> io::Error {
    // SAFETY: GetLastError has no arguments and reads thread-local WinAPI state.
    io::Error::from_raw_os_error(unsafe { GetLastError() }.0 as i32)
}
