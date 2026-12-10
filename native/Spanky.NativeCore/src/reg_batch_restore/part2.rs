use super::*;
use super::part1::*;

/// Reads a `REG_DWORD` value from an already-open caller-owned `HKEY`.
///
/// Return codes:
/// - `1`: value present and `REG_DWORD` (`*out_value` populated)
/// - `0`: value absent or non-DWORD kind
/// - `-1`: invalid arguments or OS error
#[no_mangle]
pub extern "C" fn spanky_reg_batch_read_dword_handle(
    hkey: isize,
    value_name: *const u16,
    out_value: *mut i64,
) -> i32 {
    catch_unwind(|| {
        if hkey == 0 || out_value.is_null() {
            return RC_ERROR;
        }
        let key = HKEY(hkey as *mut c_void);
        if key.is_invalid() {
            return RC_ERROR;
        }
        let Some(name_str) =
            (unsafe { crate::bounded_utf16_or_empty(value_name, MAX_VALUE_NAME_UNITS) })
        else {
            return RC_ERROR;
        };

        match query_dword_from_hkey(key, &name_str) {
            Ok(Some(val)) => {
                // SAFETY: `out_value` was verified non-null.
                unsafe {
                    *out_value = val;
                }
                RC_PRESENT
            }
            Ok(None) => RC_ABSENT_OR_MISMATCH,
            Err(_) => RC_ERROR,
        }
    })
    .unwrap_or(RC_ERROR)
}

/// Reads a `REG_SZ` value from `hive\subkey` (64-bit view, read-only, no env expansion).
///
/// Return codes:
/// - `1`: value present and `REG_SZ` (UTF-16 units copied to `out_buf`, length in `*out_len`)
/// - `2`: value present and `REG_SZ`, but `cap_units` too small (required units written to `*out_len`)
/// - `0`: key/value absent or non-`REG_SZ` kind
/// - `-1`: invalid arguments or OS error
#[no_mangle]
pub extern "C" fn spanky_reg_batch_read_string(
    hive: i32,
    subkey: *const u16,
    value_name: *const u16,
    out_buf: *mut u16,
    cap_units: u32,
    out_len: *mut u32,
) -> i32 {
    catch_unwind(|| {
        if out_len.is_null() || (cap_units > 0 && out_buf.is_null()) {
            return RC_ERROR;
        }
        let Some(root) = map_hive(hive) else {
            return RC_ERROR;
        };
        let Some(subkey_str) = (unsafe { crate::read_bounded_utf16(subkey, MAX_SUBKEY_UNITS) })
        else {
            return RC_ERROR;
        };
        let Some(name_str) =
            (unsafe { crate::bounded_utf16_or_empty(value_name, MAX_VALUE_NAME_UNITS) })
        else {
            return RC_ERROR;
        };

        let key = match open_readonly_64(root, &subkey_str) {
            Ok(Some(k)) => k,
            Ok(None) => return RC_ABSENT_OR_MISMATCH,
            Err(_) => return RC_ERROR,
        };

        match query_string_from_hkey(key.0, &name_str) {
            Ok(None) => RC_ABSENT_OR_MISMATCH,
            Ok(Some(units)) => {
                let Ok(len_u32) = u32::try_from(units.len()) else {
                    return RC_ERROR;
                };
                // SAFETY: `out_len` was verified non-null.
                unsafe {
                    *out_len = len_u32;
                }
                if units.len() > cap_units as usize {
                    return RC_BUFFER_TOO_SMALL;
                }
                if !units.is_empty() {
                    // SAFETY: `out_buf` is non-null (since `cap_units >= units.len() > 0`) and has room.
                    unsafe {
                        std::ptr::copy_nonoverlapping(units.as_ptr(), out_buf, units.len());
                    }
                }
                RC_PRESENT
            }
            Err(_) => RC_ERROR,
        }
    })
    .unwrap_or(RC_ERROR)
}

/// Evaluates `RegistryBackupStore.PlanMissingValueRestore`.
///
/// Tri-state parameters (`original_key_existed`, `value_matches_expected`):
/// `-1` = null/unknown, `0` = false, `1` = true.
///
/// Return codes:
/// - `0`: `AlreadyRestored`
/// - `1`: `RemoveOnlyValue`
/// - `2`: `RemoveOwnedLeaf`
/// - `3`: `Refuse`
/// - `-1`: invalid arguments
#[no_mangle]
pub extern "C" fn spanky_reg_batch_plan_missing_value_restore(
    original_key_existed: i8,
    current_key_existed: u8,
    target_value_existed: u8,
    current_value_count: i32,
    has_subkeys: u8,
    value_matches_expected: i8,
) -> i32 {
    catch_unwind(|| {
        let Some(orig_key) = parse_tristate(original_key_existed) else {
            return RC_ERROR;
        };
        let Some(cur_key) = parse_flag(current_key_existed) else {
            return RC_ERROR;
        };
        let Some(target_val) = parse_flag(target_value_existed) else {
            return RC_ERROR;
        };
        let Some(subkeys) = parse_flag(has_subkeys) else {
            return RC_ERROR;
        };
        let Some(matches_exp) = parse_tristate(value_matches_expected) else {
            return RC_ERROR;
        };

        plan_missing_value_restore(
            orig_key,
            cur_key,
            target_val,
            current_value_count,
            subkeys,
            matches_exp,
        )
    })
    .unwrap_or(RC_ERROR)
}

/// Evaluates `RegistryBackupStore.MatchesExpectedAppliedDword`.
///
/// Return codes:
/// - `-1`: null (no expected DWORD)
/// - `0`: false
/// - `1`: true
/// - `-2`: invalid arguments
#[no_mangle]
pub extern "C" fn spanky_reg_batch_matches_expected_dword(
    reg_kind: i32,
    has_current_int: u8,
    current_int: i32,
    has_expected: u8,
    expected: i32,
) -> i32 {
    catch_unwind(|| {
        let Some(has_cur) = parse_flag(has_current_int) else {
            return MATCH_INVALID;
        };
        let Some(has_exp) = parse_flag(has_expected) else {
            return MATCH_INVALID;
        };

        let cur = if has_cur { Some(current_int) } else { None };
        let exp = if has_exp { Some(expected) } else { None };
        match matches_expected_dword(reg_kind, cur, exp) {
            None => MATCH_NULL,
            Some(false) => MATCH_FALSE,
            Some(true) => MATCH_TRUE,
        }
    })
    .unwrap_or(MATCH_INVALID)
}
