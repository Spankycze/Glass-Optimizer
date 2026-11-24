use std::panic::catch_unwind;

const OP_MAY_ACCRUE_QUIET_EVIDENCE: i32 = 1;
const OP_MAY_QUEUE_TWEAKS: i32 = 2;
const OP_TRIAL_SAFETY_TRUSTED: i32 = 3;
const OP_MUST_RESTORE_TRIAL: i32 = 4;
const OP_RECOVERY_ONLY_WITHOUT_DISCOVERY: i32 = 5;
const OP_MAY_START_OPTIONAL_WORK: i32 = 6;
const OP_MAY_QUEUE_TWEAKS_DURING_RECOVERY: i32 = 7;
const OP_TICK_INTERVAL_SECONDS: i32 = 8;

fn flag(value: i32) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

fn trial_restore_for_workload(workload: i32, game_active: bool) -> Option<bool> {
    let flags = crate::ai_decision::spanky_ai_workload_flags(workload);
    if flags < 0 {
        return None;
    }
    Some(game_active || flags & 4 != 0)
}

fn dispatch(operation: i32, a: i32, b: i32, c: i32, d: i32, e: i32) -> Option<i32> {
    match operation {
        OP_MAY_ACCRUE_QUIET_EVIDENCE => {
            let comparable = flag(a)?;
            let real_idle = flag(b)?;
            let recovery_pending = flag(c)?;
            if d != 0 || e != 0 {
                return None;
            }
            Some(i32::from(comparable && real_idle && !recovery_pending))
        }
        OP_MAY_QUEUE_TWEAKS => {
            let cpu_evidence = flag(a)?;
            let ai_enabled = flag(b)?;
            if c != 0 || d != 0 || e != 0 {
                return None;
            }
            Some(i32::from(cpu_evidence || !ai_enabled))
        }
        OP_TRIAL_SAFETY_TRUSTED => {
            let cpu_evidence = flag(a)?;
            let smooth_present = flag(b)?;
            let state_normal = flag(c)?;
            let smooth_game_active = flag(d)?;
            let dangerous = flag(e)?;
            Some(i32::from(
                cpu_evidence && smooth_present && state_normal && !smooth_game_active && !dangerous,
            ))
        }
        OP_MUST_RESTORE_TRIAL => {
            let cpu_evidence = flag(a)?;
            let game_active = flag(c)?;
            let trusted_safety = flag(d)?;
            let real_idle = flag(e)?;
            let restore_for_workload = trial_restore_for_workload(b, game_active)?;
            Some(i32::from(
                !real_idle || !cpu_evidence || restore_for_workload || !trusted_safety,
            ))
        }
        OP_RECOVERY_ONLY_WITHOUT_DISCOVERY => {
            let cpu_evidence = flag(a)?;
            let had_pending_trial = flag(b)?;
            let services_enabled = flag(c)?;
            let tasks_enabled = flag(d)?;
            let devices_enabled = flag(e)?;
            Some(i32::from(
                !cpu_evidence
                    && had_pending_trial
                    && services_enabled
                    && tasks_enabled
                    && devices_enabled,
            ))
        }
        OP_MAY_START_OPTIONAL_WORK => {
            let ai_enabled = flag(a)?;
            let recovery_pending = flag(b)?;
            if c != 0 || d != 0 || e != 0 {
                return None;
            }
            Some(i32::from(ai_enabled && !recovery_pending))
        }
        OP_MAY_QUEUE_TWEAKS_DURING_RECOVERY => {
            let cpu_evidence = flag(a)?;
            let ai_enabled = flag(b)?;
            let recovery_pending = flag(c)?;
            if d != 0 || e != 0 {
                return None;
            }
            Some(i32::from(
                (!recovery_pending || !ai_enabled) && (cpu_evidence || !ai_enabled),
            ))
        }
        OP_TICK_INTERVAL_SECONDS => {
            let cpu_evidence = flag(b)?;
            let pending_trial = flag(c)?;
            let interrupted_recovery = flag(d)?;
            if e != 0 {
                return None;
            }
            let seconds = a.clamp(5, 240);
            Some(
                if interrupted_recovery || (!cpu_evidence && pending_trial) {
                    5
                } else {
                    seconds
                },
            )
        }
        _ => None,
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_maintenance_cpu_admission(
    operation: i32,
    a: i32,
    b: i32,
    c: i32,
    d: i32,
    e: i32,
) -> i32 {
    catch_unwind(|| dispatch(operation, a, b, c, d, e).unwrap_or(-1)).unwrap_or(-1)
}
