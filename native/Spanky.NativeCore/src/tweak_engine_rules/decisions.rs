//! The pure rules behind the exports: preflight classification, verify
//! transitions, transaction final status and restore batch validation.

use std::collections::HashSet;

use super::codes::*;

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
    let mut seen_ids: HashSet<String> = HashSet::new();
    let mut seen_registry_targets: HashSet<String> = HashSet::new();

    for (idx, line) in tsv.split('\n').enumerate() {
        if line.is_empty() {
            continue;
        }
        let mut cols = line.split('\t');
        let Some(id) = cols.next() else {
            return Err((-1, -1));
        };
        let Some(has_reg_str) = cols.next() else {
            return Err((-1, -1));
        };
        let Some(hive_str) = cols.next() else {
            return Err((-1, -1));
        };
        let Some(reg_path) = cols.next() else {
            return Err((-1, -1));
        };
        let Some(reg_value_name) = cols.next() else {
            return Err((-1, -1));
        };
        let Some(has_revert_str) = cols.next() else {
            return Err((-1, -1));
        };
        if cols.next().is_some() {
            return Err((-1, -1));
        }
        let has_reg = match has_reg_str {
            "0" => false,
            "1" => true,
            _ => return Err((-1, -1)),
        };
        let has_revert = match has_revert_str {
            "0" => false,
            "1" => true,
            _ => return Err((-1, -1)),
        };
        let row_index = i32::try_from(idx).unwrap_or(-1);
        if row_index < 0 {
            return Err((-1, -1));
        }

        if id.trim().is_empty() || !seen_ids.insert(id.to_lowercase()) {
            return Err((RESTORE_BATCH_ERR_DUPLICATE_OR_EMPTY_ID, row_index));
        }
        if has_reg && !reg_path.trim().is_empty() && !reg_value_name.trim().is_empty() {
            let normalized_path = reg_path.trim_end_matches('\\');
            let target_key = format!(
                "{}|{}|{}",
                hive_str,
                normalized_path.to_lowercase(),
                reg_value_name.to_lowercase()
            );
            if !seen_registry_targets.insert(target_key) {
                return Err((RESTORE_BATCH_ERR_DUPLICATE_REGISTRY_TARGET, row_index));
            }
        }
        if !has_revert {
            return Err((RESTORE_BATCH_ERR_MISSING_REVERT, row_index));
        }
    }

    Ok(())
}
