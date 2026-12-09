//! Coverage for the paths the recent commits touched: the stop reasons the
//! capture loop reports instead of an I/O error, the allowlist refusal that
//! happens before a child starts, the split's output and line wiring, and the
//! `SE_ERR_*` mapping `ShellExecuteW` failures gained over bare Win32 codes.

use std::io;
use std::path::Path;
use std::sync::atomic::{AtomicUsize, Ordering};
use std::sync::{Arc, Mutex, MutexGuard};
use std::time::Duration;

use windows::Win32::UI::Shell::{
    SE_ERR_ACCESSDENIED, SE_ERR_ASSOCINCOMPLETE, SE_ERR_DDEBUSY, SE_ERR_DDEFAIL, SE_ERR_DDETIMEOUT,
    SE_ERR_DLLNOTFOUND, SE_ERR_FNF, SE_ERR_NOASSOC, SE_ERR_OOM, SE_ERR_PNF, SE_ERR_SHARE,
};

use crate::cancel::CancellationToken;

use super::*;

fn cancelled_token() -> CancellationToken {
    let cancellation = CancellationToken::new();
    cancellation.cancel();
    cancellation
}

fn lock<T>(value: &Mutex<T>) -> MutexGuard<'_, T> {
    value
        .lock()
        .unwrap_or_else(|poisoned| poisoned.into_inner())
}

#[test]
fn a_cancelled_run_is_reported_before_the_tool_is_resolved() {
    // Zrušení se vyhodnocuje před allowlistem; jinak by volající dostal
    // `InvalidInput` místo výsledku s `cancelled`.
    let result = ProcessRunner::new()
        .run(
            "not-an-allowlisted-tool.exe",
            &[],
            Some(Duration::from_secs(5)),
            &cancelled_token(),
        )
        .expect("cancelled run must not be an I/O error");

    assert!(result.cancelled);
    assert!(!result.timed_out);
    assert!(result.exit_status.is_none());
    assert!(result.stdout.is_empty() && result.stderr.is_empty());
    assert!(!result.stdout_truncated && !result.stderr_truncated);
    assert!(!result.success());
}

#[test]
fn an_expired_deadline_is_a_timeout_and_not_an_error() {
    let result = ProcessRunner::new()
        .run(
            "cmd.exe",
            &["/C", "echo", "late"],
            Some(Duration::ZERO),
            &CancellationToken::new(),
        )
        .expect("expired deadline must not be an I/O error");

    assert!(result.timed_out);
    assert!(!result.cancelled);
    assert!(result.exit_code().is_none());
    assert!(!result.success());
}

#[test]
fn cancellation_wins_over_an_expired_deadline() {
    let result = ProcessRunner::new()
        .run(
            "cmd.exe",
            &["/C", "echo", "late"],
            Some(Duration::ZERO),
            &cancelled_token(),
        )
        .expect("cancelled run must not be an I/O error");

    assert!(result.cancelled);
    assert!(!result.timed_out);
}

#[test]
fn an_empty_or_unlisted_tool_is_refused_before_spawning() {
    for name in ["", "notepad.exe", "cmd.exe\0"] {
        let error = ProcessRunner::new()
            .run(name, &[], None, &CancellationToken::new())
            .expect_err("unlisted tool must be refused");
        assert_eq!(error.kind(), io::ErrorKind::InvalidInput, "{name:?}");
    }
}

#[test]
fn a_finished_tool_keeps_its_captured_output_and_exit_code() {
    let result = ProcessRunner::new()
        .run(
            "cmd.exe",
            &["/C", "echo", "runtime-host"],
            None,
            &CancellationToken::new(),
        )
        .expect("cmd.exe is allowlisted");

    assert!(result.success(), "{result:?}");
    assert_eq!(result.exit_code(), Some(0));
    assert_eq!(result.stdout.trim_end(), "runtime-host");
    assert!(result.stderr.is_empty());
    assert!(!result.stdout_truncated && !result.stderr_truncated);
}

#[test]
fn streaming_delivers_each_line_to_the_matching_callback() {
    let lines = Arc::new(Mutex::new(Vec::new()));
    let stdout_lines = Arc::clone(&lines);
    let stderr_lines = Arc::new(AtomicUsize::new(0));
    let stderr_count = Arc::clone(&stderr_lines);

    let result = ProcessRunner::new()
        .run_streaming(
            "cmd.exe",
            &["/C", "echo runtime-host"],
            None,
            &CancellationToken::new(),
            move |line| lock(&stdout_lines).push(line.to_string()),
            move |_| {
                stderr_count.fetch_add(1, Ordering::SeqCst);
            },
        )
        .expect("cmd.exe is allowlisted");

    assert!(result.success(), "{result:?}");
    assert_eq!(*lock(&lines), ["runtime-host".to_string()]);
    assert_eq!(stderr_lines.load(Ordering::SeqCst), 0);
}

#[test]
fn a_cancelled_streaming_run_delivers_no_lines() {
    let lines = Arc::new(AtomicUsize::new(0));
    let stdout_lines = Arc::clone(&lines);

    let result = ProcessRunner::new()
        .run_streaming(
            "cmd.exe",
            &["/C", "echo runtime-host"],
            Some(Duration::from_secs(5)),
            &cancelled_token(),
            move |_| {
                stdout_lines.fetch_add(1, Ordering::SeqCst);
            },
            |_| {},
        )
        .expect("cancelled run must not be an I/O error");

    assert!(result.cancelled);
    assert_eq!(lines.load(Ordering::SeqCst), 0);
}

#[test]
fn detached_start_data_is_validated_before_the_shell_runs() {
    let empty = start_detached_with_options(Path::new(""), DetachedOptions::default())
        .expect_err("empty path must be refused");
    assert_eq!(empty.kind(), io::ErrorKind::InvalidInput);

    let nul_argument = DetachedOptions {
        arguments: "a\0b",
        ..DetachedOptions::default()
    };
    let nul = start_detached_with_options(Path::new("runtime-host-missing"), nul_argument)
        .expect_err("NUL argument must be refused");
    assert_eq!(nul.kind(), io::ErrorKind::InvalidInput);

    let relative = start_detached_with_arguments(Path::new("runtime-host-missing.exe"), &[])
        .expect_err("relative executable must be refused");
    assert_eq!(relative.kind(), io::ErrorKind::NotFound);

    let executable = std::env::current_exe().expect("current test executable");
    let nul = start_detached_with_arguments(&executable, &["a\0b"])
        .expect_err("NUL argument must be refused");
    assert_eq!(nul.kind(), io::ErrorKind::InvalidInput);
}

#[test]
fn shell_failures_keep_the_kind_callers_match_on() {
    // `ShellExecuteW` hlásí hodnoty `<= 32` jako `SE_ERR_*`, ne jako Win32 kódy;
    // přímé `from_raw_os_error` z nich dělalo „(os error 0)" i nesmyslné druhy.
    let cases = [
        (SE_ERR_FNF, io::ErrorKind::NotFound),
        (SE_ERR_PNF, io::ErrorKind::NotFound),
        (SE_ERR_DLLNOTFOUND, io::ErrorKind::NotFound),
        (SE_ERR_ACCESSDENIED, io::ErrorKind::PermissionDenied),
        (SE_ERR_OOM, io::ErrorKind::OutOfMemory),
        (SE_ERR_SHARE, io::ErrorKind::Other),
        (SE_ERR_ASSOCINCOMPLETE, io::ErrorKind::InvalidInput),
        (SE_ERR_DDETIMEOUT, io::ErrorKind::TimedOut),
        (SE_ERR_DDEFAIL, io::ErrorKind::Other),
        (SE_ERR_DDEBUSY, io::ErrorKind::WouldBlock),
        (SE_ERR_NOASSOC, io::ErrorKind::InvalidInput),
        (0, io::ErrorKind::Other),
    ];
    for (code, kind) in cases {
        let error = super::launch::shell_execute_failure(code as usize);
        assert_eq!(error.kind(), kind, "SE_ERR {code}");
        let text = error.to_string();
        assert!(
            text.contains(&format!("ShellExecuteW return {code}")),
            "{text}"
        );
        assert!(!text.contains("os error"), "{text}");
    }
}
