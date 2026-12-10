use super::*;

pub(super) fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

pub(super) fn is_valid_mode(mode: i32) -> bool {
    (MODE_UNKNOWN..=MODE_PERFORMANCE).contains(&mode)
}

pub(super) fn classify_blocker(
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

pub(super) fn evaluate_transition_gate(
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

pub(super) fn classify_apply_readback(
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

pub(super) fn classify_status_mode(power_managed: bool, status_plan_active: bool, runtime_mode: i32) -> i32 {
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
