//! Pure policy, admission, cadence, BOM, and health-aggregation rules for
//! `AiSystemResourceManagerService.cs`, `AiSystemResourceManagerService.Tick.cs`,
//! and `AiSystemResourceManagerService.Blocked.cs` (Wave 10, ABI `0x000D8E00`).

use std::panic::{catch_unwind, AssertUnwindSafe};

use super::super::*;
use super::text::*;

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

/// Evaluates whether a new safe maintenance window may admit a fresh A/B/A trial.
#[no_mangle]
pub extern "C" fn spanky_ai_resource_allow_safe_maintenance_window(
    pending_managed_trial: u8,
    had_pending_feedback: u8,
    power_telemetry_comparable: u8,
    comparable_quiet_sample: u8,
    decision_allowed: u8,
    expects_activity_soon: u8,
    has_stable_measured_pressure: u8,
) -> i32 {
    catch_unwind(|| {
        let (
            Some(pending),
            Some(feedback),
            Some(power_ok),
            Some(quiet),
            Some(decision),
            Some(busy_soon),
            Some(stable),
        ) = (
            flag(pending_managed_trial),
            flag(had_pending_feedback),
            flag(power_telemetry_comparable),
            flag(comparable_quiet_sample),
            flag(decision_allowed),
            flag(expects_activity_soon),
            flag(has_stable_measured_pressure),
        )
        else {
            return -1;
        };
        i32::from(!pending && !feedback && power_ok && quiet && decision && !busy_soon && stable)
    })
    .unwrap_or(-1)
}
