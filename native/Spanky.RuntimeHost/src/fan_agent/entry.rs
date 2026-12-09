use std::fs;
use std::io;
use std::panic::{catch_unwind, AssertUnwindSafe};
use std::sync::Arc;

use crate::cancel::CancellationToken;
use crate::lianli_hid;
use crate::logging;
use crate::native::NativeCore;
use crate::paths;
use crate::sync;
use crate::watchdog_runtime;

use super::runtime::AgentRuntime;
use super::{AGENT_LOOP_PANIC_RESTARTS, RESTART_DELAY};

pub const FAN_AGENT_MUTEX_NAME: &str = r"Local\SpankyhoOptimizer.FanAgent.SingleInstance";
pub const AI_AGENT_MUTEX_NAME: &str = r"Local\SpankyhoOptimizer.AiAgent.SingleInstance";

pub fn run_agent(
    native: Arc<NativeCore>,
    ai_only: bool,
    cancellation: &CancellationToken,
) -> io::Result<()> {
    if cancellation.is_cancelled() {
        return Ok(());
    }
    if !ai_only && !lianli_hid::detect(&native).present {
        return run_ai_agent(native, cancellation);
    }

    let mutex_name = if ai_only {
        AI_AGENT_MUTEX_NAME
    } else {
        FAN_AGENT_MUTEX_NAME
    };

    // Po panicu uvnitř `runtime.run` zůstane `restart_requested` nepravdivé,
    // takže původní kód vrátil chybu a proces skončil. Agenta tu startuje jen
    // úloha s logon triggerem (`--fan-watchdog` úloha neexistuje a HKCU Run pro
    // něj nezůstává), tedy po pádu celá vrstva mlčela až do dalšího přihlášení –
    // důkaz: status JSON z 3. 10. při běžícím hostu. Paniku bereme jako žádost o
    // restart, ale počtem omezenou, aby deterministická chyba nezpůsobila
    // restartovací bouř procesů.
    let mut panic_restarts = 0u32;
    loop {
        let Some(mutex) = sync::acquire_named_mutex(mutex_name, 0)? else {
            return Ok(());
        };
        if cancellation.is_cancelled() {
            return Ok(());
        }

        let runtime_result = catch_unwind(AssertUnwindSafe(|| {
            AgentRuntime::new(Arc::clone(&native), ai_only)
        }));
        let mut runtime = match runtime_result {
            Ok(runtime) => runtime,
            Err(payload) => {
                let detail = logging::panic_detail_boxed(&payload);
                logging::error(
                    "runtime-host",
                    format!("Fan/AI agent initialization panicked: {detail}"),
                    None,
                );
                let _ = mutex.release();
                return Err(io::Error::other(format!(
                    "Fan/AI agent initialization panicked: {detail}"
                )));
            }
        };

        let run_result = catch_unwind(AssertUnwindSafe(|| runtime.run(cancellation)));
        let mut restart_from_panic = false;
        let (restart_requested, mut first_error) = match run_result {
            Ok(Ok(restart)) => (restart, None),
            Ok(Err(error)) => (false, Some(error)),
            Err(payload) => {
                let detail = logging::panic_detail_boxed(&payload);
                logging::error(
                    "runtime-host",
                    format!("Fan/AI agent loop panicked: {detail}"),
                    None,
                );
                panic_restarts += 1;
                restart_from_panic =
                    panic_restarts <= AGENT_LOOP_PANIC_RESTARTS && !cancellation.is_cancelled();
                (
                    false,
                    Some(io::Error::other(format!(
                        "Fan/AI agent loop panicked: {detail}"
                    ))),
                )
            }
        };

        let cleanup_result = runtime.shutdown();
        if let Err(error) = &cleanup_result {
            logging::error("runtime-host", "Fan/AI agent cleanup failed", Some(error));
            if first_error.is_none() {
                first_error = Some(io::Error::new(error.kind(), error.to_string()));
            }
        }
        let release_result = mutex.release();
        if let Err(error) = &release_result {
            logging::error(
                "runtime-host",
                "Fan/AI singleton mutex release failed",
                Some(error),
            );
            if first_error.is_none() {
                first_error = Some(io::Error::new(error.kind(), error.to_string()));
            }
        }

        // Obnova smyčky má stejnou podmínku jako transparentní restart: nejdřív
        // musí být odpojená pozadí Writers a uvolněný singleton mutex. Zpoždění
        // se záměrně neruší, patří k již schválené transakci.
        if restart_from_panic && cleanup_result.is_ok() && release_result.is_ok() {
            logging::info(
                "runtime-host",
                format!("AGENT_LOOP_RESTARTED panics={panic_restarts}"),
            );
            std::thread::sleep(RESTART_DELAY);
            continue;
        }

        if !ai_only {
            remove_agent_files();
        }

        if restart_requested && !ai_only && cleanup_result.is_ok() && release_result.is_ok() {
            std::thread::sleep(RESTART_DELAY);
            watchdog_runtime::start_agent_if_needed(&native);
        }

        return match first_error {
            Some(error) => Err(error),
            None => Ok(()),
        };
    }
}

pub fn run_ai_agent(native: Arc<NativeCore>, cancellation: &CancellationToken) -> io::Result<()> {
    run_agent(native, true, cancellation)
}

fn remove_agent_files() {
    for name in ["fan-agent-heartbeat.txt", "fan-agent-health.json"] {
        let path = paths::fan_agent_file(name);
        match fs::remove_file(&path) {
            Ok(()) => {}
            Err(error) if error.kind() == io::ErrorKind::NotFound => {}
            Err(error) => logging::error(
                "lianli",
                format!("Fan agent cleanup could not remove {}", path.display()),
                Some(&error),
            ),
        }
    }
}
