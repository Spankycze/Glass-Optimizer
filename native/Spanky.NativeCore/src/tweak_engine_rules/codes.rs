//! ABI state, status and error codes shared by the TweakEngine rule modules.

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
