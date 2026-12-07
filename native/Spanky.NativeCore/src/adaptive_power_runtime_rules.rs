//! Pure decision, state-transition, status-classification and telemetry-scoring rules
//! for AdaptivePowerRuntimeService.
//! Power-mode hysteresis, EPP/Boost values, ownership commit/mutation checks and refresh
//! cadences remain in `ai_power.rs`.

use std::panic::catch_unwind;

const MAX_FAN_COUNT: usize = 256;
const COOLING_LIMIT_TEMP_C: f64 = 68.0;
const COOLING_LIMIT_MAX_FAN_RPM: i32 = 1850;
const COOLING_LIMIT_COOLDOWN_TICKS: i64 = 1_200_000_000; // 2 minutes in 100ns ticks
const DIAGNOSTICS_LOG_INTERVAL_TICKS: i64 = 300_000_000; // 30 seconds in 100ns ticks

const MODE_UNKNOWN: i32 = 0;
const MODE_IDLE: i32 = 1;
const MODE_BALANCED: i32 = 2;
const MODE_PERFORMANCE: i32 = 3;

pub(crate) const BLOCKER_KEEP_EXISTING: i32 = 0;
pub(crate) const BLOCKER_CPU_EVIDENCE_UNAVAILABLE: i32 = 1;
pub(crate) const BLOCKER_NONE: i32 = 2;
pub(crate) const BLOCKER_FORMAT_TOP_PROCESS: i32 = 3;

pub(crate) const TRANSITION_FLAG_ADAPTIVE: i32 = 1 << 0;
pub(crate) const TRANSITION_FLAG_SHOULD_ENTER: i32 = 1 << 1;
pub(crate) const TRANSITION_FLAG_MODE_CHANGING: i32 = 1 << 2;

pub(crate) const READBACK_FLAG_TARGET_EPP_CONFIRMED: i32 = 1 << 0;
pub(crate) const READBACK_FLAG_NATIVE_TRANSITION_VERIFIED: i32 = 1 << 1;

pub(crate) const STATUS_MODE_OBSERVATION_AI_OFF: i32 = 0;
pub(crate) const STATUS_MODE_OBSERVATION_NO_PLAN: i32 = 1;
pub(crate) const STATUS_MODE_OBSERVATION_EPP_UNVERIFIED: i32 = 2;
pub(crate) const STATUS_MODE_IDLE: i32 = 3;
pub(crate) const STATUS_MODE_BALANCED: i32 = 4;
pub(crate) const STATUS_MODE_PERFORMANCE: i32 = 5;

fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

fn is_valid_mode(mode: i32) -> bool {
    (MODE_UNKNOWN..=MODE_PERFORMANCE).contains(&mode)
}

fn classify_blocker(
    cpu_load_known: bool,
    top_process_blank: bool,
    reuse_snapshot: bool,
    prev_cpu_load_known: bool,
) -> i32 {
    if !cpu_load_known {
        BLOCKER_CPU_EVIDENCE_UNAVAILABLE
    } else if top_process_blank {
        BLOCKER_NONE
    } else if !reuse_snapshot || !prev_cpu_load_known {
        BLOCKER_FORMAT_TOP_PROCESS
    } else {
        BLOCKER_KEEP_EXISTING
    }
}

fn evaluate_transition_gate(
    power_managed: bool,
    tuner_plan_active: bool,
    desired_mode: i32,
    current_mode: i32,
    verify_due: bool,
    actual_tuner_epp: i32,
    learned_epp: i32,
) -> i32 {
    let adaptive_transition =
        desired_mode == MODE_BALANCED && tuner_plan_active && actual_tuner_epp != learned_epp;
    let mode_changing = desired_mode != current_mode;
    let should_enter =
        power_managed && (mode_changing || verify_due || adaptive_transition) && tuner_plan_active;

    let mut mask = 0;
    if adaptive_transition {
        mask |= TRANSITION_FLAG_ADAPTIVE;
    }
    if should_enter {
        mask |= TRANSITION_FLAG_SHOULD_ENTER;
    }
    if mode_changing {
        mask |= TRANSITION_FLAG_MODE_CHANGING;
    }
    mask
}

fn classify_apply_readback(
    applied: bool,
    epp_or_boost_due: bool,
    mode_changing: bool,
    initial_target_epp_confirmed: bool,
    actual_epp_readable: bool,
    applied_epp: i32,
    target_epp: i32,
) -> i32 {
    let (confirmed, verified) = if applied {
        let confirmed = actual_epp_readable && applied_epp == target_epp;
        (confirmed, mode_changing && confirmed)
    } else if epp_or_boost_due {
        (false, false)
    } else {
        (initial_target_epp_confirmed, false)
    };

    let mut mask = 0;
    if confirmed {
        mask |= READBACK_FLAG_TARGET_EPP_CONFIRMED;
    }
    if verified {
        mask |= READBACK_FLAG_NATIVE_TRANSITION_VERIFIED;
    }
    mask
}

fn classify_status_mode(power_managed: bool, status_plan_active: bool, runtime_mode: i32) -> i32 {
    if !power_managed {
        return STATUS_MODE_OBSERVATION_AI_OFF;
    }
    if !status_plan_active {
        return STATUS_MODE_OBSERVATION_NO_PLAN;
    }
    match runtime_mode {
        MODE_IDLE => STATUS_MODE_IDLE,
        MODE_BALANCED => STATUS_MODE_BALANCED,
        MODE_PERFORMANCE => STATUS_MODE_PERFORMANCE,
        _ => STATUS_MODE_OBSERVATION_EPP_UNVERIFIED,
    }
}

#[no_mangle]
pub extern "C" fn spanky_adaptive_power_classify_blocker(
    cpu_load_known: u8,
    top_process_blank: u8,
    reuse_snapshot: u8,
    prev_cpu_load_known: u8,
) -> i32 {
    catch_unwind(|| {
        let Some(known) = flag(cpu_load_known) else {
            return -1;
        };
        let Some(blank) = flag(top_process_blank) else {
            return -1;
        };
        let Some(reuse) = flag(reuse_snapshot) else {
            return -1;
        };
        let Some(prev_known) = flag(prev_cpu_load_known) else {
            return -1;
        };
        classify_blocker(known, blank, reuse, prev_known)
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_adaptive_power_evaluate_transition_gate(
    power_managed: u8,
    tuner_plan_active: u8,
    desired_mode: i32,
    current_mode: i32,
    verify_due: u8,
    actual_tuner_epp: i32,
    learned_epp: i32,
) -> i32 {
    catch_unwind(|| {
        let Some(managed) = flag(power_managed) else {
            return -1;
        };
        let Some(plan_active) = flag(tuner_plan_active) else {
            return -1;
        };
        let Some(verify) = flag(verify_due) else {
            return -1;
        };
        if !is_valid_mode(desired_mode) || !is_valid_mode(current_mode) {
            return -1;
        }
        evaluate_transition_gate(
            managed,
            plan_active,
            desired_mode,
            current_mode,
            verify,
            actual_tuner_epp,
            learned_epp,
        )
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_adaptive_power_needs_ownership_check(
    epp_known: u8,
    current_epp: i32,
    target_epp: i32,
    boost_known: u8,
    current_boost: i32,
    target_boost: i32,
    mode_changing: u8,
) -> i32 {
    catch_unwind(|| {
        let Some(epp_ok) = flag(epp_known) else {
            return -1;
        };
        let Some(boost_ok) = flag(boost_known) else {
            return -1;
        };
        let Some(changing) = flag(mode_changing) else {
            return -1;
        };
        i32::from(
            (epp_ok && current_epp != target_epp)
                || (boost_ok && current_boost != target_boost)
                || changing,
        )
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_adaptive_power_classify_apply_readback(
    applied: u8,
    epp_or_boost_due: u8,
    mode_changing: u8,
    initial_target_epp_confirmed: u8,
    actual_epp_readable: u8,
    applied_epp: i32,
    target_epp: i32,
) -> i32 {
    catch_unwind(|| {
        let Some(applied_ok) = flag(applied) else {
            return -1;
        };
        let Some(due) = flag(epp_or_boost_due) else {
            return -1;
        };
        let Some(changing) = flag(mode_changing) else {
            return -1;
        };
        let Some(initial_confirmed) = flag(initial_target_epp_confirmed) else {
            return -1;
        };
        let Some(readable) = flag(actual_epp_readable) else {
            return -1;
        };
        classify_apply_readback(
            applied_ok,
            due,
            changing,
            initial_confirmed,
            readable,
            applied_epp,
            target_epp,
        )
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_adaptive_power_classify_status_mode(
    power_managed: u8,
    status_plan_active: u8,
    runtime_mode: i32,
) -> i32 {
    catch_unwind(|| {
        let Some(managed) = flag(power_managed) else {
            return -1;
        };
        let Some(plan_active) = flag(status_plan_active) else {
            return -1;
        };
        if !is_valid_mode(runtime_mode) {
            return -1;
        }
        classify_status_mode(managed, plan_active, runtime_mode)
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_adaptive_power_should_log_runtime_diagnostics(
    diag_enabled: u8,
    elapsed_since_last_log_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        let Some(enabled) = flag(diag_enabled) else {
            return -1;
        };
        i32::from(enabled && elapsed_since_last_log_ticks > DIAGNOSTICS_LOG_INTERVAL_TICKS)
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_adaptive_power_evaluate_cooling_limit(
    auto65_enabled: u8,
    temp_present: u8,
    temp_c: f64,
    fan_rpms: *const i32,
    fan_count: usize,
    elapsed_since_last_log_ticks: i64,
    out_max_fan: *mut i32,
) -> i32 {
    catch_unwind(|| {
        if out_max_fan.is_null() || fan_count > MAX_FAN_COUNT {
            return -1;
        }
        // SAFETY: `out_max_fan` is verified non-null.
        unsafe {
            *out_max_fan = 0;
        }
        let Some(auto65) = flag(auto65_enabled) else {
            return -1;
        };
        let Some(has_temp) = flag(temp_present) else {
            return -1;
        };
        if !auto65
            || !has_temp
            || !temp_c.is_finite()
            || temp_c < COOLING_LIMIT_TEMP_C
            || elapsed_since_last_log_ticks <= COOLING_LIMIT_COOLDOWN_TICKS
        {
            return 0;
        }
        if fan_count == 0 {
            return 0;
        }
        if fan_rpms.is_null() {
            return -1;
        }
        // SAFETY: `fan_rpms` is non-null and valid for `fan_count` `i32` elements.
        let rpms = unsafe { std::slice::from_raw_parts(fan_rpms, fan_count) };
        let mut max_fan = 0i32;
        for &rpm in rpms {
            if rpm > max_fan {
                max_fan = rpm;
            }
        }
        // SAFETY: `out_max_fan` is verified non-null.
        unsafe {
            *out_max_fan = max_fan;
        }
        i32::from(max_fan >= COOLING_LIMIT_MAX_FAN_RPM)
    })
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn blocker_classification_covers_all_paths_and_rejects_invalid_flags() {
        assert_eq!(
            spanky_adaptive_power_classify_blocker(0, 0, 0, 1),
            BLOCKER_CPU_EVIDENCE_UNAVAILABLE
        );
        assert_eq!(
            spanky_adaptive_power_classify_blocker(1, 1, 0, 1),
            BLOCKER_NONE
        );
        assert_eq!(
            spanky_adaptive_power_classify_blocker(1, 0, 0, 1),
            BLOCKER_FORMAT_TOP_PROCESS
        );
        assert_eq!(
            spanky_adaptive_power_classify_blocker(1, 0, 1, 0),
            BLOCKER_FORMAT_TOP_PROCESS
        );
        assert_eq!(
            spanky_adaptive_power_classify_blocker(1, 0, 1, 1),
            BLOCKER_KEEP_EXISTING
        );
        assert_eq!(spanky_adaptive_power_classify_blocker(2, 0, 0, 0), -1);
    }

    #[test]
    fn transition_gate_and_ownership_checks_match_runtime_rules() {
        // Balanced mode with learned EPP change triggers adaptive transition + enter
        let mask = spanky_adaptive_power_evaluate_transition_gate(
            1,
            1,
            MODE_BALANCED,
            MODE_BALANCED,
            0,
            20,
            35,
        );
        assert_eq!(
            mask,
            TRANSITION_FLAG_ADAPTIVE | TRANSITION_FLAG_SHOULD_ENTER
        );

        // Mode changing from Balanced to Performance
        let mask2 = spanky_adaptive_power_evaluate_transition_gate(
            1,
            1,
            MODE_PERFORMANCE,
            MODE_BALANCED,
            0,
            20,
            20,
        );
        assert_eq!(
            mask2,
            TRANSITION_FLAG_SHOULD_ENTER | TRANSITION_FLAG_MODE_CHANGING
        );

        // Plan inactive suppresses transition
        let mask3 = spanky_adaptive_power_evaluate_transition_gate(
            1,
            0,
            MODE_PERFORMANCE,
            MODE_BALANCED,
            1,
            20,
            35,
        );
        assert_eq!(mask3, TRANSITION_FLAG_MODE_CHANGING);

        // Invalid mode rejected
        assert_eq!(
            spanky_adaptive_power_evaluate_transition_gate(1, 1, 9, MODE_BALANCED, 0, 20, 20),
            -1
        );

        assert_eq!(
            spanky_adaptive_power_needs_ownership_check(1, 20, 20, 1, 2, 2, 0),
            0
        );
        assert_eq!(
            spanky_adaptive_power_needs_ownership_check(1, 20, 35, 1, 2, 2, 0),
            1
        );
        assert_eq!(
            spanky_adaptive_power_needs_ownership_check(0, 20, 35, 1, 2, 4, 0),
            1
        );
        assert_eq!(
            spanky_adaptive_power_needs_ownership_check(0, 20, 20, 0, 2, 2, 1),
            1
        );
    }

    #[test]
    fn apply_readback_and_status_mode_classification_match_exact_contract() {
        // Applied and EPP matches target during mode change -> both confirmed and verified
        assert_eq!(
            spanky_adaptive_power_classify_apply_readback(1, 1, 1, 0, 1, 20, 20),
            READBACK_FLAG_TARGET_EPP_CONFIRMED | READBACK_FLAG_NATIVE_TRANSITION_VERIFIED
        );
        // Applied and EPP matches target without mode change -> confirmed only
        assert_eq!(
            spanky_adaptive_power_classify_apply_readback(1, 1, 0, 0, 1, 20, 20),
            READBACK_FLAG_TARGET_EPP_CONFIRMED
        );
        // Not applied and due -> clears confirmation
        assert_eq!(
            spanky_adaptive_power_classify_apply_readback(0, 1, 1, 1, 0, -1, 20),
            0
        );
        // Not applied and not due -> keeps initial confirmation
        assert_eq!(
            spanky_adaptive_power_classify_apply_readback(0, 0, 1, 1, 0, -1, 20),
            READBACK_FLAG_TARGET_EPP_CONFIRMED
        );

        assert_eq!(
            spanky_adaptive_power_classify_status_mode(0, 1, MODE_BALANCED),
            STATUS_MODE_OBSERVATION_AI_OFF
        );
        assert_eq!(
            spanky_adaptive_power_classify_status_mode(1, 0, MODE_BALANCED),
            STATUS_MODE_OBSERVATION_NO_PLAN
        );
        assert_eq!(
            spanky_adaptive_power_classify_status_mode(1, 1, MODE_UNKNOWN),
            STATUS_MODE_OBSERVATION_EPP_UNVERIFIED
        );
        assert_eq!(
            spanky_adaptive_power_classify_status_mode(1, 1, MODE_IDLE),
            STATUS_MODE_IDLE
        );
        assert_eq!(
            spanky_adaptive_power_classify_status_mode(1, 1, MODE_BALANCED),
            STATUS_MODE_BALANCED
        );
        assert_eq!(
            spanky_adaptive_power_classify_status_mode(1, 1, MODE_PERFORMANCE),
            STATUS_MODE_PERFORMANCE
        );
    }

    #[test]
    fn cooling_limit_and_diagnostics_throttle_enforce_thresholds() {
        let rpms = [900, 1850, 1400];
        let mut max_fan = -1;
        assert_eq!(
            spanky_adaptive_power_evaluate_cooling_limit(
                1,
                1,
                68.0,
                rpms.as_ptr(),
                rpms.len(),
                COOLING_LIMIT_COOLDOWN_TICKS + 1,
                &mut max_fan
            ),
            1
        );
        assert_eq!(max_fan, 1850);

        // Cooldown boundary (exact 2 min is not strictly greater)
        assert_eq!(
            spanky_adaptive_power_evaluate_cooling_limit(
                1,
                1,
                75.0,
                rpms.as_ptr(),
                rpms.len(),
                COOLING_LIMIT_COOLDOWN_TICKS,
                &mut max_fan
            ),
            0
        );

        // Below fan threshold
        let low_rpms = [800, 1849];
        assert_eq!(
            spanky_adaptive_power_evaluate_cooling_limit(
                1,
                1,
                75.0,
                low_rpms.as_ptr(),
                low_rpms.len(),
                COOLING_LIMIT_COOLDOWN_TICKS + 10,
                &mut max_fan
            ),
            0
        );
        assert_eq!(max_fan, 1849);

        // Diagnostics log throttle (strictly > 30s)
        assert_eq!(
            spanky_adaptive_power_should_log_runtime_diagnostics(1, DIAGNOSTICS_LOG_INTERVAL_TICKS),
            0
        );
        assert_eq!(
            spanky_adaptive_power_should_log_runtime_diagnostics(
                1,
                DIAGNOSTICS_LOG_INTERVAL_TICKS + 1
            ),
            1
        );
        assert_eq!(
            spanky_adaptive_power_should_log_runtime_diagnostics(
                0,
                DIAGNOSTICS_LOG_INTERVAL_TICKS + 1
            ),
            0
        );
    }
}
