//! `spanky_tweak_engine_*` entry points exported to the managed side.

use std::panic::catch_unwind;

use crate::bounded_utf16_or_empty;

use super::codes::*;
use super::decisions::*;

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
