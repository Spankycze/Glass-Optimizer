//! Detached launches: shell opens and direct executable starts.

use std::ffi::OsStr;
use std::io;
use std::os::windows::ffi::OsStrExt;
use std::os::windows::process::CommandExt;
use std::path::Path;
use std::process::{Command, Stdio};

use windows::core::PCWSTR;
use windows::Win32::Foundation::{HINSTANCE, HWND};
use windows::Win32::System::Threading::CREATE_NO_WINDOW;
use windows::Win32::UI::Shell::{
    SE_ERR_ACCESSDENIED, SE_ERR_ASSOCINCOMPLETE, SE_ERR_DDEBUSY, SE_ERR_DDEFAIL, SE_ERR_DDETIMEOUT,
    SE_ERR_DLLNOTFOUND, SE_ERR_FNF, SE_ERR_NOASSOC, SE_ERR_OOM, SE_ERR_PNF, SE_ERR_SHARE,
};

use crate::logging;

// This import deliberately uses windows-link through windows 0.62.2. The
// corresponding windows feature is not enabled in RuntimeHost's manifest,
// and changing that manifest is outside this module's scope.
windows::core::link!("shell32.dll" "system" fn ShellExecuteW(
    hwnd: HWND,
    operation: PCWSTR,
    file: PCWSTR,
    parameters: PCWSTR,
    directory: PCWSTR,
    show_command: i32
) -> HINSTANCE);

/// Volby pro samostatné spuštění bez čekání na ukončení procesu.
pub struct DetachedOptions<'a> {
    pub arguments: &'a str,
    pub use_shell_execute: bool,
    pub verb: Option<&'a str>,
    pub working_directory: Option<&'a Path>,
}

impl Default for DetachedOptions<'_> {
    fn default() -> Self {
        Self {
            arguments: "",
            use_shell_execute: true,
            verb: None,
            working_directory: None,
        }
    }
}

/// Opens a document, URL, folder, or application through the Windows shell.
pub fn start_detached(path: impl AsRef<Path>) -> io::Result<()> {
    start_detached_with_options(
        path.as_ref(),
        DetachedOptions {
            use_shell_execute: true,
            ..DetachedOptions::default()
        },
    )
}

fn start_detached_impl(path: &Path, options: DetachedOptions<'_>) -> io::Result<()> {
    if path.as_os_str().is_empty() {
        return Err(io::Error::new(
            io::ErrorKind::InvalidInput,
            "detached path is empty",
        ));
    }
    if path.as_os_str().encode_wide().any(|unit| unit == 0)
        || options.arguments.contains('\0')
        || options.verb.is_some_and(|verb| verb.contains('\0'))
        || options
            .working_directory
            .is_some_and(|directory| directory.as_os_str().encode_wide().any(|unit| unit == 0))
    {
        return Err(io::Error::new(
            io::ErrorKind::InvalidInput,
            "detached start data contains NUL",
        ));
    }

    let executable = if path.is_absolute() {
        path.to_path_buf()
    } else {
        crate::paths::executable_directory().join(path)
    };
    let directory = options
        .working_directory
        .map(Path::to_path_buf)
        .or_else(|| {
            executable
                .parent()
                .map(Path::to_path_buf)
                .or_else(|| Some(crate::paths::executable_directory()))
        });
    if options.use_shell_execute {
        return shell_execute(
            &executable,
            Some(options.arguments),
            options.verb,
            directory.as_deref(),
        );
    }

    let mut command = Command::new(&executable);
    command
        .raw_arg(options.arguments)
        .stdin(Stdio::null())
        .stdout(Stdio::null())
        .stderr(Stdio::null())
        .creation_flags(CREATE_NO_WINDOW.0);
    if let Some(directory) = directory {
        command.current_dir(directory);
    }
    let child = command.spawn()?;
    drop(child);
    Ok(())
}

pub fn start_detached_with_options(path: &Path, options: DetachedOptions<'_>) -> io::Result<()> {
    start_detached_impl(path, options)
}

/// `ShellExecuteW` does not fail with Win32 error codes: only a return value above
/// 32 means the shell started something, and everything up to 32 is one of the
/// `SE_ERR_*` constants from shellapi.h. Handing that number to
/// `io::Error::from_raw_os_error` therefore printed "(os error 0)" - the text of
/// success - for a call that carried no code at all, and "(os error 2)" where the
/// shell actually meant `SE_ERR_FNF`. The kinds stay the ones callers already
/// match on (missing object and path keep `NotFound`), so only the cause the
/// journal carries changes.
pub(super) fn shell_execute_failure(value: usize) -> io::Error {
    let (kind, reason) = match value as u32 {
        SE_ERR_FNF => (
            io::ErrorKind::NotFound,
            "SE_ERR_FNF: the shell object was not found",
        ),
        SE_ERR_PNF => (
            io::ErrorKind::NotFound,
            "SE_ERR_PNF: the shell path was not found",
        ),
        SE_ERR_ACCESSDENIED => (
            io::ErrorKind::PermissionDenied,
            "SE_ERR_ACCESSDENIED: the shell refused this verb",
        ),
        SE_ERR_OOM => (
            io::ErrorKind::OutOfMemory,
            "SE_ERR_OOM: the shell ran out of memory",
        ),
        SE_ERR_DLLNOTFOUND => (
            io::ErrorKind::NotFound,
            "SE_ERR_DLLNOTFOUND: a shell extension DLL is missing",
        ),
        SE_ERR_SHARE => (
            io::ErrorKind::Other,
            "SE_ERR_SHARE: a sharing violation blocked the shell",
        ),
        SE_ERR_ASSOCINCOMPLETE => (
            io::ErrorKind::InvalidInput,
            "SE_ERR_ASSOCINCOMPLETE: the file association is incomplete",
        ),
        SE_ERR_DDETIMEOUT => (
            io::ErrorKind::TimedOut,
            "SE_ERR_DDETIMEOUT: the DDE conversation timed out",
        ),
        SE_ERR_DDEFAIL => (
            io::ErrorKind::Other,
            "SE_ERR_DDEFAIL: the DDE conversation failed",
        ),
        SE_ERR_DDEBUSY => (
            io::ErrorKind::WouldBlock,
            "SE_ERR_DDEBUSY: the DDE target is busy",
        ),
        SE_ERR_NOASSOC => (
            io::ErrorKind::InvalidInput,
            "SE_ERR_NOASSOC: no application is associated with the object",
        ),
        _ => (
            io::ErrorKind::Other,
            "ShellExecuteW returned a value outside the SE_ERR_* table",
        ),
    };
    io::Error::new(kind, format!("{reason} (ShellExecuteW return {value})"))
}

fn shell_execute(
    path: &Path,
    arguments: Option<&str>,
    verb: Option<&str>,
    directory: Option<&Path>,
) -> io::Result<()> {
    let wide = |value: &OsStr| {
        let mut units: Vec<u16> = value.encode_wide().collect();
        units.push(0);
        units
    };
    let path_wide = wide(path.as_os_str());
    let arguments_wide = arguments.map(|value| wide(OsStr::new(value)));
    let verb_wide = verb.map(|value| wide(OsStr::new(value)));
    let directory_wide = directory.map(|value| wide(value.as_os_str()));

    // SAFETY: Všechny UTF-16 buffery jsou nulou ukončené a žijí po celé volání;
    // chybějící volby předávají null a ShellExecuteW je jen čte.
    let result = unsafe {
        ShellExecuteW(
            HWND::default(),
            verb_wide
                .as_ref()
                .map_or(PCWSTR::null(), |value| PCWSTR(value.as_ptr())),
            PCWSTR(path_wide.as_ptr()),
            arguments_wide
                .as_ref()
                .map_or(PCWSTR::null(), |value| PCWSTR(value.as_ptr())),
            directory_wide
                .as_ref()
                .map_or(PCWSTR::null(), |value| PCWSTR(value.as_ptr())),
            1,
        )
    };
    let value = result.0 as usize;
    if value <= 32 {
        let error = shell_execute_failure(value);
        logging::error(
            "process",
            format!(
                "DETACHED START FAIL file={}",
                path.file_name()
                    .unwrap_or(path.as_os_str())
                    .to_string_lossy()
            ),
            Some(&error),
        );
        return Err(error);
    }
    Ok(())
}

pub fn start_detached_with_arguments(path: &Path, arguments: &[&str]) -> io::Result<()> {
    if !path.is_absolute() || !path.is_file() {
        return Err(io::Error::new(
            io::ErrorKind::NotFound,
            "detached executable must be an existing absolute file",
        ));
    }
    if arguments.iter().any(|argument| argument.contains('\0')) {
        return Err(io::Error::new(
            io::ErrorKind::InvalidInput,
            "detached argument contains NUL",
        ));
    }

    let mut command = Command::new(path);
    command
        .args(arguments)
        .stdin(Stdio::null())
        .stdout(Stdio::null())
        .stderr(Stdio::null())
        .creation_flags(CREATE_NO_WINDOW.0);
    if let Some(parent) = path.parent() {
        command.current_dir(parent);
    }
    let child = command.spawn()?;
    drop(child);
    Ok(())
}
