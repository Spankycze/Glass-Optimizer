use std::process::ExitStatus;
use std::time::Instant;

use crate::cancel::CancellationToken;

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

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub(crate) enum StopReason {
    TimedOut,
    Cancelled,
}

pub(crate) fn stop_reason(
    token: &CancellationToken,
    deadline: Option<Instant>,
) -> Option<StopReason> {
    if token.is_cancelled() {
        Some(StopReason::Cancelled)
    } else if deadline.is_some_and(|deadline| Instant::now() >= deadline) {
        Some(StopReason::TimedOut)
    } else {
        None
    }
}

pub(crate) fn empty_result(reason: StopReason) -> ProcessResult {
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
