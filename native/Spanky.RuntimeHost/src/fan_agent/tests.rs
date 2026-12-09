use super::entry::*;
use super::helpers::*;
use super::runtime_ai::*;
use super::state::*;
use super::*;
use crate::ai_system_types::AiSystemRuntimeConfig;
use crate::smoothness::AiSystemSmoothnessHealth;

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

#[test]
fn agent_cycle_gates_cover_panic_restart_counts_and_transparent_restart_conditions() {
    assert_eq!(mutex_name_for(true), AI_AGENT_MUTEX_NAME);
    assert_eq!(mutex_name_for(false), FAN_AGENT_MUTEX_NAME);

    assert!(should_restart_after_panic(1, false));
    assert!(should_restart_after_panic(AGENT_LOOP_PANIC_RESTARTS, false));
    assert!(!should_restart_after_panic(
        AGENT_LOOP_PANIC_RESTARTS + 1,
        false
    ));
    assert!(!should_restart_after_panic(1, true));

    assert!(should_run_transparent_restart(true, false, true, true));
    assert!(!should_run_transparent_restart(false, false, true, true));
    assert!(!should_run_transparent_restart(true, true, true, true));
    assert!(!should_run_transparent_restart(true, false, false, true));
    assert!(!should_run_transparent_restart(true, false, true, false));
}

fn smoothness_health(
    free_ram_gib: f64,
    state: &str,
    game_active: bool,
) -> AiSystemSmoothnessHealth {
    AiSystemSmoothnessHealth {
        updated_utc: DotNetDateTime::MIN_VALUE,
        cpu_load_percent: 12.0,
        used_ram_percent: 40.0,
        free_ram_gib,
        state: state.to_string(),
        detail: String::new(),
        game_active,
        disk_busy_percent: None,
        disk_latency_ms: None,
        recovery_wait_seconds: 0,
        hottest_logical_processor_percent: None,
        hottest_logical_processor: String::new(),
        logical_core_pressure_samples: 0,
    }
}

#[test]
fn idle_ram_and_scheduler_gates_answer_only_for_a_calm_usable_sample() {
    assert_eq!(
        idle_available_ram_mib(Some(&smoothness_health(4.5, "Normal", false))),
        Some(4608.0)
    );
    assert_eq!(
        idle_available_ram_mib(Some(&smoothness_health(4.5, "Normal", true))),
        None
    );
    assert_eq!(
        idle_available_ram_mib(Some(&smoothness_health(4.5, "Busy", false))),
        None
    );
    assert_eq!(
        idle_available_ram_mib(Some(&smoothness_health(f64::NAN, "Normal", false))),
        None
    );
    assert_eq!(idle_available_ram_mib(None), None);

    let on = AiSystemRuntimeConfig {
        enabled: true,
        self_optimization_enabled: true,
        ..AiSystemRuntimeConfig::default()
    };
    assert!(self_optimization_enabled(Some(&on)));
    assert!(!self_optimization_enabled(Some(&AiSystemRuntimeConfig {
        enabled: false,
        ..on.clone()
    })));
    assert!(!self_optimization_enabled(Some(&AiSystemRuntimeConfig {
        self_optimization_enabled: false,
        ..on.clone()
    })));
    assert!(!self_optimization_enabled(None));
}

#[test]
fn panic_guarded_gate_answers_false_and_leaves_a_reason_behind() {
    let mut log: ErrorLog = None;
    assert!(gate_or_false("gate", &mut log, || true));
    assert!(!gate_or_false("gate", &mut log, || false));
    assert!(!gate_or_false(
        "AI smoothness experiment gate panicked",
        &mut log,
        || { panic!("probe") }
    ));
    assert!(log.is_some());
}

#[test]
fn profilen_surface_mode_decides_whether_a_temperature_is_read() {
    let mut profile = FanProfile {
        motherboard_pwm: false,
        cpu_temp_target_enabled: false,
        auto_curve_enabled: false,
        channel_curve_enabled: vec![false; 4],
        ..FanProfile::default()
    };
    assert!(!needs_temperature_sample(&profile));

    // Motherboard PWM never needs the temperature, whatever the curves say.
    profile.motherboard_pwm = true;
    profile.auto_curve_enabled = true;
    assert!(!needs_temperature_sample(&profile));
    profile.motherboard_pwm = false;

    assert!(needs_temperature_sample(&profile));
    profile.auto_curve_enabled = false;
    assert!(!needs_temperature_sample(&profile));

    profile.cpu_temp_target_enabled = true;
    assert!(needs_temperature_sample(&profile));
    profile.cpu_temp_target_enabled = false;

    // Only channels 0..3 count; a stray enabled flag beyond them is ignored.
    profile.channel_curve_enabled = vec![false, false, false, false, true];
    assert!(!any_channel_curve_enabled(&profile));
    assert!(!needs_temperature_sample(&profile));

    profile.channel_curve_enabled = vec![false, true, false, false];
    assert!(any_channel_curve_enabled(&profile));
    assert!(needs_temperature_sample(&profile));
}

#[test]
fn channel_mode_prefers_the_channel_curve_then_the_profile_curve_then_the_fixed_rpm() {
    let mut profile = FanProfile {
        channel_curve_enabled: vec![true, false, false, false],
        auto_curve_enabled: true,
        ..FanProfile::default()
    };
    assert_eq!(channel_mode(&profile, 0), ChannelMode::ChannelCurve);
    assert_eq!(channel_mode(&profile, 1), ChannelMode::ProfileCurve);

    // A channel outside the stored flags falls back to the shared curve.
    assert_eq!(channel_mode(&profile, 9), ChannelMode::ProfileCurve);
    assert!(!profile_channel_enabled(&profile, 9));

    profile.auto_curve_enabled = false;
    assert_eq!(channel_mode(&profile, 1), ChannelMode::Fixed);
    assert_eq!(channel_mode(&profile, 0), ChannelMode::ChannelCurve);

    profile.channel_curve_enabled = Vec::new();
    assert_eq!(channel_mode(&profile, 0), ChannelMode::Fixed);
}
