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

fn only_zero(values: &[i32]) -> bool {
    values.iter().all(|value| *value == 0)
}

fn three_flags(a: i32, b: i32, c: i32) -> Option<(bool, bool, bool)> {
    Some((flag(a)?, flag(b)?, flag(c)?))
}

fn may_accrue_quiet_evidence(v: &[i32; 5]) -> Option<i32> {
    let (comparable, real_idle, recovery_pending) = three_flags(v[0], v[1], v[2])?;
    if !only_zero(&v[3..]) {
        return None;
    }
    Some(i32::from(comparable && real_idle && !recovery_pending))
}

fn may_queue_tweaks(v: &[i32; 5]) -> Option<i32> {
    let cpu_evidence = flag(v[0])?;
    let ai_enabled = flag(v[1])?;
    if !only_zero(&v[2..]) {
        return None;
    }
    Some(i32::from(cpu_evidence || !ai_enabled))
}

fn trial_safety_trusted(v: &[i32; 5]) -> Option<i32> {
    let cpu_evidence = flag(v[0])?;
    let smooth_present = flag(v[1])?;
    let state_normal = flag(v[2])?;
    let smooth_game_active = flag(v[3])?;
    let dangerous = flag(v[4])?;
    Some(i32::from(
        cpu_evidence && smooth_present && state_normal && !smooth_game_active && !dangerous,
    ))
}

fn must_restore_trial(v: &[i32; 5]) -> Option<i32> {
    let cpu_evidence = flag(v[0])?;
    let game_active = flag(v[2])?;
    let trusted_safety = flag(v[3])?;
    let real_idle = flag(v[4])?;
    let restore_for_workload = trial_restore_for_workload(v[1], game_active)?;
    Some(i32::from(
        !real_idle || !cpu_evidence || restore_for_workload || !trusted_safety,
    ))
}

fn recovery_only_without_discovery(v: &[i32; 5]) -> Option<i32> {
    let cpu_evidence = flag(v[0])?;
    let had_pending_trial = flag(v[1])?;
    let services_enabled = flag(v[2])?;
    let tasks_enabled = flag(v[3])?;
    let devices_enabled = flag(v[4])?;
    Some(i32::from(
        !cpu_evidence && had_pending_trial && services_enabled && tasks_enabled && devices_enabled,
    ))
}

fn may_start_optional_work(v: &[i32; 5]) -> Option<i32> {
    let ai_enabled = flag(v[0])?;
    let recovery_pending = flag(v[1])?;
    if !only_zero(&v[2..]) {
        return None;
    }
    Some(i32::from(ai_enabled && !recovery_pending))
}

fn may_queue_tweaks_during_recovery(v: &[i32; 5]) -> Option<i32> {
    let (cpu_evidence, ai_enabled, recovery_pending) = three_flags(v[0], v[1], v[2])?;
    if !only_zero(&v[3..]) {
        return None;
    }
    Some(i32::from(
        (!recovery_pending || !ai_enabled) && (cpu_evidence || !ai_enabled),
    ))
}

fn tick_interval_seconds(v: &[i32; 5]) -> Option<i32> {
    let cpu_evidence = flag(v[1])?;
    let pending_trial = flag(v[2])?;
    let interrupted_recovery = flag(v[3])?;
    if v[4] != 0 {
        return None;
    }
    let seconds = v[0].clamp(5, 240);
    if interrupted_recovery || (!cpu_evidence && pending_trial) {
        return Some(5);
    }
    Some(seconds)
}

type OperationHandler = fn(&[i32; 5]) -> Option<i32>;

const OPERATIONS: [(i32, OperationHandler); 8] = [
    (OP_MAY_ACCRUE_QUIET_EVIDENCE, may_accrue_quiet_evidence),
    (OP_MAY_QUEUE_TWEAKS, may_queue_tweaks),
    (OP_TRIAL_SAFETY_TRUSTED, trial_safety_trusted),
    (OP_MUST_RESTORE_TRIAL, must_restore_trial),
    (
        OP_RECOVERY_ONLY_WITHOUT_DISCOVERY,
        recovery_only_without_discovery,
    ),
    (OP_MAY_START_OPTIONAL_WORK, may_start_optional_work),
    (
        OP_MAY_QUEUE_TWEAKS_DURING_RECOVERY,
        may_queue_tweaks_during_recovery,
    ),
    (OP_TICK_INTERVAL_SECONDS, tick_interval_seconds),
];

fn operation_handler(operation: i32) -> Option<OperationHandler> {
    OPERATIONS
        .iter()
        .find(|(code, _)| *code == operation)
        .map(|(_, handler)| *handler)
}

fn dispatch(operation: i32, a: i32, b: i32, c: i32, d: i32, e: i32) -> Option<i32> {
    operation_handler(operation)?(&[a, b, c, d, e])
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

#[cfg(test)]
mod tests {
    use super::*;

    fn run(operation: i32, a: i32, b: i32, c: i32, d: i32, e: i32) -> i32 {
        spanky_ai_maintenance_cpu_admission(operation, a, b, c, d, e)
    }

    #[test]
    fn unknown_operation_and_invalid_flags_fail_closed() {
        assert_eq!(run(0, 0, 0, 0, 0, 0), -1);
        assert_eq!(run(99, 0, 0, 0, 0, 0), -1);
        assert_eq!(run(OP_MAY_ACCRUE_QUIET_EVIDENCE, 2, 0, 0, 0, 0), -1);
        assert_eq!(run(OP_TRIAL_SAFETY_TRUSTED, 1, 1, 1, 0, 2), -1);
        assert_eq!(run(OP_TICK_INTERVAL_SECONDS, 60, 1, 1, 0, 1), -1);
    }

    #[test]
    fn quiet_evidence_and_tweak_queue_require_zero_tail() {
        assert_eq!(run(OP_MAY_ACCRUE_QUIET_EVIDENCE, 1, 1, 0, 0, 0), 1);
        assert_eq!(run(OP_MAY_ACCRUE_QUIET_EVIDENCE, 1, 0, 0, 0, 0), 0);
        assert_eq!(run(OP_MAY_ACCRUE_QUIET_EVIDENCE, 1, 1, 0, 1, 0), -1);
        assert_eq!(run(OP_MAY_QUEUE_TWEAKS, 0, 0, 0, 0, 0), 1);
        assert_eq!(run(OP_MAY_QUEUE_TWEAKS, 1, 1, 0, 0, 0), 1);
        assert_eq!(run(OP_MAY_QUEUE_TWEAKS, 0, 1, 0, 0, 0), 0);
        assert_eq!(run(OP_MAY_QUEUE_TWEAKS, 1, 1, 0, 0, 1), -1);
        assert_eq!(run(OP_MAY_START_OPTIONAL_WORK, 1, 0, 0, 0, 0), 1);
        assert_eq!(run(OP_MAY_START_OPTIONAL_WORK, 1, 1, 0, 0, 0), 0);
        assert_eq!(run(OP_MAY_START_OPTIONAL_WORK, 1, 0, 1, 0, 0), -1);
    }

    #[test]
    fn safety_and_recovery_operations_combine_flags() {
        assert_eq!(run(OP_TRIAL_SAFETY_TRUSTED, 1, 1, 1, 0, 0), 1);
        assert_eq!(run(OP_TRIAL_SAFETY_TRUSTED, 1, 1, 1, 1, 0), 0);
        assert_eq!(run(OP_RECOVERY_ONLY_WITHOUT_DISCOVERY, 0, 1, 1, 1, 1), 1);
        assert_eq!(run(OP_RECOVERY_ONLY_WITHOUT_DISCOVERY, 1, 1, 1, 1, 1), 0);
        assert_eq!(run(OP_MAY_QUEUE_TWEAKS_DURING_RECOVERY, 1, 0, 1, 0, 0), 1);
        assert_eq!(run(OP_MAY_QUEUE_TWEAKS_DURING_RECOVERY, 0, 0, 1, 0, 0), 1);
        assert_eq!(run(OP_MAY_QUEUE_TWEAKS_DURING_RECOVERY, 0, 1, 0, 0, 0), 0);
        assert_eq!(run(OP_MAY_QUEUE_TWEAKS_DURING_RECOVERY, 1, 1, 1, 0, 0), 0);
        assert_eq!(run(OP_MAY_QUEUE_TWEAKS_DURING_RECOVERY, 1, 1, 0, 1, 0), -1);
    }

    #[test]
    fn restore_trial_follows_workload_flags_and_invalid_workload_fails() {
        assert_eq!(run(OP_MUST_RESTORE_TRIAL, 1, 1, 0, 1, 1), 0);
        assert_eq!(run(OP_MUST_RESTORE_TRIAL, 1, 0, 0, 1, 1), 1);
        assert_eq!(run(OP_MUST_RESTORE_TRIAL, 0, 1, 0, 1, 1), 1);
        assert_eq!(run(OP_MUST_RESTORE_TRIAL, 1, 1, 0, 1, 0), 1);
        assert_eq!(run(OP_MUST_RESTORE_TRIAL, 1, 1, 0, 0, 1), 1);
        assert_eq!(run(OP_MUST_RESTORE_TRIAL, 1, 99, 0, 1, 1), -1);
    }

    #[test]
    fn tick_interval_clamps_and_shrinks_for_recovery() {
        assert_eq!(run(OP_TICK_INTERVAL_SECONDS, 1, 1, 1, 0, 0), 5);
        assert_eq!(run(OP_TICK_INTERVAL_SECONDS, 500, 1, 1, 0, 0), 240);
        assert_eq!(run(OP_TICK_INTERVAL_SECONDS, 60, 1, 1, 0, 0), 60);
        assert_eq!(run(OP_TICK_INTERVAL_SECONDS, 60, 1, 1, 1, 0), 5);
        assert_eq!(run(OP_TICK_INTERVAL_SECONDS, 60, 0, 1, 0, 0), 5);
        assert_eq!(run(OP_TICK_INTERVAL_SECONDS, 60, 0, 0, 0, 0), 60);
    }
}
