use std::time::{Duration, Instant};

use crate::fan_profile::FanProfile;

use super::helpers::loop_delay;
use super::state::AiMaintenanceDispatchState;
use super::{AI_MAINTENANCE_GAME_INTERVAL, AI_MAINTENANCE_QUIET_INTERVAL};

#[test]
fn ai_maintenance_dispatch_is_immediate_on_transitions_and_adaptive_when_steady() {
    let mut dispatch = AiMaintenanceDispatchState::default();
    let t0 = Instant::now();

    assert!(dispatch.should_submit(t0, false, false, true, Some(true), 12.0));
    dispatch.record(t0, false, false, true, Some(true));

    // Steady quiet state waits for AI_MAINTENANCE_QUIET_INTERVAL (15s).
    assert!(!dispatch.should_submit(
        t0 + Duration::from_secs(5),
        false,
        false,
        true,
        Some(true),
        12.0,
    ));
    assert!(dispatch.should_submit(
        t0 + AI_MAINTENANCE_QUIET_INTERVAL,
        false,
        false,
        true,
        Some(true),
        12.0,
    ));

    // Game start triggers immediate dispatch regardless of elapsed time.
    assert!(dispatch.should_submit(
        t0 + Duration::from_secs(1),
        true,
        false,
        true,
        Some(true),
        40.0,
    ));
    dispatch.record(t0 + Duration::from_secs(1), true, false, true, Some(true));

    // Steady game state uses 30s interval.
    assert!(!dispatch.should_submit(
        t0 + Duration::from_secs(20),
        true,
        false,
        true,
        Some(true),
        40.0,
    ));
    assert!(dispatch.should_submit(
        t0 + Duration::from_secs(1) + AI_MAINTENANCE_GAME_INTERVAL,
        true,
        false,
        true,
        Some(true),
        40.0,
    ));
}

#[test]
fn loop_delay_adapts_to_idle_and_game_while_preserving_thermal_safety() {
    let profile = FanProfile {
        cpu_temp_target_enabled: true,
        motherboard_pwm: false,
        ..FanProfile::default()
    };

    // Thermal safety >= 70C always stays 1s.
    assert_eq!(
        loop_delay(&profile, Some(72.0), false, false, "Idle"),
        Duration::from_secs(1)
    );
    // Cool idle relaxes dynamic fan polling from 1.5s to 3s.
    assert_eq!(
        loop_delay(&profile, Some(45.0), false, false, "Idle"),
        Duration::from_secs(3)
    );
    // Cool game relaxes dynamic fan polling from 1.5s to 2s.
    assert_eq!(
        loop_delay(&profile, Some(60.0), false, true, "Performance"),
        Duration::from_secs(2)
    );
    // Warm active workload stays responsive at 1.5s.
    assert_eq!(
        loop_delay(&profile, Some(66.0), false, true, "Performance"),
        Duration::from_millis(1500)
    );
    // AI-only mode relaxes idle to 6s and game to 3s.
    assert_eq!(
        loop_delay(&profile, Some(45.0), true, false, "Idle"),
        Duration::from_secs(6)
    );
    assert_eq!(
        loop_delay(&profile, Some(60.0), true, true, "Performance"),
        Duration::from_secs(3)
    );
}
