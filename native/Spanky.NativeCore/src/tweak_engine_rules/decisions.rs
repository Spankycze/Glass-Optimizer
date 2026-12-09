//! Pure decision, transition and batch-validation rules for TweakEngine.

use std::collections::HashSet;

use super::codes::*;
use super::exports::TweakVerifyTransitionOutput;

pub(super) fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

pub(super) fn is_unsupported_preflight_message(message: &str) -> bool {
    let lower = message.to_lowercase();
    lower.contains("windows build")
        || lower.contains("compatibility")
        || lower.contains("hardware scope")
        || lower.contains("provider není")
}

pub(super) fn classify_verify_outcome(
    verified: bool,
    restart_required: bool,
    actual: bool,
    pending_equals_expected: bool,
) -> TweakVerifyTransitionOutput {
    if !verified {
        if restart_required {
            TweakVerifyTransitionOutput {
                execution_state: EXEC_STATE_REQUIRES_RESTART,
                status_kind: VERIFY_STATUS_PENDING_RESTART,
                action: VERIFY_ACTION_DEFERRED_RESTART_CONTINUE,
                sync_pending_to_actual: 0,
            }
        } else {
            TweakVerifyTransitionOutput {
                execution_state: EXEC_STATE_FAILED,
                status_kind: VERIFY_STATUS_UNVERIFIED,
                action: VERIFY_ACTION_ROLLBACK_AND_BREAK,
                sync_pending_to_actual: 0,
            }
        }
    } else {
        let execution_state = if restart_required {
            EXEC_STATE_REQUIRES_RESTART
        } else if actual {
            EXEC_STATE_APPLIED
        } else {
            EXEC_STATE_NOT_APPLIED
        };
        let status_kind = if restart_required {
            VERIFY_STATUS_VERIFIED_RESTART
        } else {
            VERIFY_STATUS_VERIFIED
        };
        TweakVerifyTransitionOutput {
            execution_state,
            status_kind,
            action: VERIFY_ACTION_VERIFIED_CONTINUE,
            sync_pending_to_actual: i32::from(pending_equals_expected),
        }
    }
}

pub(super) fn classify_tx_final_status(
    audit_stopped: bool,
    error_count: i32,
    rolled_back: bool,
    rollback_succeeded: bool,
    deferred_restart: bool,
) -> (i32, i32) {
    let status = if audit_stopped {
        TX_STATUS_FAILED
    } else if error_count == 0 {
        TX_STATUS_COMMITTED
    } else if rolled_back {
        if rollback_succeeded {
            TX_STATUS_ROLLED_BACK
        } else {
            TX_STATUS_ROLLBACK_FAILED
        }
    } else if deferred_restart {
        TX_STATUS_PENDING_RESTART
    } else {
        TX_STATUS_FAILED
    };

    let summary = if audit_stopped {
        TX_SUMMARY_AUDIT_WARNINGS
    } else if error_count == 0 {
        TX_SUMMARY_VERIFIED_APPLY
    } else {
        TX_SUMMARY_ERRORS
    };

    (status, summary)
}

/// Validates TSV rows of restore candidates:
/// `<id>\t<has_reg:0|1>\t<hive_int>\t<reg_path>\t<reg_value_name>\t<has_revert:0|1>`
pub(super) fn validate_restore_batch(tsv: &str) -> Result<(), (i32, i32)> {
    let mut seen = RestoreBatchSeen::default();
    for (idx, line) in tsv.split('\n').enumerate() {
        if line.is_empty() {
            continue;
        }
        let row_index = i32::try_from(idx).map_err(|_| MALFORMED_ROW)?;
        let row = RestoreRow::parse(line, row_index)?;
        seen.accept(&row)?;
    }
    Ok(())
}

/// Answer for a row that does not have the expected shape at all.
const MALFORMED_ROW: (i32, i32) = (-1, -1);

struct RestoreRow<'a> {
    id: &'a str,
    hive: &'a str,
    registry_path: &'a str,
    registry_value_name: &'a str,
    has_registry: bool,
    has_revert: bool,
    row_index: i32,
}

impl<'a> RestoreRow<'a> {
    fn parse(line: &'a str, row_index: i32) -> Result<Self, (i32, i32)> {
        let mut cols = line.split('\t');
        let id = cols.next().ok_or(MALFORMED_ROW)?;
        let has_reg_str = cols.next().ok_or(MALFORMED_ROW)?;
        let hive = cols.next().ok_or(MALFORMED_ROW)?;
        let registry_path = cols.next().ok_or(MALFORMED_ROW)?;
        let registry_value_name = cols.next().ok_or(MALFORMED_ROW)?;
        let has_revert_str = cols.next().ok_or(MALFORMED_ROW)?;
        if cols.next().is_some() {
            return Err(MALFORMED_ROW);
        }
        Ok(Self {
            id,
            hive,
            registry_path,
            registry_value_name,
            has_registry: parse_restore_flag(has_reg_str)?,
            has_revert: parse_restore_flag(has_revert_str)?,
            row_index,
        })
    }

    /// Registry target key, or `None` when the row names no registry value.
    fn registry_target_key(&self) -> Option<String> {
        if !self.has_registry
            || self.registry_path.trim().is_empty()
            || self.registry_value_name.trim().is_empty()
        {
            return None;
        }
        let normalized_path = self.registry_path.trim_end_matches('\\');
        Some(format!(
            "{}|{}|{}",
            self.hive,
            normalized_path.to_lowercase(),
            self.registry_value_name.to_lowercase()
        ))
    }
}

fn parse_restore_flag(text: &str) -> Result<bool, (i32, i32)> {
    match text {
        "0" => Ok(false),
        "1" => Ok(true),
        _ => Err(MALFORMED_ROW),
    }
}

/// IDs and registry targets already claimed by earlier rows.
#[derive(Default)]
struct RestoreBatchSeen {
    ids: HashSet<String>,
    registry_targets: HashSet<String>,
}

impl RestoreBatchSeen {
    fn accept(&mut self, row: &RestoreRow<'_>) -> Result<(), (i32, i32)> {
        if row.id.trim().is_empty() || !self.ids.insert(row.id.to_lowercase()) {
            return Err((RESTORE_BATCH_ERR_DUPLICATE_OR_EMPTY_ID, row.row_index));
        }
        if let Some(key) = row.registry_target_key() {
            if !self.registry_targets.insert(key) {
                return Err((RESTORE_BATCH_ERR_DUPLICATE_REGISTRY_TARGET, row.row_index));
            }
        }
        if !row.has_revert {
            return Err((RESTORE_BATCH_ERR_MISSING_REVERT, row.row_index));
        }
        Ok(())
    }
}
