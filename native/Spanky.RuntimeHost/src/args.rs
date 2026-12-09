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

/// Mode flags in precedence order. The guard comes first: it carries a GUID and
/// five numbers, and a mode that starts the fan agent instead of repairing a
/// power plan would run as LocalSystem.
const MODE_FLAGS: [(&str, Mode); 10] = [
    (crate::power_plan_guard::FLAG, Mode::PowerPlanGuard),
    ("--startup-probe", Mode::NativeProbe),
    ("--startup-probe-csharp", Mode::CsharpProbe),
    ("--policy-bench-rust", Mode::RustPolicyBenchmark),
    ("--policy-bench-csharp", Mode::CsharpPolicyBenchmark),
    ("--hardware-telemetry-bridge", Mode::HardwareBridge),
    ("--fan-watchdog-loop", Mode::WatchdogLoop),
    ("--fan-watchdog", Mode::Watchdog),
    ("--fan-agent", Mode::FanAgent),
    ("--ai-agent", Mode::AiAgent),
];

const ITERATIONS_FLAG: &str = "--iterations=";
const DEFAULT_ITERATIONS: i32 = 1_000_000;

impl Options {
    pub fn parse(args: &[String]) -> Self {
        Self {
            mode: parse_mode(args),
            iterations: parse_iterations(args),
        }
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

fn parse_mode(args: &[String]) -> Mode {
    MODE_FLAGS
        .iter()
        .find(|(flag, _)| has_arg(args, flag))
        .map_or(Mode::Agent, |(_, mode)| *mode)
}

fn parse_iterations(args: &[String]) -> i32 {
    // The last usable flag wins, exactly as the sequential assignment did.
    args.iter()
        .rev()
        .find_map(|arg| iteration_value(arg))
        .unwrap_or(DEFAULT_ITERATIONS)
}

fn iteration_value(arg: &str) -> Option<i32> {
    let prefix = arg.get(..ITERATIONS_FLAG.len())?;
    let value = arg.get(ITERATIONS_FLAG.len()..)?;
    if !prefix.eq_ignore_ascii_case(ITERATIONS_FLAG) {
        return None;
    }
    match value.parse::<i32>() {
        Ok(parsed) if parsed > 0 => Some(parsed),
        _ => None,
    }
}

#[cfg(test)]
mod tests;
