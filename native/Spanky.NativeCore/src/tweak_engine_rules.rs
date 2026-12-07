//! Pure decision, batch validation, state-transition and classification rules
//! for TweakEngine (Part02: ApplyCoreAsync and RestoreOriginalCoreAsync).

use std::collections::HashSet;
use std::panic::catch_unwind;

use crate::bounded_utf16_or_empty;

const MAX_MESSAGE_UNITS: usize = 4_096;
const MAX_AREA_UNITS: usize = 512;
const MAX_RESTORE_BATCH_BYTES: usize = 2 * 1024 * 1024;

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

fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

fn is_unsupported_preflight_message(message: &str) -> bool {
    let lower = message.to_lowercase();
    lower.contains("windows build")
        || lower.contains("compatibility")
        || lower.contains("hardware scope")
        || lower.contains("provider není")
}

fn classify_verify_outcome(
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

fn classify_tx_final_status(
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
fn validate_restore_batch(tsv: &str) -> Result<(), (i32, i32)> {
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

#[no_mangle]
pub extern "C" fn spanky_tweak_engine_is_unsupported_preflight_message(message: *const u16) -> i32 {
    catch_unwind(|| {
        // SAFETY: caller provides null or a NUL-terminated UTF-16 string.
        let Some(text) = (unsafe { bounded_utf16_or_empty(message, MAX_MESSAGE_UNITS) }) else {
            return -1;
        };
        i32::from(is_unsupported_preflight_message(&text))
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_tweak_engine_classify_verify_outcome(
    verified: u8,
    restart_required: u8,
    actual: u8,
    pending_equals_expected: u8,
    out: *mut TweakVerifyTransitionOutput,
) -> i32 {
    catch_unwind(|| {
        if out.is_null() {
            return -1;
        }
        let Some(ver) = flag(verified) else {
            return -1;
        };
        let Some(restart) = flag(restart_required) else {
            return -1;
        };
        let Some(act) = flag(actual) else {
            return -1;
        };
        let Some(pending_match) = flag(pending_equals_expected) else {
            return -1;
        };
        let transition = classify_verify_outcome(ver, restart, act, pending_match);
        // SAFETY: `out` is verified non-null and points to caller-owned `TweakVerifyTransitionOutput`.
        unsafe {
            *out = transition;
        }
        0
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_tweak_engine_should_include_current_in_rollback(
    is_loaded: u8,
    current: u8,
    previous: u8,
) -> i32 {
    catch_unwind(|| {
        let Some(loaded) = flag(is_loaded) else {
            return -1;
        };
        let Some(curr) = flag(current) else {
            return -1;
        };
        let Some(prev) = flag(previous) else {
            return -1;
        };
        i32::from(!(loaded && curr == prev))
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_tweak_engine_should_record_batch_history(
    error_count: i32,
    audit_stopped: u8,
    batch_len: i32,
    history_area: *const u16,
) -> i32 {
    catch_unwind(|| {
        if error_count < 0 || batch_len < 0 {
            return -1;
        }
        let Some(stopped) = flag(audit_stopped) else {
            return -1;
        };
        // SAFETY: caller provides null or a NUL-terminated UTF-16 string.
        let Some(area) = (unsafe { bounded_utf16_or_empty(history_area, MAX_AREA_UNITS) }) else {
            return -1;
        };
        let effective_area = if area.is_empty() {
            "tweaks"
        } else {
            area.as_str()
        };
        i32::from(
            error_count == 0
                && !stopped
                && batch_len > 0
                && !effective_area.eq_ignore_ascii_case("smoke"),
        )
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_tweak_engine_classify_tx_final_status(
    audit_stopped: u8,
    error_count: i32,
    rolled_back: u8,
    rollback_succeeded: u8,
    deferred_restart: u8,
    out_summary_kind: *mut i32,
) -> i32 {
    catch_unwind(|| {
        if out_summary_kind.is_null() || error_count < 0 {
            return -1;
        }
        let Some(stopped) = flag(audit_stopped) else {
            return -1;
        };
        let Some(rolled) = flag(rolled_back) else {
            return -1;
        };
        let Some(rb_ok) = flag(rollback_succeeded) else {
            return -1;
        };
        let Some(deferred) = flag(deferred_restart) else {
            return -1;
        };
        let (status, summary) =
            classify_tx_final_status(stopped, error_count, rolled, rb_ok, deferred);
        // SAFETY: `out_summary_kind` is verified non-null.
        unsafe {
            *out_summary_kind = summary;
        }
        status
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_tweak_engine_restore_intent_is_current(
    is_busy: u8,
    live_current: u8,
    snap_current: u8,
    live_pending: u8,
    snap_pending: u8,
    live_loaded: u8,
    snap_loaded: u8,
) -> i32 {
    catch_unwind(|| {
        let Some(busy) = flag(is_busy) else {
            return -1;
        };
        let Some(lc) = flag(live_current) else {
            return -1;
        };
        let Some(sc) = flag(snap_current) else {
            return -1;
        };
        let Some(lp) = flag(live_pending) else {
            return -1;
        };
        let Some(sp) = flag(snap_pending) else {
            return -1;
        };
        let Some(ll) = flag(live_loaded) else {
            return -1;
        };
        let Some(sl) = flag(snap_loaded) else {
            return -1;
        };
        i32::from(!busy && lc == sc && lp == sp && ll == sl)
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_tweak_engine_validate_restore_batch_utf8(
    rows_utf8: *const u8,
    rows_len: usize,
    out_failed_index: *mut i32,
) -> i32 {
    catch_unwind(|| {
        if out_failed_index.is_null() || rows_len > MAX_RESTORE_BATCH_BYTES {
            return -1;
        }
        // SAFETY: `out_failed_index` is verified non-null.
        unsafe {
            *out_failed_index = -1;
        }
        if rows_len == 0 {
            return RESTORE_BATCH_OK;
        }
        if rows_utf8.is_null() {
            return -1;
        }
        // SAFETY: `rows_utf8` is non-null and valid for `rows_len` readable bytes.
        let bytes = unsafe { std::slice::from_raw_parts(rows_utf8, rows_len) };
        let Ok(tsv) = std::str::from_utf8(bytes) else {
            return -1;
        };
        match validate_restore_batch(tsv) {
            Ok(()) => RESTORE_BATCH_OK,
            Err((code, index)) => {
                // SAFETY: `out_failed_index` is verified non-null.
                unsafe {
                    *out_failed_index = index;
                }
                code
            }
        }
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_tweak_engine_restore_drift_detected(
    intent_is_loaded: u8,
    verified_before: u8,
    live_current: u8,
    intent_current: u8,
    live_pending: u8,
    intent_pending: u8,
) -> i32 {
    catch_unwind(|| {
        let Some(loaded) = flag(intent_is_loaded) else {
            return -1;
        };
        let Some(before) = flag(verified_before) else {
            return -1;
        };
        let Some(lc) = flag(live_current) else {
            return -1;
        };
        let Some(ic) = flag(intent_current) else {
            return -1;
        };
        let Some(lp) = flag(live_pending) else {
            return -1;
        };
        let Some(ip) = flag(intent_pending) else {
            return -1;
        };
        i32::from(loaded && (before != ic || lc != ic || lp != ip))
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_tweak_engine_classify_restore_post_state(
    restart_required: u8,
    actual: u8,
    live_pending: u8,
    intent_pending: u8,
) -> i32 {
    catch_unwind(|| {
        let Some(restart) = flag(restart_required) else {
            return -1;
        };
        let Some(act) = flag(actual) else {
            return -1;
        };
        let Some(lp) = flag(live_pending) else {
            return -1;
        };
        let Some(ip) = flag(intent_pending) else {
            return -1;
        };
        let exec_state = if restart {
            EXEC_STATE_REQUIRES_RESTART
        } else if act {
            EXEC_STATE_APPLIED
        } else {
            EXEC_STATE_NOT_APPLIED
        };
        let mut mask = exec_state;
        if lp != ip {
            mask |= RESTORE_POST_USER_RESTAGED_FLAG;
        }
        mask
    })
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn to_utf16z(s: &str) -> Vec<u16> {
        s.encode_utf16().chain(std::iter::once(0)).collect()
    }

    #[test]
    fn preflight_unsupported_message_detection_is_case_insensitive_with_czech_diacritics() {
        let m1 = to_utf16z("Vyžaduje novější WINDOWS BUILD 22621");
        let m2 = to_utf16z("Missing hardware scope for this GPU");
        let m3 = to_utf16z("Provider NENÍ dostupný v tomto systému");
        let m4 = to_utf16z("Compatibility check failed");
        let m5 = to_utf16z("Přístup odepřen");

        assert_eq!(
            spanky_tweak_engine_is_unsupported_preflight_message(m1.as_ptr()),
            1
        );
        assert_eq!(
            spanky_tweak_engine_is_unsupported_preflight_message(m2.as_ptr()),
            1
        );
        assert_eq!(
            spanky_tweak_engine_is_unsupported_preflight_message(m3.as_ptr()),
            1
        );
        assert_eq!(
            spanky_tweak_engine_is_unsupported_preflight_message(m4.as_ptr()),
            1
        );
        assert_eq!(
            spanky_tweak_engine_is_unsupported_preflight_message(m5.as_ptr()),
            0
        );
        assert_eq!(
            spanky_tweak_engine_is_unsupported_preflight_message(std::ptr::null()),
            0
        );
    }

    #[test]
    fn verify_outcome_and_tx_final_status_transitions_cover_all_branches() {
        let mut out = TweakVerifyTransitionOutput {
            execution_state: -1,
            status_kind: -1,
            action: -1,
            sync_pending_to_actual: -1,
        };
        assert_eq!(
            spanky_tweak_engine_classify_verify_outcome(1, 0, 1, 1, &mut out),
            0
        );
        assert_eq!(
            out,
            TweakVerifyTransitionOutput {
                execution_state: EXEC_STATE_APPLIED,
                status_kind: VERIFY_STATUS_VERIFIED,
                action: VERIFY_ACTION_VERIFIED_CONTINUE,
                sync_pending_to_actual: 1,
            }
        );

        assert_eq!(
            spanky_tweak_engine_classify_verify_outcome(0, 1, 0, 1, &mut out),
            0
        );
        assert_eq!(
            out,
            TweakVerifyTransitionOutput {
                execution_state: EXEC_STATE_REQUIRES_RESTART,
                status_kind: VERIFY_STATUS_PENDING_RESTART,
                action: VERIFY_ACTION_DEFERRED_RESTART_CONTINUE,
                sync_pending_to_actual: 0,
            }
        );

        assert_eq!(
            spanky_tweak_engine_classify_verify_outcome(0, 0, 0, 1, &mut out),
            0
        );
        assert_eq!(
            out,
            TweakVerifyTransitionOutput {
                execution_state: EXEC_STATE_FAILED,
                status_kind: VERIFY_STATUS_UNVERIFIED,
                action: VERIFY_ACTION_ROLLBACK_AND_BREAK,
                sync_pending_to_actual: 0,
            }
        );

        let mut summary = -1;
        assert_eq!(
            spanky_tweak_engine_classify_tx_final_status(1, 0, 0, 1, 0, &mut summary),
            TX_STATUS_FAILED
        );
        assert_eq!(summary, TX_SUMMARY_AUDIT_WARNINGS);

        assert_eq!(
            spanky_tweak_engine_classify_tx_final_status(0, 0, 0, 1, 0, &mut summary),
            TX_STATUS_COMMITTED
        );
        assert_eq!(summary, TX_SUMMARY_VERIFIED_APPLY);

        assert_eq!(
            spanky_tweak_engine_classify_tx_final_status(0, 1, 1, 1, 0, &mut summary),
            TX_STATUS_ROLLED_BACK
        );
        assert_eq!(summary, TX_SUMMARY_ERRORS);

        assert_eq!(
            spanky_tweak_engine_classify_tx_final_status(0, 1, 1, 0, 0, &mut summary),
            TX_STATUS_ROLLBACK_FAILED
        );
        assert_eq!(
            spanky_tweak_engine_classify_tx_final_status(0, 1, 0, 1, 1, &mut summary),
            TX_STATUS_PENDING_RESTART
        );
    }

    #[test]
    fn restore_batch_validation_detects_duplicates_conflicts_and_missing_revert() {
        let mut failed_idx = -1;
        let valid = "tweak.a\t1\t-2147483646\tSOFTWARE\\Test\\\tValA\t1\ntweak.b\t1\t-2147483646\tSOFTWARE\\Test\tValB\t1\n";
        assert_eq!(
            spanky_tweak_engine_validate_restore_batch_utf8(
                valid.as_bytes().as_ptr(),
                valid.len(),
                &mut failed_idx
            ),
            RESTORE_BATCH_OK
        );
        assert_eq!(failed_idx, -1);

        // Duplicate ID (case-insensitive)
        let dup_id = "tweak.a\t0\t0\t\t\t1\nTWEAK.A\t0\t0\t\t\t1\n";
        assert_eq!(
            spanky_tweak_engine_validate_restore_batch_utf8(
                dup_id.as_bytes().as_ptr(),
                dup_id.len(),
                &mut failed_idx
            ),
            RESTORE_BATCH_ERR_DUPLICATE_OR_EMPTY_ID
        );
        assert_eq!(failed_idx, 1);

        // Duplicate registry target with trailing backslash normalization
        let dup_reg = "tweak.a\t1\t-2147483646\tSOFTWARE\\Test\\\\\tValA\t1\ntweak.b\t1\t-2147483646\tsoftware\\test\tvala\t1\n";
        assert_eq!(
            spanky_tweak_engine_validate_restore_batch_utf8(
                dup_reg.as_bytes().as_ptr(),
                dup_reg.len(),
                &mut failed_idx
            ),
            RESTORE_BATCH_ERR_DUPLICATE_REGISTRY_TARGET
        );
        assert_eq!(failed_idx, 1);

        // Missing revert on second row
        let no_revert = "tweak.a\t0\t0\t\t\t1\ntweak.b\t0\t0\t\t\t0\n";
        assert_eq!(
            spanky_tweak_engine_validate_restore_batch_utf8(
                no_revert.as_bytes().as_ptr(),
                no_revert.len(),
                &mut failed_idx
            ),
            RESTORE_BATCH_ERR_MISSING_REVERT
        );
        assert_eq!(failed_idx, 1);
    }

    #[test]
    fn restore_intent_drift_history_and_post_state_rules_match_contract() {
        assert_eq!(
            spanky_tweak_engine_restore_intent_is_current(0, 1, 1, 0, 0, 1, 1),
            1
        );
        assert_eq!(
            spanky_tweak_engine_restore_intent_is_current(1, 1, 1, 0, 0, 1, 1),
            0
        );
        assert_eq!(
            spanky_tweak_engine_restore_drift_detected(1, 0, 1, 1, 1, 1),
            1
        );
        assert_eq!(
            spanky_tweak_engine_restore_drift_detected(0, 0, 1, 1, 1, 1),
            0
        );
        assert_eq!(
            spanky_tweak_engine_should_include_current_in_rollback(1, 0, 0),
            0
        );
        assert_eq!(
            spanky_tweak_engine_should_include_current_in_rollback(1, 1, 0),
            1
        );
        assert_eq!(
            spanky_tweak_engine_should_include_current_in_rollback(0, 0, 0),
            1
        );

        let smoke = to_utf16z("Smoke");
        let gaming = to_utf16z("Gaming");
        assert_eq!(
            spanky_tweak_engine_should_record_batch_history(0, 0, 2, smoke.as_ptr()),
            0
        );
        assert_eq!(
            spanky_tweak_engine_should_record_batch_history(0, 0, 2, gaming.as_ptr()),
            1
        );
        assert_eq!(
            spanky_tweak_engine_should_record_batch_history(0, 1, 2, gaming.as_ptr()),
            0
        );

        assert_eq!(
            spanky_tweak_engine_classify_restore_post_state(0, 1, 0, 1),
            EXEC_STATE_APPLIED | RESTORE_POST_USER_RESTAGED_FLAG
        );
        assert_eq!(
            spanky_tweak_engine_classify_restore_post_state(1, 0, 1, 1),
            EXEC_STATE_REQUIRES_RESTART
        );
    }
}
