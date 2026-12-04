#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum Mode {
    PowerPlanGuard,
    NativeProbe,
    CsharpProbe,
    RustPolicyBenchmark,
    CsharpPolicyBenchmark,
    HardwareBridge,
    WatchdogLoop,
    Watchdog,
    FanAgent,
    AiAgent,
    Agent,
}

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub struct Options {
    pub mode: Mode,
    pub iterations: i32,
}

impl Options {
    pub fn parse(args: &[String]) -> Self {
        // Checked before the other modes: the guard carries a GUID and five
        // numbers, and a mode that starts the fan agent instead of repairing a
        // power plan would run as LocalSystem.
        let mode = if has_arg(args, crate::power_plan_guard::FLAG) {
            Mode::PowerPlanGuard
        } else if has_arg(args, "--startup-probe") {
            Mode::NativeProbe
        } else if has_arg(args, "--startup-probe-csharp") {
            Mode::CsharpProbe
        } else if has_arg(args, "--policy-bench-rust") {
            Mode::RustPolicyBenchmark
        } else if has_arg(args, "--policy-bench-csharp") {
            Mode::CsharpPolicyBenchmark
        } else if has_arg(args, "--hardware-telemetry-bridge") {
            Mode::HardwareBridge
        } else if has_arg(args, "--fan-watchdog-loop") {
            Mode::WatchdogLoop
        } else if has_arg(args, "--fan-watchdog") {
            Mode::Watchdog
        } else if has_arg(args, "--fan-agent") {
            Mode::FanAgent
        } else if has_arg(args, "--ai-agent") {
            Mode::AiAgent
        } else {
            Mode::Agent
        };

        let mut iterations = 1_000_000;
        for arg in args {
            if let Some(prefix) = arg.get(..13) {
                if prefix.eq_ignore_ascii_case("--iterations=") {
                    if let Ok(parsed) = arg[13..].parse::<i32>() {
                        if parsed > 0 {
                            iterations = parsed;
                        }
                    }
                }
            }
        }

        Self { mode, iterations }
    }

    pub fn is_watchdog(self) -> bool {
        matches!(self.mode, Mode::Watchdog | Mode::WatchdogLoop)
    }

    pub fn is_hardware_bridge(self) -> bool {
        matches!(self.mode, Mode::HardwareBridge)
    }
}

fn has_arg(args: &[String], expected: &str) -> bool {
    args.iter().any(|arg| arg.eq_ignore_ascii_case(expected))
}
