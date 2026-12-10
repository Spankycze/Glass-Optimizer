use super::*;

impl Drop for OwnedHkey {
    fn drop(&mut self) {
        if !self.0.is_invalid() && !self.0 .0.is_null() {
            // SAFETY: Key handle was returned by `RegOpenKeyExW` and is owned exclusively here.
            let _ = unsafe { RegCloseKey(self.0) };
        }
    }
}

pub(super) fn to_wide_nul(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(std::iter::once(0)).collect()
}

pub(super) fn map_hive(hive: i32) -> Option<HKEY> {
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

pub(super) fn parse_flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

pub(super) fn parse_tristate(value: i8) -> Option<Option<bool>> {
    match value {
        -1 => Some(None),
        0 => Some(Some(false)),
        1 => Some(Some(true)),
        _ => None,
    }
}

pub(super) fn open_readonly_64(hive: HKEY, subkey: &str) -> Result<Option<OwnedHkey>, WIN32_ERROR> {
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

pub(super) fn query_dword_from_hkey(key: HKEY, value_name: &str) -> Result<Option<i64>, WIN32_ERROR> {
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

pub(super) fn trim_trailing_nuls(units: &mut Vec<u16>) {
    while units.last() == Some(&0) {
        units.pop();
    }
}

pub(super) fn query_string_from_hkey(key: HKEY, value_name: &str) -> Result<Option<Vec<u16>>, WIN32_ERROR> {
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
