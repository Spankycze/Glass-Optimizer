use super::*;
use super::part1::*;

pub(super) fn write_hkcu_state(
    subkey: &str,
    version: &str,
    consecutive_failures: i32,
    last_start_binary: i64,
    last_complete_binary: i64,
) -> Result<(), WIN32_ERROR> {
    let wide_subkey = to_wide_nul(subkey);
    let mut raw_key = HKEY::default();
    // SAFETY: `wide_subkey` is NUL-terminated UTF-16 and `raw_key` is a valid output pointer.
    let status = unsafe {
        RegCreateKeyExW(
            HKEY_CURRENT_USER,
            PCWSTR(wide_subkey.as_ptr()),
            Some(0),
            PCWSTR::null(),
            REG_OPTION_NON_VOLATILE,
            KEY_SET_VALUE,
            None,
            &mut raw_key,
            None,
        )
    };
    if status != ERROR_SUCCESS {
        return Err(status);
    }
    let key = OwnedHkey(raw_key);

    let wide_version = to_wide_nul(version);
    let mut version_bytes = Vec::with_capacity(wide_version.len() * 2);
    for unit in &wide_version {
        version_bytes.extend_from_slice(&unit.to_le_bytes());
    }
    let version_name = to_wide_nul("Version");
    let status = unsafe {
        RegSetValueExW(
            key.0,
            PCWSTR(version_name.as_ptr()),
            Some(0),
            REG_SZ,
            Some(&version_bytes),
        )
    };
    if status != ERROR_SUCCESS {
        return Err(status);
    }

    let failures_bytes = consecutive_failures.to_le_bytes();
    let failures_name = to_wide_nul("ConsecutiveFailures");
    let status = unsafe {
        RegSetValueExW(
            key.0,
            PCWSTR(failures_name.as_ptr()),
            Some(0),
            REG_DWORD,
            Some(&failures_bytes),
        )
    };
    if status != ERROR_SUCCESS {
        return Err(status);
    }

    let start_bytes = last_start_binary.to_le_bytes();
    let start_name = to_wide_nul("LastStartUtc");
    let status = unsafe {
        RegSetValueExW(
            key.0,
            PCWSTR(start_name.as_ptr()),
            Some(0),
            REG_QWORD,
            Some(&start_bytes),
        )
    };
    if status != ERROR_SUCCESS {
        return Err(status);
    }

    let complete_bytes = last_complete_binary.to_le_bytes();
    let complete_name = to_wide_nul("LastCompleteUtc");
    let status = unsafe {
        RegSetValueExW(
            key.0,
            PCWSTR(complete_name.as_ptr()),
            Some(0),
            REG_QWORD,
            Some(&complete_bytes),
        )
    };
    if status != ERROR_SUCCESS {
        return Err(status);
    }

    Ok(())
}

/// Evaluates the crash-loop startup state transition.
///
/// Return codes:
/// - `0`: success (`out_eval` populated)
/// - `-1`: invalid arguments or internal error
#[no_mangle]
pub extern "C" fn spanky_crash_loop_evaluate(
    current_version: *const u16,
    has_previous: u8,
    previous_version: *const u16,
    previous_failures: i32,
    previous_last_start_ticks: i64,
    has_previous_last_complete: u8,
    previous_last_complete_ticks: i64,
    forced_for_run: u8,
    out_eval: *mut CrashLoopEvaluation,
) -> i32 {
    catch_unwind(|| {
        if out_eval.is_null() {
            return RC_ERROR;
        }
        let Some(has_prev) = parse_flag(has_previous) else {
            return RC_ERROR;
        };
        let Some(has_complete) = parse_flag(has_previous_last_complete) else {
            return RC_ERROR;
        };
        let Some(forced) = parse_flag(forced_for_run) else {
            return RC_ERROR;
        };
        let Some(cur_ver) =
            (unsafe { crate::read_bounded_utf16(current_version, MAX_VERSION_UNITS) })
        else {
            return RC_ERROR;
        };

        let prev_ver_owned = if has_prev {
            match unsafe { crate::read_bounded_utf16(previous_version, MAX_VERSION_UNITS) } {
                Some(v) => Some(v),
                None => return RC_ERROR,
            }
        } else {
            None
        };

        let previous = prev_ver_owned.as_deref().map(|pv| {
            let complete = if has_complete {
                Some(previous_last_complete_ticks)
            } else {
                None
            };
            (pv, previous_failures, previous_last_start_ticks, complete)
        });

        let eval = evaluate_transition(&cur_ver, previous, forced);
        // SAFETY: `out_eval` was verified non-null and points to caller-owned `CrashLoopEvaluation`.
        unsafe {
            *out_eval = eval;
        }
        RC_OK
    })
    .unwrap_or(RC_ERROR)
}

/// Reads the persisted crash-loop state from `HKCU\<subkey>`.
///
/// Return codes:
/// - `1`: valid state found and written to output pointers
/// - `0`: key or required values (`Version`, non-zero `LastStartUtc`) absent
/// - `-1`: error, invalid arguments, or version buffer too small
#[no_mangle]
pub extern "C" fn spanky_crash_loop_read_hkcu(
    subkey: *const u16,
    version_buf: *mut u16,
    version_cap_units: u32,
    out_version_len: *mut u32,
    out_failures: *mut i32,
    out_last_start_binary: *mut i64,
    out_last_complete_binary: *mut i64,
) -> i32 {
    catch_unwind(|| {
        if version_buf.is_null()
            || version_cap_units == 0
            || out_version_len.is_null()
            || out_failures.is_null()
            || out_last_start_binary.is_null()
            || out_last_complete_binary.is_null()
        {
            return RC_ERROR;
        }
        let Some(subkey_str) = (unsafe { crate::read_bounded_utf16(subkey, MAX_SUBKEY_UNITS) })
        else {
            return RC_ERROR;
        };
        if subkey_str.trim().is_empty() {
            return RC_ERROR;
        }

        match read_hkcu_state(&subkey_str) {
            Ok(None) => RC_ABSENT,
            Ok(Some(state)) => {
                if state.version_units.len() > version_cap_units as usize {
                    return RC_ERROR;
                }
                // SAFETY: All output pointers were verified non-null and `version_buf` fits `state.version_units.len()`.
                unsafe {
                    if !state.version_units.is_empty() {
                        std::ptr::copy_nonoverlapping(
                            state.version_units.as_ptr(),
                            version_buf,
                            state.version_units.len(),
                        );
                    }
                    *out_version_len = state.version_units.len() as u32;
                    *out_failures = state.consecutive_failures;
                    *out_last_start_binary = state.last_start_binary;
                    *out_last_complete_binary = state.last_complete_binary;
                }
                RC_PRESENT
            }
            Err(_) => RC_ERROR,
        }
    })
    .unwrap_or(RC_ERROR)
}

/// Writes the crash-loop state to `HKCU\<subkey>`.
///
/// Return codes:
/// - `0`: success
/// - `-1`: error or invalid arguments
#[no_mangle]
pub extern "C" fn spanky_crash_loop_write_hkcu(
    subkey: *const u16,
    version: *const u16,
    consecutive_failures: i32,
    last_start_binary: i64,
    last_complete_binary: i64,
) -> i32 {
    catch_unwind(|| {
        let Some(subkey_str) = (unsafe { crate::read_bounded_utf16(subkey, MAX_SUBKEY_UNITS) })
        else {
            return RC_ERROR;
        };
        let Some(version_str) = (unsafe { crate::read_bounded_utf16(version, MAX_VERSION_UNITS) })
        else {
            return RC_ERROR;
        };
        if subkey_str.trim().is_empty() || version_str.trim().is_empty() {
            return RC_ERROR;
        }

        match write_hkcu_state(
            &subkey_str,
            &version_str,
            consecutive_failures,
            last_start_binary,
            last_complete_binary,
        ) {
            Ok(()) => RC_OK,
            Err(_) => RC_ERROR,
        }
    })
    .unwrap_or(RC_ERROR)
}
