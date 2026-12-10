use super::*;

pub(super) fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

pub(super) fn message_indicates_elevation(message: &str) -> bool {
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
