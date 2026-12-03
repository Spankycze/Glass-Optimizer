use std::ffi::{c_void, OsStr, OsString};
use std::fs;
use std::io::{self, Read};
use std::os::windows::ffi::{OsStrExt, OsStringExt};
use std::os::windows::io::AsRawHandle;
use std::os::windows::process::CommandExt;
use std::panic::{catch_unwind, AssertUnwindSafe};
use std::path::{Component, Path, PathBuf};
use std::process::{Child, Command, ExitStatus, Stdio};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::mpsc::{self, Receiver, Sender};
use std::sync::{Arc, Condvar, Mutex, OnceLock};
use std::thread::{self, JoinHandle};
use std::time::{Duration, Instant};

use windows::core::PCWSTR;
use windows::Win32::Foundation::{GetLastError, HINSTANCE, HWND};
use windows::Win32::System::SystemInformation::{GetSystemDirectoryW, GetWindowsDirectoryW};
use windows::Win32::System::Threading::CREATE_NO_WINDOW;
use windows::Win32::UI::Shell::{
    SE_ERR_ACCESSDENIED, SE_ERR_ASSOCINCOMPLETE, SE_ERR_DDEBUSY, SE_ERR_DDEFAIL,
    SE_ERR_DDETIMEOUT, SE_ERR_DLLNOTFOUND, SE_ERR_FNF, SE_ERR_NOASSOC, SE_ERR_OOM, SE_ERR_PNF,
    SE_ERR_SHARE,
};

use crate::cancel::CancellationToken;
use crate::logging;

const MAX_STDOUT_BYTES: usize = 1024 * 1024;
const MAX_STDERR_BYTES: usize = 256 * 1024;
const POLL_INTERVAL: Duration = Duration::from_millis(10);
const QUEUE_CANCEL_POLL: Duration = Duration::from_millis(25);
const TERMINATION_TIMEOUT: Duration = Duration::from_secs(2);
const TASKKILL_TIMEOUT: Duration = Duration::from_secs(3);
const ERROR_BROKEN_PIPE: i32 = 109;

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

// These two imports deliberately use windows-link through windows 0.62.2. The
// corresponding windows features are not enabled in RuntimeHost's manifest,
// and changing that manifest is outside this module's scope.
windows::core::link!("kernel32.dll" "system" fn PeekNamedPipe(
    handle: *mut c_void,
    buffer: *mut c_void,
    buffer_size: u32,
    bytes_read: *mut u32,
    total_bytes_available: *mut u32,
    bytes_left_this_message: *mut u32
) -> i32);

windows::core::link!("shell32.dll" "system" fn ShellExecuteW(
    hwnd: HWND,
    operation: PCWSTR,
    file: PCWSTR,
    parameters: PCWSTR,
    directory: PCWSTR,
    show_command: i32
) -> HINSTANCE);

/// Outcome of a trusted Windows tool invocation.
#[derive(Clone, Debug, Eq, PartialEq)]
pub struct ProcessResult {
    /// `None` when cancellation or timeout happened before a process started,
    /// or when the process could not be reaped within the cleanup bound.
    pub exit_status: Option<ExitStatus>,
    /// UTF-8 text captured from at most [`MAX_STDOUT_BYTES`] output bytes.
    pub stdout: String,
    /// UTF-8 text captured from at most [`MAX_STDERR_BYTES`] output bytes.
    pub stderr: String,
    /// Whether stdout exceeded its byte bound or pipe EOF was not drained.
    pub stdout_truncated: bool,
    /// Whether stderr exceeded its byte bound or pipe EOF was not drained.
    pub stderr_truncated: bool,
    pub timed_out: bool,
    pub cancelled: bool,
}

impl ProcessResult {
    /// Returns true only for a completed, successful, non-cancelled run.
    pub fn success(&self) -> bool {
        !self.timed_out
            && !self.cancelled
            && self.exit_status.is_some_and(|status| status.success())
    }

    pub fn exit_code(&self) -> Option<i32> {
        self.exit_status.and_then(|status| status.code())
    }
}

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
    gate: Arc<ProcessGate>,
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

static DEFAULT_RUNNER: OnceLock<ProcessRunner> = OnceLock::new();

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
fn shell_execute_failure(value: usize) -> io::Error {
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
        SE_ERR_DDEFAIL => (io::ErrorKind::Other, "SE_ERR_DDEFAIL: the DDE conversation failed"),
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

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
enum StopReason {
    TimedOut,
    Cancelled,
}

fn stop_reason(token: &CancellationToken, deadline: Option<Instant>) -> Option<StopReason> {
    if token.is_cancelled() {
        Some(StopReason::Cancelled)
    } else if deadline.is_some_and(|deadline| Instant::now() >= deadline) {
        Some(StopReason::TimedOut)
    } else {
        None
    }
}

fn empty_result(reason: StopReason) -> ProcessResult {
    ProcessResult {
        exit_status: None,
        stdout: String::new(),
        stderr: String::new(),
        stdout_truncated: false,
        stderr_truncated: false,
        timed_out: reason == StopReason::TimedOut,
        cancelled: reason == StopReason::Cancelled,
    }
}

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
enum ToolKind {
    Other,
    Cmd,
    PowerShell,
}

struct SystemDirectories {
    windows: PathBuf,
    system32: PathBuf,
    canonical_system32: PathBuf,
}

struct ResolvedTool {
    path: PathBuf,
    kind: ToolKind,
    trusted: bool,
    directories: SystemDirectories,
}

fn resolve_executable(file: &str) -> io::Result<ResolvedTool> {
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

fn tool_kind(name: &str) -> ToolKind {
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

fn spawn_tool(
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

    let mut arguments = arguments.to_vec();
    if tool.kind == ToolKind::Cmd
        && !arguments
            .first()
            .and_then(|argument| argument.get(..2))
            .is_some_and(|prefix| prefix.eq_ignore_ascii_case("/d"))
    {
        arguments.insert(0, "/D");
    }
    command.args(arguments);
    command.spawn()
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

fn wait_for_process(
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

fn terminate_tree(child: &mut Child) -> Option<ExitStatus> {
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

#[derive(Debug)]
struct ProcessGate {
    state: Mutex<GateState>,
    changed: Condvar,
    limit: usize,
}

#[derive(Debug)]
struct GateState {
    active: usize,
}

impl ProcessGate {
    fn new(limit: usize) -> Self {
        Self {
            state: Mutex::new(GateState { active: 0 }),
            changed: Condvar::new(),
            limit,
        }
    }

    fn acquire(
        self: &Arc<Self>,
        cancellation: &CancellationToken,
        deadline: Option<Instant>,
    ) -> GateAcquire {
        if let Some(reason) = stop_reason(cancellation, deadline) {
            return match reason {
                StopReason::Cancelled => GateAcquire::Cancelled,
                StopReason::TimedOut => GateAcquire::TimedOut,
            };
        }

        let mut state = self
            .state
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner());
        loop {
            if let Some(reason) = stop_reason(cancellation, deadline) {
                return match reason {
                    StopReason::Cancelled => GateAcquire::Cancelled,
                    StopReason::TimedOut => GateAcquire::TimedOut,
                };
            }
            if state.active < self.limit {
                state.active += 1;
                return GateAcquire::Granted(ProcessPermit {
                    gate: Arc::clone(self),
                });
            }

            let remaining = deadline.map_or(QUEUE_CANCEL_POLL, |deadline| {
                deadline.saturating_duration_since(Instant::now())
            });
            if remaining.is_zero() {
                return GateAcquire::TimedOut;
            }
            let (next, _) = self
                .changed
                .wait_timeout(state, remaining.min(QUEUE_CANCEL_POLL))
                .unwrap_or_else(|poisoned| poisoned.into_inner());
            state = next;
        }
    }

    fn release(&self) {
        let mut state = self
            .state
            .lock()
            .unwrap_or_else(|poisoned| poisoned.into_inner());
        state.active -= 1;
        drop(state);
        self.changed.notify_one();
    }
}

enum GateAcquire {
    Granted(ProcessPermit),
    Cancelled,
    TimedOut,
}

struct ProcessPermit {
    gate: Arc<ProcessGate>,
}

impl Drop for ProcessPermit {
    fn drop(&mut self) {
        self.gate.release();
    }
}

struct CapturedStream {
    text: String,
    truncated: bool,
}

struct ReaderMessage {
    stderr: bool,
    result: io::Result<CapturedStream>,
}

type LineCallback = Box<dyn FnMut(&str) + Send>;

#[derive(Clone)]
struct StreamHook(Arc<Mutex<LineCallback>>);

impl StreamHook {
    fn invoke(&self, line: &str, stream: &str) {
        let outcome = {
            let mut callback = self
                .0
                .lock()
                .unwrap_or_else(|poisoned| poisoned.into_inner());
            catch_unwind(AssertUnwindSafe(|| callback(line)))
        };
        if outcome.is_err() {
            logging::error(
                "process",
                format!("Streaming {stream} callback failed"),
                None,
            );
        }
    }
}

#[derive(Clone, Default)]
struct StreamHooks {
    stdout: Option<StreamHook>,
    stderr: Option<StreamHook>,
}

impl StreamHooks {
    fn new(stdout: Option<LineCallback>, stderr: Option<LineCallback>) -> Self {
        Self {
            stdout: stdout.map(|callback| StreamHook(Arc::new(Mutex::new(callback)))),
            stderr: stderr.map(|callback| StreamHook(Arc::new(Mutex::new(callback)))),
        }
    }

    fn none() -> Self {
        Self::default()
    }
}

struct ReaderGroup {
    receiver: Receiver<ReaderMessage>,
    threads: Vec<JoinHandle<()>>,
    stop: Arc<AtomicBool>,
    remaining: usize,
}

impl ReaderGroup {
    fn start(child: &mut Child, hooks: StreamHooks) -> io::Result<Self> {
        let stdout = child.stdout.take().ok_or_else(|| {
            io::Error::new(io::ErrorKind::InvalidData, "child stdout was not piped")
        })?;
        let stderr = child.stderr.take().ok_or_else(|| {
            io::Error::new(io::ErrorKind::InvalidData, "child stderr was not piped")
        })?;
        let (sender, receiver) = mpsc::channel();
        let stop = Arc::new(AtomicBool::new(false));
        let stdout_thread = spawn_pipe_reader(
            stdout,
            MAX_STDOUT_BYTES,
            Arc::clone(&stop),
            sender.clone(),
            false,
            hooks.stdout,
        )?;
        let stderr_thread = match spawn_pipe_reader(
            stderr,
            MAX_STDERR_BYTES,
            Arc::clone(&stop),
            sender,
            true,
            hooks.stderr,
        ) {
            Ok(thread) => thread,
            Err(error) => {
                stop.store(true, Ordering::Release);
                let _ = stdout_thread.join();
                return Err(error);
            }
        };
        Ok(Self {
            receiver,
            threads: vec![stdout_thread, stderr_thread],
            stop,
            remaining: 2,
        })
    }

    fn collect(&mut self, deadline: Instant) -> io::Result<(CapturedStream, CapturedStream)> {
        let mut stdout = CapturedStream {
            text: String::new(),
            truncated: false,
        };
        let mut stderr = CapturedStream {
            text: String::new(),
            truncated: false,
        };
        let mut stdout_received = false;
        let mut stderr_received = false;
        let mut first_error = None;

        while self.remaining > 0 {
            let now = Instant::now();
            let wait = if now < deadline {
                (deadline.saturating_duration_since(now)).min(POLL_INTERVAL)
            } else {
                Duration::ZERO
            };
            match self.receiver.recv_timeout(wait) {
                Ok(message) => {
                    self.remaining -= 1;
                    accept_reader_message(
                        message,
                        &mut stdout,
                        &mut stderr,
                        &mut stdout_received,
                        &mut stderr_received,
                        &mut first_error,
                    );
                }
                Err(mpsc::RecvTimeoutError::Timeout) if now < deadline => {}
                Err(_) => break,
            }
        }

        if self.remaining > 0 {
            self.stop.store(true, Ordering::Release);
        }
        for thread in self.threads.drain(..) {
            let _ = thread.join();
        }
        while let Ok(message) = self.receiver.try_recv() {
            self.remaining = self.remaining.saturating_sub(1);
            accept_reader_message(
                message,
                &mut stdout,
                &mut stderr,
                &mut stdout_received,
                &mut stderr_received,
                &mut first_error,
            );
        }
        if !stdout_received {
            stdout.truncated = true;
        }
        if !stderr_received {
            stderr.truncated = true;
        }
        if let Some(error) = first_error {
            Err(error)
        } else {
            Ok((stdout, stderr))
        }
    }
}

fn accept_reader_message(
    message: ReaderMessage,
    stdout: &mut CapturedStream,
    stderr: &mut CapturedStream,
    stdout_received: &mut bool,
    stderr_received: &mut bool,
    first_error: &mut Option<io::Error>,
) {
    match message.result {
        Ok(stream) if message.stderr => {
            *stderr = stream;
            *stderr_received = true;
        }
        Ok(stream) => {
            *stdout = stream;
            *stdout_received = true;
        }
        Err(error) => {
            if message.stderr {
                *stderr_received = true;
            } else {
                *stdout_received = true;
            }
            if first_error.is_none() {
                *first_error = Some(error);
            }
        }
    }
}

fn spawn_pipe_reader<R>(
    mut stream: R,
    limit: usize,
    stop: Arc<AtomicBool>,
    sender: Sender<ReaderMessage>,
    stderr: bool,
    hook: Option<StreamHook>,
) -> io::Result<JoinHandle<()>>
where
    R: Read + AsRawHandle + Send + 'static,
{
    thread::Builder::new()
        .name(if stderr {
            "SpankyProcessStderr".to_string()
        } else {
            "SpankyProcessStdout".to_string()
        })
        .spawn(move || {
            let mut output = BoundedBuffer::new(limit, hook, stderr);
            let mut eof = false;
            let result = capture_pipe(&mut stream, &mut output, &stop, &mut eof);
            if result.is_ok() && eof {
                output.finish();
            }
            let captured = result.map(|()| {
                let truncated = output.overflowed || !eof;
                CapturedStream {
                    text: output.into_text(),
                    truncated,
                }
            });
            let _ = sender.send(ReaderMessage {
                stderr,
                result: captured,
            });
        })
}

fn capture_pipe<R: Read + AsRawHandle>(
    stream: &mut R,
    output: &mut BoundedBuffer,
    stop: &AtomicBool,
    eof: &mut bool,
) -> io::Result<()> {
    let mut chunk = [0_u8; 16 * 1024];
    loop {
        if stop.load(Ordering::Acquire) {
            return Ok(());
        }
        let mut available = 0_u32;
        let handle = stream.as_raw_handle();
        // SAFETY: `handle` is the live read end of the child's anonymous pipe.
        // Only the local `available` output pointer is non-null.
        let peeked = unsafe {
            PeekNamedPipe(
                handle,
                std::ptr::null_mut(),
                0,
                std::ptr::null_mut(),
                &mut available,
                std::ptr::null_mut(),
            )
        };
        if peeked == 0 {
            // SAFETY: GetLastError is read immediately after the failed FFI.
            let code = unsafe { GetLastError() }.0 as i32;
            if code == ERROR_BROKEN_PIPE {
                *eof = true;
                return Ok(());
            }
            return Err(io::Error::from_raw_os_error(code));
        }
        if available == 0 {
            thread::sleep(POLL_INTERVAL);
            continue;
        }

        let count = (available as usize).min(chunk.len());
        match stream.read(&mut chunk[..count]) {
            Ok(0) => {
                *eof = true;
                return Ok(());
            }
            Ok(read) => output.append(&chunk[..read]),
            Err(error) if error.kind() == io::ErrorKind::Interrupted => continue,
            Err(error) if error.kind() == io::ErrorKind::WouldBlock => {
                thread::sleep(POLL_INTERVAL);
            }
            Err(error) => return Err(error),
        }
    }
}

struct BoundedBuffer {
    text: String,
    bytes: usize,
    limit: usize,
    overflowed: bool,
    line: String,
    line_bytes: usize,
    pending_utf8: Vec<u8>,
    hook: Option<StreamHook>,
    stderr: bool,
}

impl BoundedBuffer {
    fn new(limit: usize, hook: Option<StreamHook>, stderr: bool) -> Self {
        Self {
            text: String::with_capacity(limit.min(16 * 1024)),
            bytes: 0,
            limit,
            overflowed: false,
            line: String::new(),
            line_bytes: 0,
            pending_utf8: Vec::with_capacity(4),
            hook,
            stderr,
        }
    }

    fn append(&mut self, chunk: &[u8]) {
        self.pending_utf8.extend_from_slice(chunk);
        loop {
            match std::str::from_utf8(&self.pending_utf8) {
                Ok(valid) => {
                    let valid = valid.to_owned();
                    self.pending_utf8.clear();
                    self.feed_text(&valid);
                    return;
                }
                Err(error) => {
                    let valid_up_to = error.valid_up_to();
                    let invalid_length = error.error_len();
                    if valid_up_to > 0 {
                        let valid =
                            String::from_utf8_lossy(&self.pending_utf8[..valid_up_to]).into_owned();
                        self.pending_utf8.drain(..valid_up_to);
                        self.feed_text(&valid);
                    }
                    match invalid_length {
                        Some(length) => {
                            self.pending_utf8.drain(..length);
                            self.feed_text("\u{FFFD}");
                        }
                        None => return,
                    }
                }
            }
        }
    }

    fn finish(&mut self) {
        if !self.pending_utf8.is_empty() {
            let replacement = String::from_utf8_lossy(&self.pending_utf8).into_owned();
            self.pending_utf8.clear();
            self.feed_text(&replacement);
        }
        if self.line_bytes > 0 {
            self.finish_line();
        }
    }

    fn feed_text(&mut self, text: &str) {
        for character in text.chars() {
            if character == '\n' {
                if self.line.ends_with('\r') {
                    self.line.pop();
                    self.line_bytes = self.line_bytes.saturating_sub(1);
                }
                self.finish_line();
                continue;
            }
            let width = character.len_utf8();
            if self.line_bytes + width <= self.limit {
                self.line.push(character);
                self.line_bytes += width;
            } else {
                self.overflowed = true;
            }
        }
    }

    fn finish_line(&mut self) {
        let remaining = self.limit.saturating_sub(self.bytes);
        if self.line_bytes + 2 <= remaining {
            self.text.push_str(&self.line);
            self.text.push_str("\r\n");
            self.bytes += self.line_bytes + 2;
        } else if remaining > 0 {
            let mut accepted = 0;
            for character in self.line.chars() {
                let width = character.len_utf8();
                if accepted + width > remaining {
                    break;
                }
                self.text.push(character);
                accepted += width;
            }
            self.bytes += accepted;
            if accepted < self.line_bytes {
                self.overflowed = true;
            }
        } else if self.line_bytes > 0 {
            self.overflowed = true;
        }
        if let Some(hook) = &self.hook {
            hook.invoke(&self.line, if self.stderr { "stderr" } else { "stdout" });
        }
        self.line.clear();
        self.line_bytes = 0;
    }

    fn into_text(self) -> String {
        self.text
    }
}
