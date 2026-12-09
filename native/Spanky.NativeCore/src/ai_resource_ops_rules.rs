//! Pure classification, eligibility, monotonic cadence, and restore-planning rules for
//! `BackgroundActivityService.cs`, `AiSystemResourceManagerService.Drivers.cs`,
//! `AiSystemResourceManagerService.Services.cs`, and `AiSystemResourceManagerService.Restore.cs`
//! (Wave 11b, ABI `0x000D8F00`).

use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::bounded_utf16_or_empty;

const MAX_KIND_UNITS: usize = 64;
const MAX_LOCATOR_BYTES: usize = 65_536;
const TICKS_PER_SECOND: f64 = 10_000_000.0;
/// `BackgroundAppPreference` numeric values.
pub const BG_PREF_UNKNOWN: i32 = 0;
pub const BG_PREF_KEEP: i32 = 1;
pub const BG_PREF_UNUSED: i32 = 2;
/// `AiSystemRuntimeItemState.Kind` classification codes.
pub const ITEM_KIND_UNKNOWN: i32 = 0;
pub const ITEM_KIND_SERVICE: i32 = 1;
pub const ITEM_KIND_TASK: i32 = 2;
pub const ITEM_KIND_DRIVER: i32 = 3;
/// Driver evaluation disposition codes (`spanky_ai_ops_classify_driver_disposition`).
pub const DRIVER_DISP_OBSERVE: i32 = 0;
pub const DRIVER_DISP_BLOCK_NOT_INSTALLED: i32 = 1;
pub const DRIVER_DISP_BLOCK_UNTRUSTED_OWNED: i32 = 2;
pub const DRIVER_DISP_BLOCK_UNTRUSTED_UNOWNED: i32 = 3;
pub const DRIVER_DISP_BLOCK_INELIGIBLE_TYPE: i32 = 4;
pub const DRIVER_DISP_BLOCK_UNKNOWN_START_RETAIN: i32 = 5;
pub const DRIVER_DISP_RESTORE_HOLD_EXPIRED: i32 = 6;
pub const DRIVER_DISP_BLOCK_HOLD_MISSING_ORIGINAL: i32 = 7;
pub const DRIVER_DISP_RESTORE_ATTACHED_DEVICE: i32 = 8;
pub const DRIVER_DISP_BLOCK_ATTACHED_MISSING_ORIGINAL: i32 = 9;
pub const DRIVER_DISP_RELINQUISH_EXTERNAL_RESTORE: i32 = 10;
pub const DRIVER_DISP_RESET_OBSERVATION: i32 = 11;
pub const DRIVER_DISP_BLOCK_INELIGIBLE_START: i32 = 12;
pub const DRIVER_DISP_BLOCK_ATTACHED_ACTIVE: i32 = 13;
/// Service pre-controller gate codes (`spanky_ai_ops_service_pre_controller_gate`).
pub const SVC_PRE_PROCEED: i32 = 0;
pub const SVC_PRE_RESET_OBSERVATION: i32 = 1;
pub const SVC_PRE_BLOCK_UNTRUSTED_OWNED: i32 = 2;
pub const SVC_PRE_BLOCK_UNTRUSTED_UNOWNED: i32 = 3;
/// Service post-controller gate codes (`spanky_ai_ops_service_post_controller_gate`).
pub const SVC_POST_OBSERVE: i32 = 0;
pub const SVC_POST_BLOCK_UNKNOWN_START_RETAIN: i32 = 1;
pub const SVC_POST_WAKEUP_RELINQUISH_EXTERNAL: i32 = 2;
pub const SVC_POST_WAKEUP_RESTORE_OWNED: i32 = 3;
pub const SVC_POST_VERIFIED_EXTERNAL_OVERRIDE: i32 = 4;
pub const SVC_POST_HOLD_RELEASE_CHECK: i32 = 5;
pub const SVC_POST_BLOCK_RECENT_DEMAND: i32 = 6;
pub const SVC_POST_RESET_OBSERVATION: i32 = 7;
pub const SVC_POST_BLOCK_CANNOT_STOP: i32 = 8;
pub const SVC_POST_BLOCK_RUNNING_DEPENDENTS: i32 = 9;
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

mod background;
mod classification;
mod controllers;
mod inputs;
mod intervals;
mod plans;
mod units;

#[cfg(test)]
mod tests;
