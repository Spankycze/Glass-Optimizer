//! Tick-level pressure, storage-guardian, dormant-app and foreign-experiment gates.

use std::panic::{catch_unwind, AssertUnwindSafe};

use super::super::flag;

/// `spanky_ai_resource_evaluate_tick_gates` result bitflags.
pub const TICK_GATE_INVENTORY_PRESSURE: i32 = 1 << 0;
pub const TICK_GATE_ALLOW_STORAGE_GUARDIAN: i32 = 1 << 1;
pub const TICK_GATE_MAY_OBSERVE_DORMANT_APP: i32 = 1 << 2;
pub const TICK_GATE_ALLOW_INACTIVE_APP_STARTUP: i32 = 1 << 3;
pub const TICK_GATE_CAN_OPTIMIZE_THIRD_PARTY_NOW: i32 = 1 << 4;
pub const TICK_GATE_BLOCKED_BY_FOREIGN_EXPERIMENT: i32 = 1 << 5;

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct AiResourceTickGateInput {
    pub config_enabled: u8,
    pub self_optimization_enabled: u8,
    pub recover_interrupted_trials: u8,
    pub game_active: u8,
    pub experiment_active: u8,
    pub experiment_owned_by_maintenance: u8,
    pub has_smoothness: u8,
    pub smoothness_is_normal: u8,
    pub smoothness_game_active: u8,
    pub smoothness_is_fresh_90s: u8,
    pub comparable_quiet_sample: u8,
    pub real_idle: u8,
    pub may_start_optional_work: u8,
    pub reserved: [u8; 3],
    pub load_percent: f64,
    pub smoothness_cpu_load_percent: f64,
    pub smoothness_free_ram_gib: f64,
}

pub(crate) fn evaluate_tick_gates(input: &AiResourceTickGateInput) -> Option<i32> {
    let config_enabled = flag(input.config_enabled)?;
    let self_opt = flag(input.self_optimization_enabled)?;
    let recover = flag(input.recover_interrupted_trials)?;
    let game_active = flag(input.game_active)?;
    let experiment_active = flag(input.experiment_active)?;
    let owned_by_maintenance = flag(input.experiment_owned_by_maintenance)?;
    let has_smoothness = flag(input.has_smoothness)?;
    let smoothness_is_normal = flag(input.smoothness_is_normal)?;
    let smoothness_game_active = flag(input.smoothness_game_active)?;
    let smoothness_is_fresh_90s = flag(input.smoothness_is_fresh_90s)?;
    let comparable_quiet_sample = flag(input.comparable_quiet_sample)?;
    let real_idle = flag(input.real_idle)?;
    let may_start_optional_work = flag(input.may_start_optional_work)?;

    let inventory_pressure =
        game_active || (has_smoothness && !smoothness_is_normal) || experiment_active;

    let allow_storage_guardian =
        may_start_optional_work && comparable_quiet_sample && input.load_percent <= 20.0;

    let may_observe_dormant = config_enabled
        && self_opt
        && !recover
        && !game_active
        && !experiment_active
        && has_smoothness
        && smoothness_is_normal
        && !smoothness_game_active
        && input.smoothness_cpu_load_percent >= 0.0
        && input.smoothness_cpu_load_percent <= 65.0
        && input.smoothness_free_ram_gib >= 1.5
        && smoothness_is_fresh_90s;

    let allow_inactive_app_startup =
        may_observe_dormant && input.smoothness_cpu_load_percent <= 25.0;

    let can_optimize_third_party_now = comparable_quiet_sample
        && real_idle
        && input.load_percent <= 25.0
        && !game_active
        && !recover
        && !experiment_active;

    let blocked_by_foreign_experiment =
        config_enabled && experiment_active && !owned_by_maintenance;

    let mut mask = 0i32;
    if inventory_pressure {
        mask |= TICK_GATE_INVENTORY_PRESSURE;
    }
    if allow_storage_guardian {
        mask |= TICK_GATE_ALLOW_STORAGE_GUARDIAN;
    }
    if may_observe_dormant {
        mask |= TICK_GATE_MAY_OBSERVE_DORMANT_APP;
    }
    if allow_inactive_app_startup {
        mask |= TICK_GATE_ALLOW_INACTIVE_APP_STARTUP;
    }
    if can_optimize_third_party_now {
        mask |= TICK_GATE_CAN_OPTIMIZE_THIRD_PARTY_NOW;
    }
    if blocked_by_foreign_experiment {
        mask |= TICK_GATE_BLOCKED_BY_FOREIGN_EXPERIMENT;
    }
    Some(mask)
}

/// Evaluates pure tick-level pressure, storage-guardian, dormant-app, and foreign-experiment gates.
///
/// # Safety
/// `input` must point to a valid `AiResourceTickGateInput`.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_resource_evaluate_tick_gates(
    input: *const AiResourceTickGateInput,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if input.is_null() {
            return -1;
        }
        evaluate_tick_gates(&*input).unwrap_or(-1)
    }))
    .unwrap_or(-1)
}
