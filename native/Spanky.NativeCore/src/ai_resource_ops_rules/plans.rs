//! Task schedule, interrupted-trial recovery and service write planners.

use std::panic::{catch_unwind, AssertUnwindSafe};

use super::classification::ITEM_KIND_TASK;
use super::inputs::AiInterruptedRecoveryInput;
use super::units::flag;

/// Scheduled task restore plan codes (`spanky_ai_ops_plan_task_schedule_restore`).
pub const TASK_RESTORE_REJECT_MISSING_ORIGINAL: i32 = 0;
pub const TASK_RESTORE_ABANDON_EXTERNAL_REENABLE: i32 = 1;
pub const TASK_RESTORE_ABANDON_EXTERNAL_DISABLE_REFA: i32 = 2;
pub const TASK_RESTORE_ENABLE_AND_VERIFY: i32 = 3;
pub const TASK_RESTORE_ALREADY_ENABLED_RELINQUISH: i32 = 4;

/// Interrupted maintenance trial recovery plan codes (`spanky_ai_ops_plan_interrupted_recovery`).
pub const RECOVER_PRESERVE_UNOWNED_PENDING: i32 = 1;
pub const RECOVER_WRITE_AHEAD_INTENT: i32 = 2;
pub const RECOVER_TASK_ABANDON_MISMATCH: i32 = 3;
pub const RECOVER_TASK_RESTORE_SCHEDULE: i32 = 4;
pub const RECOVER_TASK_RELINQUISH_UNKNOWN_ORIG: i32 = 5;
pub const RECOVER_SVC_THROW_UNKNOWN_START: i32 = 6;
pub const RECOVER_SVC_RELINQUISH_EXT_OVERRIDE: i32 = 7;
pub const RECOVER_SVC_ABANDON_MISMATCH: i32 = 8;
pub const RECOVER_SVC_RELINQUISH_REFA_RETAINED: i32 = 9;
pub const RECOVER_SVC_RESTORE_TRIAL: i32 = 10;

/// Service restore write plan bitflags (`spanky_ai_ops_plan_service_restore_writes`).
pub const SVC_RESTORE_FLAG_WRITE_START: i32 = 1 << 0;
pub const SVC_RESTORE_FLAG_START_SERVICE: i32 = 1 << 1;

/// Candidate B service apply plan codes/bitflags (`spanky_ai_ops_plan_service_candidate_apply`).
pub const SVC_APPLY_REJECT_CANNOT_STOP: i32 = -2;
pub const SVC_APPLY_FLAG_STOP_SERVICE: i32 = 1 << 0;
pub const SVC_APPLY_FLAG_DEMOTE_AUTO_TO_DEMAND: i32 = 1 << 1;

fn plan_task_schedule_restore(
    original_task_enabled_true: bool,
    current_enabled: bool,
    is_reference_a: bool,
) -> i32 {
    if !original_task_enabled_true {
        return TASK_RESTORE_REJECT_MISSING_ORIGINAL;
    }
    if current_enabled && !is_reference_a {
        return TASK_RESTORE_ABANDON_EXTERNAL_REENABLE;
    }
    if is_reference_a && !current_enabled {
        return TASK_RESTORE_ABANDON_EXTERNAL_DISABLE_REFA;
    }
    if !current_enabled {
        TASK_RESTORE_ENABLE_AND_VERIFY
    } else {
        TASK_RESTORE_ALREADY_ENABLED_RELINQUISH
    }
}

fn plan_interrupted_recovery(input: &AiInterruptedRecoveryInput) -> Option<i32> {
    let is_unowned_pending = flag(input.is_unowned_pending)?;
    let is_pending = flag(input.is_pending)?;
    let has_mismatch = flag(input.has_mismatch)?;
    let original_task_enabled_true = flag(input.original_task_enabled_true)?;
    let start_unknown = flag(input.start_unknown)?;
    let start_still_owned = flag(input.start_still_owned)?;
    let is_reference_a = flag(input.is_reference_a)?;

    if is_unowned_pending {
        return Some(RECOVER_PRESERVE_UNOWNED_PENDING);
    }
    if is_pending {
        return Some(RECOVER_WRITE_AHEAD_INTENT);
    }
    if input.item_kind == ITEM_KIND_TASK {
        if has_mismatch {
            return Some(RECOVER_TASK_ABANDON_MISMATCH);
        }
        return Some(if original_task_enabled_true {
            RECOVER_TASK_RESTORE_SCHEDULE
        } else {
            RECOVER_TASK_RELINQUISH_UNKNOWN_ORIG
        });
    }
    if start_unknown {
        return Some(RECOVER_SVC_THROW_UNKNOWN_START);
    }
    if !start_still_owned {
        return Some(RECOVER_SVC_RELINQUISH_EXT_OVERRIDE);
    }
    if has_mismatch {
        return Some(RECOVER_SVC_ABANDON_MISMATCH);
    }
    if is_reference_a {
        return Some(RECOVER_SVC_RELINQUISH_REFA_RETAINED);
    }
    Some(RECOVER_SVC_RESTORE_TRIAL)
}

/// Plans `RestoreManagedTaskForSchedule` action (`TASK_RESTORE_*` `0..=4`) or `-1` on invalid flags.
#[no_mangle]
pub extern "C" fn spanky_ai_ops_plan_task_schedule_restore(
    original_task_enabled_true: u8,
    current_enabled: u8,
    is_reference_a: u8,
) -> i32 {
    catch_unwind(|| {
        let Some(orig) = flag(original_task_enabled_true) else {
            return -1;
        };
        let Some(curr) = flag(current_enabled) else {
            return -1;
        };
        let Some(ref_a) = flag(is_reference_a) else {
            return -1;
        };
        plan_task_schedule_restore(orig, curr, ref_a)
    })
    .unwrap_or(-1)
}

/// Plans `RecoverInterruptedMaintenanceTrialsAsync` recovery action (`RECOVER_*` `1..=10`)
/// or `-1` on invalid input.
///
/// # Safety
/// `input` must be non-null and valid for reading `AiInterruptedRecoveryInput`.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_ops_plan_interrupted_recovery(
    input: *const AiInterruptedRecoveryInput,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if input.is_null() {
            return -1;
        }
        plan_interrupted_recovery(&*input).unwrap_or(-1)
    }))
    .unwrap_or(-1)
}

/// Plans service restore writes as a bitmask (`bit 0` = write original Start, `bit 1` = start service).
/// Returns `0..=3` or `-1` on invalid flags.
#[no_mangle]
pub extern "C" fn spanky_ai_ops_plan_service_restore_writes(
    original_start_present: u8,
    original_start: i32,
    live_start: i32,
    was_running_before: u8,
    is_stopped: u8,
) -> i32 {
    catch_unwind(|| {
        let Some(orig_present) = flag(original_start_present) else {
            return -1;
        };
        let Some(was_running) = flag(was_running_before) else {
            return -1;
        };
        let Some(stopped) = flag(is_stopped) else {
            return -1;
        };
        let mut mask = 0;
        if orig_present && live_start != original_start {
            mask |= SVC_RESTORE_FLAG_WRITE_START;
        }
        if was_running && stopped {
            mask |= SVC_RESTORE_FLAG_START_SERVICE;
        }
        mask
    })
    .unwrap_or(-1)
}

/// Plans Candidate B service apply writes (`SVC_APPLY_REJECT_CANNOT_STOP` = -2,
/// or bitmask `0..=3`: `bit 0` = stop service, `bit 1` = demote Auto(2) -> Demand(3)).
/// Returns `-1` on invalid flags.
#[no_mangle]
pub extern "C" fn spanky_ai_ops_plan_service_candidate_apply(
    is_stopped: u8,
    can_stop: u8,
    original_start_present: u8,
    original_start: i32,
) -> i32 {
    catch_unwind(|| {
        let Some(stopped) = flag(is_stopped) else {
            return -1;
        };
        let Some(stoppable) = flag(can_stop) else {
            return -1;
        };
        let Some(orig_present) = flag(original_start_present) else {
            return -1;
        };
        if !stopped && !stoppable {
            return SVC_APPLY_REJECT_CANNOT_STOP;
        }
        let mut mask = 0;
        if !stopped {
            mask |= SVC_APPLY_FLAG_STOP_SERVICE;
        }
        if orig_present && original_start == 2 {
            mask |= SVC_APPLY_FLAG_DEMOTE_AUTO_TO_DEMAND;
        }
        mask
    })
    .unwrap_or(-1)
}
