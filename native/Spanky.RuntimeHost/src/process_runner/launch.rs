use std::ffi::OsStr;
use std::io::{self};
use std::os::windows::ffi::OsStrExt;
use std::os::windows::process::CommandExt;
use std::path::Path;
use std::process::{Command, Stdio};
use std::sync::{Arc, OnceLock};
use std::thread::{self};
use std::time::{Duration, Instant};

use windows::core::PCWSTR;
use windows::Win32::Foundation::HWND;
use windows::Win32::System::Threading::CREATE_NO_WINDOW;
use windows::Win32::UI::Shell::{
    SE_ERR_ACCESSDENIED, SE_ERR_ASSOCINCOMPLETE, SE_ERR_DDEBUSY, SE_ERR_DDEFAIL, SE_ERR_DDETIMEOUT,
    SE_ERR_DLLNOTFOUND, SE_ERR_FNF, SE_ERR_NOASSOC, SE_ERR_OOM, SE_ERR_PNF, SE_ERR_SHARE,
};

use crate::cancel::CancellationToken;
use crate::logging;

use super::*;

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

/// A bounded process runner with one shared concurrency gate per instance.
#[derive(Clone, Debug)]

pub struct ProcessRunner {
    pub(crate) gate: Arc<ProcessGate>,
}

impl Default for ProcessRunner {
    fn default() -> Self {
        Self::new()
    }
}

impl ProcessRunner {
    pub fn new() -> Self {
        let processors = thread::available_parallelism()
            .map(|value| value.get())
            .unwrap_or(4);
        let concurrency = (processors / 2).clamp(4, 6);
        Self {
            gate: Arc::new(ProcessGate::new(concurrency)),
        }
    }

    /// Runs a Windows tool, resolving allowlisted bare names from System32.
    ///
    /// Each item in `arguments` is passed as one argument without shell
    /// parsing. The timeout budget starts before queue admission. Cancellation
    /// and timeout are reported in [`ProcessResult`], not as I/O errors.
    pub fn run(
        &self,
        file: &str,
        arguments: &[&str],
        timeout: Option<Duration>,
        cancellation: &CancellationToken,
    ) -> io::Result<ProcessResult> {
        self.run_with_environment(file, arguments, timeout, cancellation, &[])
    }

    pub fn run_with_environment(
        &self,
        file: &str,
        arguments: &[&str],
        timeout: Option<Duration>,
        cancellation: &CancellationToken,
        environment: &[(&str, Option<&str>)],
    ) -> io::Result<ProcessResult> {
        self.run_captured(
            file,
            arguments,
            timeout,
            cancellation,
            environment,
            StreamHooks::none(),
        )
    }

    /// Spustí nástroj a předá každý řádek stdout/stderr callbacku na čtecím vlákně.
    pub fn run_streaming<F, G>(
        &self,
        file: &str,
        arguments: &[&str],
        timeout: Option<Duration>,
        cancellation: &CancellationToken,
        on_stdout: F,
        on_stderr: G,
    ) -> io::Result<ProcessResult>
    where
        F: FnMut(&str) + Send + 'static,
        G: FnMut(&str) + Send + 'static,
    {
        self.run_captured(
            file,
            arguments,
            timeout,
            cancellation,
            &[],
            StreamHooks::new(Some(Box::new(on_stdout)), Some(Box::new(on_stderr))),
        )
    }

    fn run_captured(
        &self,
        file: &str,
        arguments: &[&str],
        timeout: Option<Duration>,
        cancellation: &CancellationToken,
        environment: &[(&str, Option<&str>)],
        hooks: StreamHooks,
    ) -> io::Result<ProcessResult> {
        let deadline = timeout.and_then(|timeout| Instant::now().checked_add(timeout));
        if let Some(reason) = stop_reason(cancellation, deadline) {
            return Ok(empty_result(reason));
        }

        let _permit = match self.gate.acquire(cancellation, deadline) {
            GateAcquire::Granted(permit) => permit,
            GateAcquire::Cancelled => return Ok(empty_result(StopReason::Cancelled)),
            GateAcquire::TimedOut => return Ok(empty_result(StopReason::TimedOut)),
        };

        if let Some(reason) = stop_reason(cancellation, deadline) {
            return Ok(empty_result(reason));
        }
        let tool = resolve_executable(file)?;
        if let Some(reason) = stop_reason(cancellation, deadline) {
            return Ok(empty_result(reason));
        }

        let mut child = match spawn_tool(&tool, arguments, true, environment, None) {
            Ok(child) => child,
            Err(error) => {
                logging::error("process", format!("START FAIL file={file}"), Some(&error));
                return Err(error);
            }
        };
        let mut readers = match ReaderGroup::start(&mut child, hooks) {
            Ok(readers) => readers,
            Err(error) => {
                terminate_tree(&mut child);
                logging::error(
                    "process",
                    format!("PIPE START FAIL file={file}"),
                    Some(&error),
                );
                return Err(error);
            }
        };

        let (mut exit_status, reason) = match wait_for_process(&mut child, cancellation, deadline) {
            Ok(outcome) => outcome,
            Err(error) => {
                terminate_tree(&mut child);
                let _ = readers.collect(Instant::now() + TERMINATION_TIMEOUT);
                return Err(error);
            }
        };

        if reason.is_some() {
            exit_status = terminate_tree(&mut child);
        }

        let drain_deadline = deadline
            .map(|deadline| deadline.min(Instant::now() + TERMINATION_TIMEOUT))
            .unwrap_or_else(|| Instant::now() + TERMINATION_TIMEOUT);
        let (stdout, stderr) = readers.collect(drain_deadline)?;
        let (timed_out, cancelled) = match reason {
            Some(StopReason::TimedOut) => (true, false),
            Some(StopReason::Cancelled) => (false, true),
            None => (false, false),
        };

        Ok(ProcessResult {
            exit_status,
            stdout: stdout.text,
            stderr: stderr.text,
            stdout_truncated: stdout.truncated,
            stderr_truncated: stderr.truncated,
            timed_out,
            cancelled,
        })
    }

    /// Opens `path` through the Windows shell without waiting for it to exit.
    pub fn start_detached(path: impl AsRef<Path>) -> io::Result<()> {
        start_detached(path)
    }

    /// Starts an existing absolute executable without shell parsing.
    pub fn start_detached_with_arguments(
        path: impl AsRef<Path>,
        arguments: &[&str],
    ) -> io::Result<()> {
        start_detached_with_arguments(path.as_ref(), arguments)
    }

    pub fn start_detached_with_options(
        path: impl AsRef<Path>,
        options: DetachedOptions<'_>,
    ) -> io::Result<()> {
        start_detached_with_options(path.as_ref(), options)
    }
}

pub(crate) static DEFAULT_RUNNER: OnceLock<ProcessRunner> = OnceLock::new();

/// Runs a trusted tool through the process-wide default concurrency gate.
pub fn run(
    file: &str,
    arguments: &[&str],
    timeout: Option<Duration>,
    cancellation: &CancellationToken,
) -> io::Result<ProcessResult> {
    DEFAULT_RUNNER
        .get_or_init(ProcessRunner::new)
        .run(file, arguments, timeout, cancellation)
}

pub fn run_with_environment(
    file: &str,
    arguments: &[&str],
    timeout: Option<Duration>,
    cancellation: &CancellationToken,
    environment: &[(&str, Option<&str>)],
) -> io::Result<ProcessResult> {
    DEFAULT_RUNNER
        .get_or_init(ProcessRunner::new)
        .run_with_environment(file, arguments, timeout, cancellation, environment)
}

/// Spustí nástroj přes procesově sdílenou bránu a rozesílá jeho řádky callbackům.
pub fn run_streaming<F, G>(
    file: &str,
    arguments: &[&str],
    timeout: Option<Duration>,
    cancellation: &CancellationToken,
    on_stdout: F,
    on_stderr: G,
) -> io::Result<ProcessResult>
where
    F: FnMut(&str) + Send + 'static,
    G: FnMut(&str) + Send + 'static,
{
    DEFAULT_RUNNER
        .get_or_init(ProcessRunner::new)
        .run_streaming(file, arguments, timeout, cancellation, on_stdout, on_stderr)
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

pub(crate) fn start_detached_impl(path: &Path, options: DetachedOptions<'_>) -> io::Result<()> {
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
pub(crate) fn shell_execute_failure(value: usize) -> io::Error {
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

pub(crate) fn shell_execute(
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
