use std::io;
use std::time::Duration;

use crate::cancel::{CancellationToken, WaitOutcome};
use crate::lianli_hid;
use crate::logging;
use crate::native::NativeCore;
use crate::paths;
use crate::process_runner;
use crate::sync::acquire_named_mutex;
use crate::time::{DotNetDateTime, TICKS_PER_SECOND};
use crate::watchdog;

const WATCHDOG_LOOP_MUTEX: &str = r"Local\SpankyhoOptimizer.FanWatchdogLoop.SingleInstance";
const STARTUP_GRACE: Duration = Duration::from_secs(4);
const POLL_INTERVAL: Duration = Duration::from_secs(15);

pub fn run(native: &NativeCore, cancellation: &CancellationToken) {
    if !lianli_hid::detect(native).present {
        start_ai_agent();
        return;
    }

    let running_version =
        watchdog::read_agent_version(&paths::fan_agent_file("fan-agent-version.txt"))
            .ok()
            .flatten();
    let needs_update = running_version
        .as_deref()
        .is_some_and(|running| watchdog::should_request_update(paths::version(), running));
    if needs_update {
        if let Err(error) = watchdog::ensure_agent_updated(paths::version()) {
            logging::error("lianli", "Fan watchdog update request failed", Some(&error));
        }
    } else if heartbeat_fresh(native, 30) {
        return;
    }

    logging::info(
        "lianli",
        if needs_update {
            format!(
                "FAN_WATCHDOG update required old={} new={}",
                running_version.as_deref().unwrap_or_default(),
                paths::version()
            )
        } else {
            "FAN_WATCHDOG stale heartbeat -> starting agent".to_owned()
        },
    );
    start_agent_if_needed(native);
    let _ = cancellation.sleep(Duration::from_millis(1200));
}

pub fn run_loop(native: &NativeCore, cancellation: &CancellationToken) -> io::Result<()> {
    if !lianli_hid::detect(native).present {
        start_ai_agent();
        return Ok(());
    }
    let Some(mutex) = acquire_named_mutex(WATCHDOG_LOOP_MUTEX, 0)? else {
        return Ok(());
    };

    logging::info("lianli", "FAN_WATCHDOG_LOOP_READY");
    if cancellation.sleep(STARTUP_GRACE) == WaitOutcome::Cancelled {
        mutex.release()?;
        return Ok(());
    }
    while !cancellation.is_cancelled() {
        let fresh = heartbeat_fresh(native, 30);
        if native.watchdog_should_restart(fresh).unwrap_or(true) {
            logging::info(
                "lianli",
                "FAN_WATCHDOG_LOOP stale heartbeat -> starting agent",
            );
            start_agent_if_needed(native);
        }
        if cancellation.sleep(POLL_INTERVAL) == WaitOutcome::Cancelled {
            break;
        }
    }
    mutex.release()
}

pub fn start_agent_if_needed(native: &NativeCore) {
    if !lianli_hid::detect(native).present {
        start_ai_agent();
        return;
    }
    if heartbeat_fresh(native, 20) {
        return;
    }
    start_agent("--fan-agent", "Fan agent");
}

pub fn start_ai_agent() {
    start_agent("--ai-agent", "AI agent");
}

fn heartbeat_fresh(native: &NativeCore, max_age_seconds: i64) -> bool {
    let now = DotNetDateTime::utc_now().ticks();
    watchdog::is_heartbeat_fresh(
        native,
        &paths::fan_agent_file("fan-agent-heartbeat.txt"),
        now,
        max_age_seconds * TICKS_PER_SECOND,
    )
}

fn start_agent(argument: &str, label: &str) {
    let executable = paths::runtime_host_path();
    if executable.as_os_str().is_empty() || !executable.is_file() {
        return;
    }
    if let Err(error) = process_runner::start_detached_with_arguments(&executable, &[argument]) {
        logging::error(
            if argument == "--ai-agent" {
                "ai-system"
            } else {
                "lianli"
            },
            format!("{label} start failed"),
            Some(&error),
        );
    }
}
