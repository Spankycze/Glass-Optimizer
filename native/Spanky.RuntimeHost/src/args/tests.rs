use super::*;

fn args(values: &[&str]) -> Vec<String> {
    values.iter().map(|value| value.to_string()).collect()
}

#[test]
fn every_mode_flag_maps_to_its_mode() {
    for (flag, mode) in MODE_FLAGS {
        assert_eq!(Options::parse(&args(&[flag])).mode, mode, "{flag}");
    }
    assert_eq!(Options::parse(&args(&[])).mode, Mode::Agent);
    assert_eq!(Options::parse(&args(&["--unknown"])).mode, Mode::Agent);
}

#[test]
fn the_power_plan_guard_wins_over_every_other_flag() {
    let parsed = Options::parse(&args(&[
        "--ai-agent",
        "--fan-watchdog",
        crate::power_plan_guard::FLAG,
    ]));
    assert_eq!(parsed.mode, Mode::PowerPlanGuard);
}

#[test]
fn mode_flags_match_case_insensitively() {
    assert_eq!(Options::parse(&args(&["--AI-AGENT"])).mode, Mode::AiAgent);
    assert_eq!(
        Options::parse(&args(&["--Fan-Watchdog-Loop"])).mode,
        Mode::WatchdogLoop
    );
}

#[test]
fn a_single_mode_flag_selects_its_precedence_slot() {
    let parsed = Options::parse(&args(&["--fan-watchdog", "--fan-agent"]));
    assert_eq!(parsed.mode, Mode::Watchdog);
}

#[test]
fn the_iterations_default_survives_unusable_values() {
    assert_eq!(Options::parse(&args(&[])).iterations, DEFAULT_ITERATIONS);
    for broken in [
        "--iterations=",
        "--iterations=abc",
        "--iterations=0",
        "--iterations=-5",
        "--iterations",
        "--iterations=99999999999",
    ] {
        assert_eq!(
            Options::parse(&args(&[broken])).iterations,
            DEFAULT_ITERATIONS,
            "{broken}"
        );
    }
}

#[test]
fn a_positive_iteration_count_is_taken_case_insensitively() {
    assert_eq!(Options::parse(&args(&["--iterations=7"])).iterations, 7);
    assert_eq!(Options::parse(&args(&["--ITERATIONS=42"])).iterations, 42);
}

#[test]
fn the_last_usable_iteration_flag_wins() {
    let parsed = Options::parse(&args(&[
        "--iterations=5",
        "--iterations=0",
        "--iterations=9",
        "--iterations=nope",
    ]));
    assert_eq!(parsed.iterations, 9);
}

#[test]
fn the_watchdog_and_bridge_helpers_follow_the_mode() {
    assert!(Options::parse(&args(&["--fan-watchdog"])).is_watchdog());
    assert!(Options::parse(&args(&["--fan-watchdog-loop"])).is_watchdog());
    assert!(!Options::parse(&args(&["--fan-agent"])).is_watchdog());
    assert!(Options::parse(&args(&["--hardware-telemetry-bridge"])).is_hardware_bridge());
    assert!(!Options::parse(&args(&["--ai-agent"])).is_hardware_bridge());
}
