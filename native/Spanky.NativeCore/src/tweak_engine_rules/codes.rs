//! The execution, verification, transaction and restore batch codes the tweak
//! engine exports answer with, plus the transition struct they write back.

pub(super) const MAX_MESSAGE_UNITS: usize = 4_096;
pub(super) const MAX_AREA_UNITS: usize = 512;
pub(super) const MAX_RESTORE_BATCH_BYTES: usize = 2 * 1024 * 1024;

pub(crate) const EXEC_STATE_NOT_APPLIED: i32 = 0;
pub(crate) const EXEC_STATE_APPLIED: i32 = 1;
pub(crate) const EXEC_STATE_REQUIRES_RESTART: i32 = 2;
pub(crate) const EXEC_STATE_FAILED: i32 = 3;

pub(crate) const VERIFY_STATUS_PENDING_RESTART: i32 = 0;
pub(crate) const VERIFY_STATUS_UNVERIFIED: i32 = 1;
pub(crate) const VERIFY_STATUS_VERIFIED_RESTART: i32 = 2;
pub(crate) const VERIFY_STATUS_VERIFIED: i32 = 3;

pub(crate) const VERIFY_ACTION_VERIFIED_CONTINUE: i32 = 0;
pub(crate) const VERIFY_ACTION_DEFERRED_RESTART_CONTINUE: i32 = 1;
pub(crate) const VERIFY_ACTION_ROLLBACK_AND_BREAK: i32 = 2;

pub(crate) const TX_STATUS_COMMITTED: i32 = 0;
pub(crate) const TX_STATUS_ROLLED_BACK: i32 = 1;
pub(crate) const TX_STATUS_ROLLBACK_FAILED: i32 = 2;
pub(crate) const TX_STATUS_PENDING_RESTART: i32 = 3;
pub(crate) const TX_STATUS_FAILED: i32 = 4;

pub(crate) const TX_SUMMARY_AUDIT_WARNINGS: i32 = 0;
pub(crate) const TX_SUMMARY_VERIFIED_APPLY: i32 = 1;
pub(crate) const TX_SUMMARY_ERRORS: i32 = 2;

pub(crate) const RESTORE_BATCH_OK: i32 = 0;
pub(crate) const RESTORE_BATCH_ERR_DUPLICATE_OR_EMPTY_ID: i32 = 1;
pub(crate) const RESTORE_BATCH_ERR_DUPLICATE_REGISTRY_TARGET: i32 = 2;
pub(crate) const RESTORE_BATCH_ERR_MISSING_REVERT: i32 = 3;

pub(crate) const RESTORE_POST_USER_RESTAGED_FLAG: i32 = 1 << 2;

#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct TweakVerifyTransitionOutput {
    pub execution_state: i32,
    pub status_kind: i32,
    pub action: i32,
    pub sync_pending_to_actual: i32,
}

// Managed RustNativeCore.TweakVerifyTransitionOutput mirrors this layout field by field.
const _: () = assert!(std::mem::size_of::<TweakVerifyTransitionOutput>() == 16);

pub(super) fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}
