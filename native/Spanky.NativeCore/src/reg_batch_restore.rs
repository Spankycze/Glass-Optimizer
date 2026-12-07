//! Read-only batch registry value queries (`RegistryBatchScope`) and pure
//! missing-value restore planning (`RegistryBackupStore.RestoreOriginalKey`).

use std::ffi::c_void;
use std::panic::catch_unwind;

use windows::core::PCWSTR;
use windows::Win32::Foundation::{
    ERROR_FILE_NOT_FOUND, ERROR_MORE_DATA, ERROR_PATH_NOT_FOUND, ERROR_SUCCESS, WIN32_ERROR,
};
use windows::Win32::System::Registry::{
    RegCloseKey, RegOpenKeyExW, RegQueryValueExW, HKEY, HKEY_CLASSES_ROOT, HKEY_CURRENT_CONFIG,
    HKEY_CURRENT_USER, HKEY_LOCAL_MACHINE, HKEY_PERFORMANCE_DATA, HKEY_USERS, KEY_READ,
    KEY_WOW64_64KEY, REG_DWORD, REG_SZ, REG_VALUE_TYPE,
};

const MAX_SUBKEY_UNITS: usize = 32_767;
const MAX_VALUE_NAME_UNITS: usize = 16_383;
const INITIAL_STRING_UNITS: usize = 256;
const MAX_STRING_UNITS: usize = 1_048_576;

pub const RC_ERROR: i32 = -1;
pub const RC_ABSENT_OR_MISMATCH: i32 = 0;
pub const RC_PRESENT: i32 = 1;
pub const RC_BUFFER_TOO_SMALL: i32 = 2;

pub const ACTION_ALREADY_RESTORED: i32 = 0;
pub const ACTION_REMOVE_ONLY_VALUE: i32 = 1;
pub const ACTION_REMOVE_OWNED_LEAF: i32 = 2;
pub const ACTION_REFUSE: i32 = 3;

pub const MATCH_NULL: i32 = -1;
pub const MATCH_FALSE: i32 = 0;
pub const MATCH_TRUE: i32 = 1;
pub const MATCH_INVALID: i32 = -2;

struct OwnedHkey(HKEY);

impl Drop for OwnedHkey {
    fn drop(&mut self) {
        if !self.0.is_invalid() && !self.0 .0.is_null() {
            // SAFETY: Key handle was returned by `RegOpenKeyExW` and is owned exclusively here.
            let _ = unsafe { RegCloseKey(self.0) };
        }
    }
}

fn to_wide_nul(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(std::iter::once(0)).collect()
}

fn map_hive(hive: i32) -> Option<HKEY> {
    match hive {
        0 => Some(HKEY_CLASSES_ROOT),
        1 => Some(HKEY_CURRENT_USER),
        2 => Some(HKEY_LOCAL_MACHINE),
        3 => Some(HKEY_USERS),
        4 => Some(HKEY_PERFORMANCE_DATA),
        5 => Some(HKEY_CURRENT_CONFIG),
        _ => None,
    }
}

fn parse_flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

fn parse_tristate(value: i8) -> Option<Option<bool>> {
    match value {
        -1 => Some(None),
        0 => Some(Some(false)),
        1 => Some(Some(true)),
        _ => None,
    }
}

fn open_readonly_64(hive: HKEY, subkey: &str) -> Result<Option<OwnedHkey>, WIN32_ERROR> {
    let wide_subkey = to_wide_nul(subkey);
    let mut raw_key = HKEY::default();
    // SAFETY: `wide_subkey` is NUL-terminated UTF-16 and `raw_key` is a valid output pointer.
    let status = unsafe {
        RegOpenKeyExW(
            hive,
            PCWSTR(wide_subkey.as_ptr()),
            Some(0),
            KEY_READ | KEY_WOW64_64KEY,
            &mut raw_key,
        )
    };
    if status == ERROR_FILE_NOT_FOUND || status == ERROR_PATH_NOT_FOUND {
        return Ok(None);
    }
    if status != ERROR_SUCCESS {
        return Err(status);
    }
    Ok(Some(OwnedHkey(raw_key)))
}

fn query_dword_from_hkey(key: HKEY, value_name: &str) -> Result<Option<i64>, WIN32_ERROR> {
    let wide_name = to_wide_nul(value_name);
    let mut kind = REG_VALUE_TYPE(0);
    let mut buf = [0u8; 4];
    let mut len = buf.len() as u32;
    // SAFETY: `key` is a valid open registry key, `wide_name` is NUL-terminated UTF-16, and `buf` is writable.
    let status = unsafe {
        RegQueryValueExW(
            key,
            PCWSTR(wide_name.as_ptr()),
            None,
            Some(&mut kind),
            Some(buf.as_mut_ptr()),
            Some(&mut len),
        )
    };
    if status == ERROR_FILE_NOT_FOUND || status == ERROR_PATH_NOT_FOUND {
        return Ok(None);
    }
    if status == ERROR_MORE_DATA {
        // A value larger than 4 bytes cannot be a valid REG_DWORD.
        return Ok(None);
    }
    if status != ERROR_SUCCESS {
        return Err(status);
    }
    if kind != REG_DWORD || len != 4 {
        return Ok(None);
    }
    // Match .NET `RegistryKey.GetValue` behavior: REG_DWORD is returned as signed Int32 then widened to Int64.
    let signed = i32::from_le_bytes(buf);
    Ok(Some(i64::from(signed)))
}

fn trim_trailing_nuls(units: &mut Vec<u16>) {
    while units.last() == Some(&0) {
        units.pop();
    }
}

fn query_string_from_hkey(key: HKEY, value_name: &str) -> Result<Option<Vec<u16>>, WIN32_ERROR> {
    let wide_name = to_wide_nul(value_name);
    let mut wide_buf: Vec<u16> = vec![0u16; INITIAL_STRING_UNITS];

    for _ in 0..3 {
        let mut kind = REG_VALUE_TYPE(0);
        let mut byte_len = (wide_buf.len() * 2) as u32;
        // SAFETY: `wide_buf` is an aligned `Vec<u16>` whose backing storage of `wide_buf.len() * 2` bytes is writable.
        let status = unsafe {
            RegQueryValueExW(
                key,
                PCWSTR(wide_name.as_ptr()),
                None,
                Some(&mut kind),
                Some(wide_buf.as_mut_ptr().cast::<u8>()),
                Some(&mut byte_len),
            )
        };
        if status == ERROR_FILE_NOT_FOUND || status == ERROR_PATH_NOT_FOUND {
            return Ok(None);
        }
        if status == ERROR_MORE_DATA {
            if kind != REG_SZ {
                return Ok(None);
            }
            let needed_units = (byte_len as usize).div_ceil(2);
            if needed_units == 0 || needed_units > MAX_STRING_UNITS {
                return Err(ERROR_MORE_DATA);
            }
            wide_buf.resize(needed_units, 0);
            continue;
        }
        if status != ERROR_SUCCESS {
            return Err(status);
        }
        if kind != REG_SZ {
            return Ok(None);
        }
        let unit_count = ((byte_len as usize) / 2).min(wide_buf.len());
        wide_buf.truncate(unit_count);
        trim_trailing_nuls(&mut wide_buf);
        return Ok(Some(wide_buf));
    }

    Err(ERROR_MORE_DATA)
}

/// Pure restore planner matching `RegistryBackupStore.PlanMissingValueRestore` 1:1.
pub(crate) fn plan_missing_value_restore(
    original_key_existed: Option<bool>,
    current_key_existed: bool,
    target_value_existed: bool,
    current_value_count: i32,
    has_subkeys: bool,
    value_matches_expected: Option<bool>,
) -> i32 {
    if !current_key_existed {
        return if original_key_existed == Some(true) {
            ACTION_REFUSE
        } else {
            ACTION_ALREADY_RESTORED
        };
    }

    if current_value_count < 0 || (target_value_existed && current_value_count < 1) {
        return ACTION_REFUSE;
    }

    if target_value_existed && value_matches_expected == Some(false) {
        return ACTION_REFUSE;
    }

    if original_key_existed == Some(false) {
        return if target_value_existed
            && current_value_count == 1
            && !has_subkeys
            && value_matches_expected == Some(true)
        {
            ACTION_REMOVE_OWNED_LEAF
        } else {
            ACTION_REFUSE
        };
    }

    if target_value_existed {
        ACTION_REMOVE_ONLY_VALUE
    } else {
        ACTION_ALREADY_RESTORED
    }
}

/// Pure expected-DWORD matcher matching `RegistryBackupStore.MatchesExpectedAppliedDword` 1:1.
pub(crate) fn matches_expected_dword(
    reg_kind: i32,
    current_int: Option<i32>,
    expected: Option<i32>,
) -> Option<bool> {
    let expected_val = expected?;
    Some(reg_kind == REG_DWORD.0 as i32 && current_int == Some(expected_val))
}

/// Reads a `REG_DWORD` value from `hive\subkey` (64-bit view, read-only).
///
/// Return codes:
/// - `1`: value present and `REG_DWORD` (`*out_value` populated)
/// - `0`: key/value absent or non-DWORD kind
/// - `-1`: invalid arguments or OS error
#[no_mangle]
pub extern "C" fn spanky_reg_batch_read_dword(
    hive: i32,
    subkey: *const u16,
    value_name: *const u16,
    out_value: *mut i64,
) -> i32 {
    catch_unwind(|| {
        if out_value.is_null() {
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

        match query_dword_from_hkey(key.0, &name_str) {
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

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn plan_missing_key_refuses_when_original_existed_and_accepts_otherwise() {
        assert_eq!(
            plan_missing_value_restore(Some(true), false, false, 0, false, None),
            ACTION_REFUSE
        );
        assert_eq!(
            plan_missing_value_restore(Some(false), false, false, 0, false, None),
            ACTION_ALREADY_RESTORED
        );
        assert_eq!(
            plan_missing_value_restore(None, false, false, 0, false, None),
            ACTION_ALREADY_RESTORED
        );
    }

    #[test]
    fn plan_refuses_invalid_counts_and_external_dword_mismatch() {
        assert_eq!(
            plan_missing_value_restore(Some(true), true, true, -1, false, Some(true)),
            ACTION_REFUSE
        );
        assert_eq!(
            plan_missing_value_restore(Some(true), true, true, 0, false, Some(true)),
            ACTION_REFUSE
        );
        assert_eq!(
            plan_missing_value_restore(Some(true), true, true, 1, false, Some(false)),
            ACTION_REFUSE
        );
        assert_eq!(
            plan_missing_value_restore(Some(false), true, true, 1, false, Some(false)),
            ACTION_REFUSE
        );
    }

    #[test]
    fn plan_owned_leaf_removal_requires_exact_single_matching_value_and_no_subkeys() {
        assert_eq!(
            plan_missing_value_restore(Some(false), true, true, 1, false, Some(true)),
            ACTION_REMOVE_OWNED_LEAF
        );
        // Multiple values, subkeys, missing value, or unverified expected value must refuse.
        assert_eq!(
            plan_missing_value_restore(Some(false), true, true, 2, false, Some(true)),
            ACTION_REFUSE
        );
        assert_eq!(
            plan_missing_value_restore(Some(false), true, true, 1, true, Some(true)),
            ACTION_REFUSE
        );
        assert_eq!(
            plan_missing_value_restore(Some(false), true, false, 0, false, None),
            ACTION_REFUSE
        );
        assert_eq!(
            plan_missing_value_restore(Some(false), true, true, 1, false, None),
            ACTION_REFUSE
        );
    }

    #[test]
    fn plan_existing_or_unknown_original_key_removes_only_value_or_is_already_restored() {
        assert_eq!(
            plan_missing_value_restore(Some(true), true, true, 3, true, Some(true)),
            ACTION_REMOVE_ONLY_VALUE
        );
        assert_eq!(
            plan_missing_value_restore(None, true, true, 1, false, None),
            ACTION_REMOVE_ONLY_VALUE
        );
        assert_eq!(
            plan_missing_value_restore(Some(true), true, false, 2, false, None),
            ACTION_ALREADY_RESTORED
        );
        assert_eq!(
            plan_missing_value_restore(None, true, false, 0, false, None),
            ACTION_ALREADY_RESTORED
        );
    }

    #[test]
    fn matches_expected_dword_covers_all_cases() {
        assert_eq!(
            spanky_reg_batch_matches_expected_dword(4, 1, 1, 0, 0),
            MATCH_NULL
        );
        assert_eq!(
            spanky_reg_batch_matches_expected_dword(4, 1, 42, 1, 42),
            MATCH_TRUE
        );
        assert_eq!(
            spanky_reg_batch_matches_expected_dword(4, 1, 41, 1, 42),
            MATCH_FALSE
        );
        assert_eq!(
            spanky_reg_batch_matches_expected_dword(1, 1, 42, 1, 42),
            MATCH_FALSE
        );
        assert_eq!(
            spanky_reg_batch_matches_expected_dword(4, 0, 42, 1, 42),
            MATCH_FALSE
        );
        assert_eq!(
            spanky_reg_batch_matches_expected_dword(4, 2, 0, 1, 0),
            MATCH_INVALID
        );
    }

    #[test]
    fn ffi_rejects_invalid_arguments_and_reads_missing_key_as_absent() {
        let mut val = 0i64;
        let subkey = to_wide_nul(r"Software\SpankyhoOptimizer_NonExistent_UnitTest_Key_99999");
        let name = to_wide_nul("MissingValue");
        assert_eq!(
            spanky_reg_batch_read_dword(1, subkey.as_ptr(), name.as_ptr(), &mut val),
            RC_ABSENT_OR_MISMATCH
        );
        assert_eq!(
            spanky_reg_batch_read_dword(99, subkey.as_ptr(), name.as_ptr(), &mut val),
            RC_ERROR
        );
        assert_eq!(
            spanky_reg_batch_read_dword(1, std::ptr::null(), name.as_ptr(), &mut val),
            RC_ERROR
        );
        assert_eq!(
            spanky_reg_batch_read_dword_handle(0, name.as_ptr(), &mut val),
            RC_ERROR
        );

        let mut buf = [0u16; 16];
        let mut out_len = 0u32;
        assert_eq!(
            spanky_reg_batch_read_string(
                1,
                subkey.as_ptr(),
                name.as_ptr(),
                buf.as_mut_ptr(),
                buf.len() as u32,
                &mut out_len
            ),
            RC_ABSENT_OR_MISMATCH
        );
        assert_eq!(
            spanky_reg_batch_plan_missing_value_restore(2, 1, 1, 1, 0, 1),
            RC_ERROR
        );
    }

    #[test]
    fn trim_trailing_nuls_strips_terminators_only() {
        let mut units = vec![b'A' as u16, 0, b'B' as u16, 0, 0];
        trim_trailing_nuls(&mut units);
        assert_eq!(units, vec![b'A' as u16, 0, b'B' as u16]);
    }
}
