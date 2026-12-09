//! Pure orchestration, freshness, classification, and state-transition rules
//! for TweakEngine.cs and TweakEngine.Part03.cs (Wave 12, ABI 0x000D9000).
//!
//! Kept strictly disjoint from `tweak_engine_rules.rs` (Part02).

use std::panic::catch_unwind;

use crate::bounded_utf16_or_empty;

const MAX_DATE_TICKS: i64 = 3_155_378_975_999_999_999;
const MAX_MESSAGE_UNITS: usize = 4_096;
const MAX_REASON_UNITS: usize = 256;

/// Mirrors `SpankyhoOptimizer.Models.TweakExecutionState`.
pub(crate) const CORE_EXEC_UNSUPPORTED: i32 = 0;
pub(crate) const CORE_EXEC_NOT_APPLIED: i32 = 1;
pub(crate) const CORE_EXEC_APPLIED: i32 = 2;
pub(crate) const CORE_EXEC_FAILED: i32 = 3;
pub(crate) const CORE_EXEC_REQUIRES_RESTART: i32 = 4;
pub(crate) const CORE_EXEC_REQUIRES_ELEVATION: i32 = 5;

pub(crate) const INVALIDATE_UNSUPPORTED: i32 = 0;
pub(crate) const INVALIDATE_REQUIRES_ELEVATION: i32 = 1;
pub(crate) const INVALIDATE_FAILED: i32 = 2;

pub(crate) const ROLLBACK_FLAG_MATCHED_PREVIOUS: i32 = 1 << 0;
pub(crate) const ROLLBACK_FLAG_SYNC_PENDING: i32 = 1 << 1;

pub(crate) const RESTORE_RESYNC_FLAG_USER_RESTAGED: i32 = 1 << 0;
pub(crate) const RESTORE_RESYNC_FLAG_SYNC_PENDING: i32 = 1 << 1;
pub(crate) const RESTORE_RESYNC_FLAG_CANCELLED_STATUS: i32 = 1 << 2;

const VERIFY_RETRY_DELAYS_MS: [i32; 4] = [0, 220, 650, 1450];

fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

fn message_indicates_elevation(message: &str) -> bool {
    if message.is_empty() {
        return false;
    }
    let lower = message.to_lowercase();
    lower.contains("uac")
        || lower.contains("oprávnění správce")
        || lower.contains("access is denied")
        || lower.contains("přístup byl odepřen")
}

#[no_mangle]
pub extern "C" fn spanky_tweak_core_command_parallelism(processor_count: i32) -> i32 {
    catch_unwind(|| {
        if processor_count < 0 {
            return -1;
        }
        (processor_count / 2).clamp(3, 6)
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_tweak_core_is_detection_fresh(
    is_loaded: u8,
    has_last_verified: u8,
    last_verified_ticks: i64,
    now_ticks: i64,
    max_age_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        let Some(loaded) = flag(is_loaded) else {
            return -1;
        };
        let Some(has_last) = flag(has_last_verified) else {
            return -1;
        };
        if !(0..=MAX_DATE_TICKS).contains(&last_verified_ticks)
            || !(0..=MAX_DATE_TICKS).contains(&now_ticks)
        {
            return -1;
        }
        if !loaded || !has_last || max_age_ticks < 0 {
            return 0;
        }
        if last_verified_ticks > now_ticks {
            return 0;
        }
        i32::from(now_ticks - last_verified_ticks <= max_age_ticks)
    })
    .unwrap_or(-1)
}

/// # Safety
/// `out_preserve_user_edit` must be null or point to a valid aligned `i32`.
#[no_mangle]
pub unsafe extern "C" fn spanky_tweak_core_classify_detect_transition(
    reset_pending: u8,
    was_loaded: u8,
    was_dirty: u8,
    detected_value: u8,
    prev_exec_state: i32,
    out_preserve_user_edit: *mut i32,
) -> i32 {
    catch_unwind(|| {
        if out_preserve_user_edit.is_null() || !out_preserve_user_edit.is_aligned() {
            return -1;
        }
        if !(CORE_EXEC_UNSUPPORTED..=CORE_EXEC_REQUIRES_ELEVATION).contains(&prev_exec_state) {
            return -1;
        }
        let Some(reset) = flag(reset_pending) else {
            return -1;
        };
        let Some(loaded) = flag(was_loaded) else {
            return -1;
        };
        let Some(dirty) = flag(was_dirty) else {
            return -1;
        };
        let Some(value) = flag(detected_value) else {
            return -1;
        };

        let preserve = !reset && loaded && dirty;
        // SAFETY: `out_preserve_user_edit` is verified non-null and aligned.
        unsafe {
            *out_preserve_user_edit = i32::from(preserve);
        }

        if value && prev_exec_state == CORE_EXEC_REQUIRES_RESTART {
            CORE_EXEC_REQUIRES_RESTART
        } else if value {
            CORE_EXEC_APPLIED
        } else {
            CORE_EXEC_NOT_APPLIED
        }
    })
    .unwrap_or(-1)
}

/// # Safety
/// `message_utf16` must be null or a valid NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_tweak_core_is_elevation_error(
    is_auth_or_security_ex: u8,
    has_inner_win32_ex: u8,
    inner_win32_code: i32,
    message_utf16: *const u16,
) -> i32 {
    catch_unwind(|| {
        let Some(auth_or_sec) = flag(is_auth_or_security_ex) else {
            return -1;
        };
        let Some(has_win32) = flag(has_inner_win32_ex) else {
            return -1;
        };
        if auth_or_sec || (has_win32 && matches!(inner_win32_code, 5 | 1223)) {
            return 1;
        }
        // SAFETY: caller passes null or a NUL-terminated UTF-16 string.
        let Some(message) = (unsafe { bounded_utf16_or_empty(message_utf16, MAX_MESSAGE_UNITS) })
        else {
            return -1;
        };
        i32::from(message_indicates_elevation(&message))
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_tweak_core_classify_invalidation(
    is_not_supported: u8,
    is_elevation: u8,
) -> i32 {
    catch_unwind(|| {
        let Some(not_supported) = flag(is_not_supported) else {
            return -1;
        };
        let Some(elevation) = flag(is_elevation) else {
            return -1;
        };
        if not_supported {
            INVALIDATE_UNSUPPORTED
        } else if elevation {
            INVALIDATE_REQUIRES_ELEVATION
        } else {
            INVALIDATE_FAILED
        }
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_tweak_core_apply_intent_is_current(
    is_loaded: u8,
    is_busy: u8,
    live_current: u8,
    previous: u8,
    live_pending: u8,
    expected: u8,
) -> i32 {
    catch_unwind(|| {
        let Some(loaded) = flag(is_loaded) else {
            return -1;
        };
        let Some(busy) = flag(is_busy) else {
            return -1;
        };
        let Some(lc) = flag(live_current) else {
            return -1;
        };
        let Some(prev) = flag(previous) else {
            return -1;
        };
        let Some(lp) = flag(live_pending) else {
            return -1;
        };
        let Some(exp) = flag(expected) else {
            return -1;
        };
        i32::from(loaded && !busy && lc == prev && lp == exp && prev != exp)
    })
    .unwrap_or(-1)
}

/// # Safety
/// `out_flags` must be null or point to a valid aligned `i32`.
#[no_mangle]
pub unsafe extern "C" fn spanky_tweak_core_classify_rollback_outcome(
    actual: u8,
    previous: u8,
    live_pending: u8,
    expected: u8,
    out_flags: *mut i32,
) -> i32 {
    catch_unwind(|| {
        if out_flags.is_null() || !out_flags.is_aligned() {
            return -1;
        }
        let Some(act) = flag(actual) else {
            return -1;
        };
        let Some(prev) = flag(previous) else {
            return -1;
        };
        let Some(lp) = flag(live_pending) else {
            return -1;
        };
        let Some(exp) = flag(expected) else {
            return -1;
        };

        let matched = act == prev;
        let sync_pending = lp == exp;
        let mut flags = 0;
        if matched {
            flags |= ROLLBACK_FLAG_MATCHED_PREVIOUS;
        }
        if sync_pending {
            flags |= ROLLBACK_FLAG_SYNC_PENDING;
        }
        // SAFETY: `out_flags` is verified non-null and aligned.
        unsafe {
            *out_flags = flags;
        }

        if matched {
            if act {
                CORE_EXEC_APPLIED
            } else {
                CORE_EXEC_NOT_APPLIED
            }
        } else {
            CORE_EXEC_FAILED
        }
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_tweak_core_verify_retry_delay_ms(attempt_index: i32) -> i32 {
    catch_unwind(|| {
        let Ok(idx) = usize::try_from(attempt_index) else {
            return -1;
        };
        VERIFY_RETRY_DELAYS_MS.get(idx).copied().unwrap_or(-1)
    })
    .unwrap_or(-1)
}

/// # Safety
/// `reason_utf16` must be null or a valid NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_tweak_core_classify_restore_resync(
    live_pending: u8,
    previous_selection: u8,
    reason_utf16: *const u16,
) -> i32 {
    catch_unwind(|| {
        let Some(lp) = flag(live_pending) else {
            return -1;
        };
        let Some(prev_sel) = flag(previous_selection) else {
            return -1;
        };
        // SAFETY: caller passes null or a NUL-terminated UTF-16 string.
        let Some(reason) = (unsafe { bounded_utf16_or_empty(reason_utf16, MAX_REASON_UNITS) })
        else {
            return -1;
        };

        let user_restaged = lp != prev_sel;
        let mut mask = 0;
        if user_restaged {
            mask |= RESTORE_RESYNC_FLAG_USER_RESTAGED;
        } else {
            mask |= RESTORE_RESYNC_FLAG_SYNC_PENDING;
        }
        if reason == "restore-original-cancelled" {
            mask |= RESTORE_RESYNC_FLAG_CANCELLED_STATUS;
        }
        mask
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_tweak_core_should_sync_pending_on_actual_resync(
    has_expected: u8,
    live_pending: u8,
    expected_selection: u8,
) -> i32 {
    catch_unwind(|| {
        let Some(has_exp) = flag(has_expected) else {
            return -1;
        };
        let Some(lp) = flag(live_pending) else {
            return -1;
        };
        let Some(exp) = flag(expected_selection) else {
            return -1;
        };
        i32::from(!has_exp || lp == exp)
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_tweak_core_should_use_elevated_worker(
    requires_admin: u8,
    is_worker: u8,
    is_administrator: u8,
) -> i32 {
    catch_unwind(|| {
        let Some(admin_req) = flag(requires_admin) else {
            return -1;
        };
        let Some(worker) = flag(is_worker) else {
            return -1;
        };
        let Some(is_admin) = flag(is_administrator) else {
            return -1;
        };
        i32::from(admin_req && !worker && !is_admin)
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
    fn command_parallelism_clamps_expected_range_and_rejects_negative() {
        assert_eq!(spanky_tweak_core_command_parallelism(-1), -1);
        assert_eq!(spanky_tweak_core_command_parallelism(0), 3);
        assert_eq!(spanky_tweak_core_command_parallelism(4), 3);
        assert_eq!(spanky_tweak_core_command_parallelism(8), 4);
        assert_eq!(spanky_tweak_core_command_parallelism(10), 5);
        assert_eq!(spanky_tweak_core_command_parallelism(16), 6);
        assert_eq!(spanky_tweak_core_command_parallelism(64), 6);
    }

    #[test]
    fn detection_freshness_handles_clock_rollback_bounds_and_unloaded() {
        let now = 639_000_000_000_000_000i64;
        let max_age = 300_000_000i64; // 30s
        assert_eq!(
            spanky_tweak_core_is_detection_fresh(1, 1, now - 100_000_000, now, max_age),
            1
        );
        assert_eq!(
            spanky_tweak_core_is_detection_fresh(1, 1, now - max_age, now, max_age),
            1
        );
        assert_eq!(
            spanky_tweak_core_is_detection_fresh(1, 1, now - max_age - 1, now, max_age),
            0
        );
        // Future timestamp (wall clock rollback) must not be fresh.
        assert_eq!(
            spanky_tweak_core_is_detection_fresh(1, 1, now + 1, now, max_age),
            0
        );
        assert_eq!(
            spanky_tweak_core_is_detection_fresh(0, 1, now, now, max_age),
            0
        );
        assert_eq!(
            spanky_tweak_core_is_detection_fresh(1, 0, now, now, max_age),
            0
        );
        assert_eq!(spanky_tweak_core_is_detection_fresh(1, 1, now, now, -1), 0);
        assert_eq!(
            spanky_tweak_core_is_detection_fresh(2, 1, now, now, max_age),
            -1
        );
        assert_eq!(
            spanky_tweak_core_is_detection_fresh(1, 1, -1, now, max_age),
            -1
        );
    }

    #[test]
    fn detect_transition_preserves_user_edit_and_restart_state() {
        let mut preserve = -1;
        assert_eq!(
            unsafe {
                spanky_tweak_core_classify_detect_transition(
                    0,
                    1,
                    1,
                    1,
                    CORE_EXEC_REQUIRES_RESTART,
                    &mut preserve,
                )
            },
            CORE_EXEC_REQUIRES_RESTART
        );
        assert_eq!(preserve, 1);

        assert_eq!(
            unsafe {
                spanky_tweak_core_classify_detect_transition(
                    1,
                    1,
                    1,
                    1,
                    CORE_EXEC_APPLIED,
                    &mut preserve,
                )
            },
            CORE_EXEC_APPLIED
        );
        assert_eq!(preserve, 0);

        assert_eq!(
            unsafe {
                spanky_tweak_core_classify_detect_transition(
                    0,
                    1,
                    0,
                    0,
                    CORE_EXEC_REQUIRES_RESTART,
                    &mut preserve,
                )
            },
            CORE_EXEC_NOT_APPLIED
        );
        assert_eq!(preserve, 0);

        assert_eq!(
            unsafe {
                spanky_tweak_core_classify_detect_transition(
                    0,
                    1,
                    0,
                    0,
                    CORE_EXEC_APPLIED,
                    std::ptr::null_mut(),
                )
            },
            -1
        );
    }

    #[test]
    fn elevation_and_invalidation_classification_cover_win32_and_czech_messages() {
        assert_eq!(
            unsafe { spanky_tweak_core_is_elevation_error(1, 0, 0, std::ptr::null()) },
            1
        );
        assert_eq!(
            unsafe { spanky_tweak_core_is_elevation_error(0, 1, 5, std::ptr::null()) },
            1
        );
        assert_eq!(
            unsafe { spanky_tweak_core_is_elevation_error(0, 1, 1223, std::ptr::null()) },
            1
        );
        assert_eq!(
            unsafe { spanky_tweak_core_is_elevation_error(0, 1, 2, std::ptr::null()) },
            0
        );

        for text in [
            "Chyba UAC potvrzení",
            "Vyžaduje OPRÁVNĚNÍ SPRÁVCE pro zápis",
            "Registry: ACCESS IS DENIED",
            "PŘÍSTUP BYL ODEPŘEN při čtení klíče",
        ] {
            let wide = to_utf16z(text);
            assert_eq!(
                unsafe { spanky_tweak_core_is_elevation_error(0, 0, 0, wide.as_ptr()) },
                1,
                "expected elevation match for {text}"
            );
        }

        let benign = to_utf16z("Key not found");
        assert_eq!(
            unsafe { spanky_tweak_core_is_elevation_error(0, 0, 0, benign.as_ptr()) },
            0
        );

        assert_eq!(
            spanky_tweak_core_classify_invalidation(1, 1),
            INVALIDATE_UNSUPPORTED
        );
        assert_eq!(
            spanky_tweak_core_classify_invalidation(0, 1),
            INVALIDATE_REQUIRES_ELEVATION
        );
        assert_eq!(
            spanky_tweak_core_classify_invalidation(0, 0),
            INVALIDATE_FAILED
        );
        assert_eq!(spanky_tweak_core_classify_invalidation(2, 0), -1);
    }

    #[test]
    fn apply_intent_rollback_retry_resync_and_worker_rules_match_contract() {
        assert_eq!(
            spanky_tweak_core_apply_intent_is_current(1, 0, 0, 0, 1, 1),
            1
        );
        assert_eq!(
            spanky_tweak_core_apply_intent_is_current(1, 1, 0, 0, 1, 1),
            0
        );
        assert_eq!(
            spanky_tweak_core_apply_intent_is_current(1, 0, 1, 1, 1, 1),
            0
        );
        assert_eq!(
            spanky_tweak_core_apply_intent_is_current(1, 0, 0, 0, 0, 1),
            0
        );

        let mut flags = 0;
        assert_eq!(
            unsafe { spanky_tweak_core_classify_rollback_outcome(1, 1, 0, 0, &mut flags) },
            CORE_EXEC_APPLIED
        );
        assert_eq!(
            flags,
            ROLLBACK_FLAG_MATCHED_PREVIOUS | ROLLBACK_FLAG_SYNC_PENDING
        );

        assert_eq!(
            unsafe { spanky_tweak_core_classify_rollback_outcome(0, 1, 1, 0, &mut flags) },
            CORE_EXEC_FAILED
        );
        assert_eq!(flags, 0);

        assert_eq!(spanky_tweak_core_verify_retry_delay_ms(0), 0);
        assert_eq!(spanky_tweak_core_verify_retry_delay_ms(1), 220);
        assert_eq!(spanky_tweak_core_verify_retry_delay_ms(2), 650);
        assert_eq!(spanky_tweak_core_verify_retry_delay_ms(3), 1450);
        assert_eq!(spanky_tweak_core_verify_retry_delay_ms(4), -1);
        assert_eq!(spanky_tweak_core_verify_retry_delay_ms(-1), -1);

        let cancelled = to_utf16z("restore-original-cancelled");
        let other = to_utf16z("restore-original-failed");
        assert_eq!(
            unsafe { spanky_tweak_core_classify_restore_resync(1, 1, cancelled.as_ptr()) },
            RESTORE_RESYNC_FLAG_SYNC_PENDING | RESTORE_RESYNC_FLAG_CANCELLED_STATUS
        );
        assert_eq!(
            unsafe { spanky_tweak_core_classify_restore_resync(0, 1, other.as_ptr()) },
            RESTORE_RESYNC_FLAG_USER_RESTAGED
        );

        assert_eq!(
            spanky_tweak_core_should_sync_pending_on_actual_resync(0, 1, 0),
            1
        );
        assert_eq!(
            spanky_tweak_core_should_sync_pending_on_actual_resync(1, 1, 1),
            1
        );
        assert_eq!(
            spanky_tweak_core_should_sync_pending_on_actual_resync(1, 0, 1),
            0
        );

        assert_eq!(spanky_tweak_core_should_use_elevated_worker(1, 0, 0), 1);
        assert_eq!(spanky_tweak_core_should_use_elevated_worker(1, 1, 0), 0);
        assert_eq!(spanky_tweak_core_should_use_elevated_worker(1, 0, 1), 0);
        assert_eq!(spanky_tweak_core_should_use_elevated_worker(0, 0, 0), 0);
    }
}
