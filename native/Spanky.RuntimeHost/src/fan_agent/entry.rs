use super::helpers::*;
use super::runtime::*;
use super::*;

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

    let mut panic_restarts = 0u32;
    loop {
        if let AgentCycle::Done =
            run_agent_cycle(&native, ai_only, cancellation, &mut panic_restarts)?
        {
            return Ok(());
        }
    }
}

/// One mutex-protected agent lifetime: start, run, shut down, release.
enum AgentCycle {
    /// The loop starts a fresh runtime instead of returning.
    Restarted,
    Done,
}

pub(super) fn mutex_name_for(ai_only: bool) -> &'static str {
    if ai_only {
        AI_AGENT_MUTEX_NAME
    } else {
        FAN_AGENT_MUTEX_NAME
    }
}

// Po panicu uvnitř `runtime.run` zůstane `restart_requested` nepravdivé, takže
// původní kód vrátil chybu a proces skončil. Agenta tu startuje jen úloha
// s logon triggerem (`--fan-watchdog` úloha neexistuje a HKCU Run pro něj
// nezůstává), tedy po pádu celá vrstva mlčela až do dalšího přihlášení –
// důkaz: status JSON z 3. 10. při běžícím hostu. Paniku bereme jako žádost
// o restart, ale počtem omezenou, aby deterministická chyba nezpůsobila
// restartovací bouř procesů.
pub(super) fn should_restart_after_panic(panic_restarts: u32, cancelled: bool) -> bool {
    panic_restarts <= AGENT_LOOP_PANIC_RESTARTS && !cancelled
}

pub(super) fn should_run_transparent_restart(
    restart_requested: bool,
    ai_only: bool,
    cleanup_ok: bool,
    release_ok: bool,
) -> bool {
    restart_requested && !ai_only && cleanup_ok && release_ok
}

fn start_runtime(native: &Arc<NativeCore>, ai_only: bool) -> io::Result<AgentRuntime> {
    match catch_unwind(AssertUnwindSafe(|| {
        AgentRuntime::new(Arc::clone(native), ai_only)
    })) {
        Ok(runtime) => Ok(runtime),
        Err(payload) => {
            let message = format!(
                "Fan/AI agent initialization panicked: {}",
                logging::panic_detail_boxed(&payload)
            );
            logging::error("runtime-host", message.clone(), None);
            Err(io::Error::other(message))
        }
    }
}

struct RuntimeRun {
    restart_requested: bool,
    restart_from_panic: bool,
    error: Option<io::Error>,
}

fn run_runtime(
    runtime: &mut AgentRuntime,
    cancellation: &CancellationToken,
    panic_restarts: &mut u32,
) -> RuntimeRun {
    match catch_unwind(AssertUnwindSafe(|| runtime.run(cancellation))) {
        Ok(Ok(restart_requested)) => RuntimeRun {
            restart_requested,
            restart_from_panic: false,
            error: None,
        },
        Ok(Err(error)) => RuntimeRun {
            restart_requested: false,
            restart_from_panic: false,
            error: Some(error),
        },
        Err(payload) => {
            let message = format!(
                "Fan/AI agent loop panicked: {}",
                logging::panic_detail_boxed(&payload)
            );
            logging::error("runtime-host", message.clone(), None);
            *panic_restarts += 1;
            let restart_from_panic =
                should_restart_after_panic(*panic_restarts, cancellation.is_cancelled());
            RuntimeRun {
                restart_requested: false,
                restart_from_panic,
                error: Some(io::Error::other(message)),
            }
        }
    }
}

fn fold_error(result: &io::Result<()>, message: &str, first_error: &mut Option<io::Error>) {
    let Err(error) = result else {
        return;
    };
    logging::error("runtime-host", message, Some(error));
    if first_error.is_none() {
        *first_error = Some(io::Error::new(error.kind(), error.to_string()));
    }
}

fn run_agent_cycle(
    native: &Arc<NativeCore>,
    ai_only: bool,
    cancellation: &CancellationToken,
    panic_restarts: &mut u32,
) -> io::Result<AgentCycle> {
    let Some(mutex) = sync::acquire_named_mutex(mutex_name_for(ai_only), 0)? else {
        return Ok(AgentCycle::Done);
    };
    if cancellation.is_cancelled() {
        return Ok(AgentCycle::Done);
    }
    let mut runtime = match start_runtime(native, ai_only) {
        Ok(runtime) => runtime,
        Err(error) => {
            let _ = mutex.release();
            return Err(error);
        }
    };

    let run = run_runtime(&mut runtime, cancellation, panic_restarts);
    let mut first_error = run.error;
    let cleanup_result = runtime.shutdown();
    fold_error(
        &cleanup_result,
        "Fan/AI agent cleanup failed",
        &mut first_error,
    );
    let release_result = mutex.release();
    fold_error(
        &release_result,
        "Fan/AI singleton mutex release failed",
        &mut first_error,
    );

    // Obnova smyčky má stejnou podmínku jako transparentní restart: nejdřív
    // musí být odpojená pozadí Writers a uvolněný singleton mutex. Zpoždění
    // se záměrně neruší, patří k již schválené transakci.
    if run.restart_from_panic && cleanup_result.is_ok() && release_result.is_ok() {
        logging::info(
            "runtime-host",
            format!("AGENT_LOOP_RESTARTED panics={}", *panic_restarts),
        );
        std::thread::sleep(RESTART_DELAY);
        return Ok(AgentCycle::Restarted);
    }

    if !ai_only {
        remove_agent_files();
    }

    if should_run_transparent_restart(
        run.restart_requested,
        ai_only,
        cleanup_result.is_ok(),
        release_result.is_ok(),
    ) {
        std::thread::sleep(RESTART_DELAY);
        watchdog_runtime::start_agent_if_needed(native);
    }

    match first_error {
        Some(error) => Err(error),
        None => Ok(AgentCycle::Done),
    }
}

pub fn run_ai_agent(native: Arc<NativeCore>, cancellation: &CancellationToken) -> io::Result<()> {
    run_agent(native, true, cancellation)
}

pub(super) fn lock_ai_system(
    service: &Arc<Mutex<AiSystemResourceManagerService>>,
) -> MutexGuard<'_, AiSystemResourceManagerService> {
    service
        .lock()
        .unwrap_or_else(|poisoned| poisoned.into_inner())
}
