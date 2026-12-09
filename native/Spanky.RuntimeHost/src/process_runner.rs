//! Bounded process runner for allowlisted Windows tools.
//!
//! Split along its seams: allowlist resolution and System32 verification in
//! `tools`, command construction with its hardened environment and tree
//! termination in `spawn`, the shared concurrency gate in `gate`, pipe draining
//! and line delivery in `stream`, shell and detached launches in `launch` and
//! the captured result with its stop reasons in `result`. Every public export,
//! byte bound and error message stays unchanged.

mod gate;
mod launch;
mod result;
mod spawn;
mod stream;
mod tools;

use std::io;
use std::path::Path;
use std::sync::{Arc, OnceLock};
use std::thread;
use std::time::{Duration, Instant};

use crate::cancel::CancellationToken;
use crate::logging;

use gate::{GateAcquire, ProcessGate};
use result::{empty_result, stop_reason, StopReason};
use spawn::{spawn_tool, terminate_tree, wait_for_process};
use stream::{ReaderGroup, StreamHooks};
use tools::resolve_executable;

pub use launch::{
    start_detached, start_detached_with_arguments, start_detached_with_options, DetachedOptions,
};
pub use result::ProcessResult;

const POLL_INTERVAL: Duration = Duration::from_millis(10);
const TERMINATION_TIMEOUT: Duration = Duration::from_secs(2);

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

#[cfg(test)]
mod tests;
