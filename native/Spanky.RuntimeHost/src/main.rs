// Windows GUI subsystem: the scheduled task launches the host in the user
// session and a console-subsystem binary would flash an empty console window.
// Probes communicate via exit codes; logs go to files, not stdout.
#![windows_subsystem = "windows"]

use std::sync::{Arc, OnceLock};

use windows::core::BOOL;
use windows::Win32::System::Console::SetConsoleCtrlHandler;

use spanky_runtime_host::args::{Mode, Options};
use spanky_runtime_host::cancel::CancellationToken;
use spanky_runtime_host::logging;
use spanky_runtime_host::native::NativeCore;
use spanky_runtime_host::{
    fan_agent, hardware_bridge, policy, power_plan_guard, process, watchdog_runtime,
};

static CONSOLE_TOKEN: OnceLock<CancellationToken> = OnceLock::new();

fn main() {
    let code = run();
    logging::shutdown();
    std::process::exit(code);
}

fn run() -> i32 {
    let args: Vec<String> = std::env::args().skip(1).collect();
    let options = Options::parse(&args);

    if let Some(code) = run_probe(options) {
        return code;
    }

    logging::init(logging::performance_logging_enabled(&args));
    process::configure_low_overhead_process();

    let native = match load_native() {
        Some(native) => native,
        None => return 1,
    };
    // The power plan guard runs at boot and at logon, including in Session 0
    // where the agent policy deliberately keeps the fan/AI loops off: the plan
    // has to be repaired before any user session can notice it. Dispatching it
    // before the session check is what lets it exit with its own code.
    if matches!(options.mode, Mode::PowerPlanGuard) {
        return power_plan_guard::run(&args, &native, &CancellationToken::new());
    }
    let session_id = match runtime_session_id() {
        Some(session_id) => session_id,
        None => return 1,
    };
    if !should_run_native(&native, session_id, options) {
        log_session0_exit(session_id, options.mode);
        return 0;
    }

    let native = Arc::new(native);
    let cancellation = CancellationToken::new();
    let _console = ConsoleCancellation::install(cancellation.clone());
    run_mode(options.mode, native, &cancellation)
}

/// Probe and benchmark modes answer before logging, session checks or a native
/// load, so `None` means "keep going as an agent".
fn run_probe(options: Options) -> Option<i32> {
    match options.mode {
        Mode::CsharpProbe => Some(policy::run_probe(false, None)),
        Mode::CsharpPolicyBenchmark => Some(policy::run_policy_benchmark(
            false,
            None,
            options.iterations,
        )),
        Mode::NativeProbe | Mode::RustPolicyBenchmark => {
            let native = NativeCore::load().ok();
            Some(if matches!(options.mode, Mode::NativeProbe) {
                policy::run_probe(true, native.as_ref())
            } else {
                policy::run_policy_benchmark(true, native.as_ref(), options.iterations)
            })
        }
        _ => None,
    }
}

fn load_native() -> Option<NativeCore> {
    match NativeCore::load() {
        Ok(native) => Some(native),
        Err(error) => {
            logging::error("runtime-host", "Native core load failed", Some(&error));
            None
        }
    }
}

fn runtime_session_id() -> Option<i32> {
    match process::current_session_id() {
        Ok(session_id) => Some(session_id as i32),
        Err(error) => {
            logging::error(
                "runtime-host",
                "Session identity query failed",
                Some(&error),
            );
            None
        }
    }
}

fn should_run_native(native: &NativeCore, session_id: i32, options: Options) -> bool {
    policy::should_run_native(
        native,
        session_id,
        options.is_watchdog(),
        matches!(options.mode, Mode::WatchdogLoop),
        options.is_hardware_bridge(),
    )
}

fn log_session0_exit(session_id: i32, mode: Mode) {
    logging::info(
        "runtime-host",
        format!(
            "RUNTIMEHOST_SESSION0_LEGACY_EXIT session={session_id} watchdog={} watchdogLoop={}",
            matches!(mode, Mode::Watchdog),
            matches!(mode, Mode::WatchdogLoop)
        ),
    );
}

fn run_mode(mode: Mode, native: Arc<NativeCore>, cancellation: &CancellationToken) -> i32 {
    let result = match mode {
        Mode::HardwareBridge => {
            hardware_bridge::run(cancellation.clone()).map(|ran| i32::from(!ran))
        }
        Mode::WatchdogLoop => watchdog_runtime::run_loop(&native, cancellation).map(|_| 0),
        Mode::Watchdog => {
            request_agent_update();
            watchdog_runtime::run(&native, cancellation);
            Ok(0)
        }
        Mode::FanAgent | Mode::Agent => {
            fan_agent::run_agent(native, false, cancellation).map(|_| 0)
        }
        Mode::AiAgent => fan_agent::run_ai_agent(native, cancellation).map(|_| 0),
        Mode::NativeProbe
        | Mode::CsharpProbe
        | Mode::RustPolicyBenchmark
        | Mode::CsharpPolicyBenchmark => unreachable!("probe modes returned above"),
        Mode::PowerPlanGuard => unreachable!("power plan guard returned above"),
    };
    match result {
        Ok(code) => code,
        Err(error) => {
            logging::error(
                "runtime-host",
                "Runtime host terminated unexpectedly",
                Some(&error),
            );
            1
        }
    }
}

fn request_agent_update() {
    if let Err(error) =
        spanky_runtime_host::watchdog::ensure_agent_updated(spanky_runtime_host::paths::version())
    {
        logging::error(
            "lianli",
            "Fan agent update restart request failed",
            Some(&error),
        );
    }
}

struct ConsoleCancellation;

impl ConsoleCancellation {
    fn install(token: CancellationToken) -> Self {
        let _ = CONSOLE_TOKEN.set(token);
        // SAFETY: Handler je platná funkce po celý život procesu a příznak true
        // říká Windows, aby tuto instanci použil pro ovládací události konzole.
        let _ = unsafe { SetConsoleCtrlHandler(Some(console_control_handler), true) };
        Self
    }
}

impl Drop for ConsoleCancellation {
    fn drop(&mut self) {
        // SAFETY: Odstraňujeme právě vlastní registraci této funkce.
        let _ = unsafe { SetConsoleCtrlHandler(Some(console_control_handler), false) };
    }
}

unsafe extern "system" fn console_control_handler(_control_type: u32) -> BOOL {
    if let Some(token) = CONSOLE_TOKEN.get() {
        token.cancel();
    }
    BOOL::from(true)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn options(mode: Mode) -> Options {
        Options {
            mode,
            iterations: 5,
        }
    }

    #[test]
    fn only_probe_and_benchmark_modes_answer_before_the_agent_path() {
        for mode in [
            Mode::Agent,
            Mode::FanAgent,
            Mode::AiAgent,
            Mode::Watchdog,
            Mode::WatchdogLoop,
            Mode::HardwareBridge,
            Mode::PowerPlanGuard,
        ] {
            assert!(run_probe(options(mode)).is_none(), "{mode:?}");
        }
    }

    #[test]
    fn a_console_event_cancels_the_installed_token() {
        let token = CancellationToken::new();
        let _installed = ConsoleCancellation::install(token.clone());
        // SAFETY: The handler only reads the process-wide token slot.
        let handled = unsafe { console_control_handler(0) };
        assert!(handled.as_bool());
        assert!(token.is_cancelled());
    }
}
