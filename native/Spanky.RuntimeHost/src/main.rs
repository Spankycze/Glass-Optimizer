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

    match options.mode {
        Mode::CsharpProbe => return policy::run_probe(false, None),
        Mode::CsharpPolicyBenchmark => {
            return policy::run_policy_benchmark(false, None, options.iterations);
        }
        Mode::NativeProbe | Mode::RustPolicyBenchmark => {
            let native = NativeCore::load().ok();
            return if matches!(options.mode, Mode::NativeProbe) {
                policy::run_probe(true, native.as_ref())
            } else {
                policy::run_policy_benchmark(true, native.as_ref(), options.iterations)
            };
        }
        _ => {}
    }

    logging::init(logging::performance_logging_enabled(&args));
    process::configure_low_overhead_process();

    let native = match NativeCore::load() {
        Ok(native) => native,
        Err(error) => {
            logging::error("runtime-host", "Native core load failed", Some(&error));
            return 1;
        }
    };
    // The power plan guard runs at boot and at logon, including in Session 0
    // where the agent policy deliberately keeps the fan/AI loops off: the plan
    // has to be repaired before any user session can notice it. Dispatching it
    // here, before `should_run_native`, is what lets it exit with its own code
    // instead of silently returning 0.
    if matches!(options.mode, Mode::PowerPlanGuard) {
        return power_plan_guard::run(&args, &native, &CancellationToken::new());
    }
    let session_id = match process::current_session_id() {
        Ok(session_id) => session_id as i32,
        Err(error) => {
            logging::error(
                "runtime-host",
                "Session identity query failed",
                Some(&error),
            );
            return 1;
        }
    };
    let should_run = policy::should_run_native(
        &native,
        session_id,
        options.is_watchdog(),
        matches!(options.mode, Mode::WatchdogLoop),
        options.is_hardware_bridge(),
    );
    if !should_run {
        logging::info(
            "runtime-host",
            format!(
                "RUNTIMEHOST_SESSION0_LEGACY_EXIT session={session_id} watchdog={} watchdogLoop={}",
                matches!(options.mode, Mode::Watchdog),
                matches!(options.mode, Mode::WatchdogLoop)
            ),
        );
        return 0;
    }

    let native = Arc::new(native);
    let cancellation = CancellationToken::new();
    let _console = ConsoleCancellation::install(cancellation.clone());
    let result = match options.mode {
        Mode::HardwareBridge => {
            hardware_bridge::run(cancellation.clone()).map(|ran| i32::from(!ran))
        }
        Mode::WatchdogLoop => watchdog_runtime::run_loop(&native, &cancellation).map(|_| 0),
        Mode::Watchdog => {
            if let Err(error) = spanky_runtime_host::watchdog::ensure_agent_updated(
                spanky_runtime_host::paths::version(),
            ) {
                logging::error(
                    "lianli",
                    "Fan agent update restart request failed",
                    Some(&error),
                );
            }
            watchdog_runtime::run(&native, &cancellation);
            Ok(0)
        }
        Mode::FanAgent => fan_agent::run_agent(native, false, &cancellation).map(|_| 0),
        Mode::AiAgent => fan_agent::run_ai_agent(native, &cancellation).map(|_| 0),
        Mode::Agent => fan_agent::run_agent(native, false, &cancellation).map(|_| 0),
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
