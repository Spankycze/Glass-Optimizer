use super::*;

impl Drop for OwnedHkey {
    fn drop(&mut self) {
        if !self.0.is_invalid() && !self.0 .0.is_null() {
            // SAFETY: Key handle was returned by `RegOpenKeyExW` or `RegCreateKeyExW`.
            let _ = unsafe { RegCloseKey(self.0) };
        }
    }
}

pub(super) fn to_wide_nul(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(std::iter::once(0)).collect()
}

pub(super) fn parse_flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

/// Evaluates the next crash-loop state with exact C# `CrashLoopGuardService.BeginStartup` semantics.
///
/// - Version comparison is case-insensitive (`OrdinalIgnoreCase` equivalent).
/// - If previous state exists and version matches:
///   - `previous_incomplete = !has_last_complete || last_complete_ticks < last_start_ticks`
///   - `consecutive_failures = if previous_incomplete { previous_failures.saturating_add(1) } else { 0 }`
/// - Otherwise `consecutive_failures = 0`.
/// - `safe_mode = forced_for_run || consecutive_failures >= 3`.
pub(crate) fn evaluate_transition(
    current_version: &str,
    previous: Option<(&str, i32, i64, Option<i64>)>,
    forced_for_run: bool,
) -> CrashLoopEvaluation {
    let mut failures = 0i32;
    let mut previous_incomplete = false;
    let mut version_matched = false;

    if let Some((prev_ver, prev_failures, prev_start_ticks, prev_complete_ticks)) = previous {
        if versions_equal_ignore_case(prev_ver, current_version) {
            version_matched = true;
            previous_incomplete = match prev_complete_ticks {
                None => true,
                Some(complete_ticks) => complete_ticks < prev_start_ticks,
            };
            failures = if previous_incomplete {
                prev_failures.saturating_add(1)
            } else {
                0
            };
        }
    }

    let safe_mode = forced_for_run || failures >= SAFE_MODE_FAILURE_THRESHOLD;

    CrashLoopEvaluation {
        consecutive_failures: failures,
        safe_mode: u8::from(safe_mode),
        previous_incomplete: u8::from(previous_incomplete),
        version_matched: u8::from(version_matched),
        _reserved: 0,
    }
}

pub(super) fn versions_equal_ignore_case(left: &str, right: &str) -> bool {
    if left.is_ascii() && right.is_ascii() {
        left.eq_ignore_ascii_case(right)
    } else {
        left.to_lowercase() == right.to_lowercase()
    }
}

pub(super) fn decode_reg_sz_utf16(bytes: &[u8]) -> Vec<u16> {
    let pairs = bytes.as_chunks::<2>().0;
    let mut units: Vec<u16> = pairs
        .iter()
        .map(|pair| u16::from_le_bytes([pair[0], pair[1]]))
        .collect();
    while units.last() == Some(&0) {
        units.pop();
    }
    units
}

pub(super) fn decode_reg_dword(kind: REG_VALUE_TYPE, bytes: &[u8]) -> Option<i32> {
    match kind {
        REG_DWORD if bytes.len() >= 4 => {
            Some(i32::from_le_bytes([bytes[0], bytes[1], bytes[2], bytes[3]]))
        }
        REG_QWORD if bytes.len() >= 8 => {
            let raw = i64::from_le_bytes([
                bytes[0], bytes[1], bytes[2], bytes[3], bytes[4], bytes[5], bytes[6], bytes[7],
            ]);
            i32::try_from(raw).ok()
        }
        _ => None,
    }
}

pub(super) fn decode_reg_qword(kind: REG_VALUE_TYPE, bytes: &[u8]) -> Option<i64> {
    match kind {
        REG_QWORD if bytes.len() >= 8 => Some(i64::from_le_bytes([
            bytes[0], bytes[1], bytes[2], bytes[3], bytes[4], bytes[5], bytes[6], bytes[7],
        ])),
        REG_DWORD if bytes.len() >= 4 => Some(i64::from(i32::from_le_bytes([
            bytes[0], bytes[1], bytes[2], bytes[3],
        ]))),
        _ => None,
    }
}

pub(super) fn query_value_raw(
    key: HKEY,
    name_wide: &[u16],
    buf: &mut [u8],
) -> Result<Option<(REG_VALUE_TYPE, usize)>, WIN32_ERROR> {
    let mut kind = REG_VALUE_TYPE(0);
    let mut len = buf.len() as u32;
    // SAFETY: `key` is an open registry key, `name_wide` is NUL-terminated UTF-16, and `buf` is writable.
    let status = unsafe {
        RegQueryValueExW(
            key,
            PCWSTR(name_wide.as_ptr()),
            None,
            Some(&mut kind),
            Some(buf.as_mut_ptr()),
            Some(&mut len),
        )
    };
    if status == ERROR_FILE_NOT_FOUND || status == ERROR_PATH_NOT_FOUND {
        return Ok(None);
    }
    if status != ERROR_SUCCESS {
        return Err(status);
    }
    Ok(Some((kind, (len as usize).min(buf.len()))))
}

pub(super) fn read_hkcu_state(subkey: &str) -> Result<Option<PersistedRegistryState>, WIN32_ERROR> {
    let wide_subkey = to_wide_nul(subkey);
    let mut raw_key = HKEY::default();
    // SAFETY: `wide_subkey` is NUL-terminated UTF-16 and `raw_key` is a valid output pointer.
    let status = unsafe {
        RegOpenKeyExW(
            HKEY_CURRENT_USER,
            PCWSTR(wide_subkey.as_ptr()),
            Some(0),
            KEY_READ,
            &mut raw_key,
        )
    };
    if status == ERROR_FILE_NOT_FOUND || status == ERROR_PATH_NOT_FOUND {
        return Ok(None);
    }
    if status != ERROR_SUCCESS {
        return Err(status);
    }
    let key = OwnedHkey(raw_key);

    let mut version_buf = [0u8; MAX_VERSION_UNITS * 2];
    let version_name = to_wide_nul("Version");
    let Some((version_kind, version_bytes)) =
        query_value_raw(key.0, &version_name, &mut version_buf)?
    else {
        return Ok(None);
    };
    if version_kind != REG_SZ {
        return Err(ERROR_FILE_NOT_FOUND);
    }
    let version_units = decode_reg_sz_utf16(&version_buf[..version_bytes]);
    let version_text = String::from_utf16_lossy(&version_units);
    if version_text.trim().is_empty() {
        return Ok(None);
    }

    let mut num_buf = [0u8; 16];
    let failures_name = to_wide_nul("ConsecutiveFailures");
    let consecutive_failures = match query_value_raw(key.0, &failures_name, &mut num_buf)? {
        None => 0,
        Some((kind, len)) => match decode_reg_dword(kind, &num_buf[..len]) {
            Some(v) => v,
            None => return Err(ERROR_FILE_NOT_FOUND),
        },
    };

    let start_name = to_wide_nul("LastStartUtc");
    let last_start_binary = match query_value_raw(key.0, &start_name, &mut num_buf)? {
        None => 0,
        Some((kind, len)) => match decode_reg_qword(kind, &num_buf[..len]) {
            Some(v) => v,
            None => return Err(ERROR_FILE_NOT_FOUND),
        },
    };
    if last_start_binary == 0 {
        return Ok(None);
    }

    let complete_name = to_wide_nul("LastCompleteUtc");
    let last_complete_binary = match query_value_raw(key.0, &complete_name, &mut num_buf)? {
        None => 0,
        Some((kind, len)) => match decode_reg_qword(kind, &num_buf[..len]) {
            Some(v) => v,
            None => return Err(ERROR_FILE_NOT_FOUND),
        },
    };

    Ok(Some(PersistedRegistryState {
        version_units,
        consecutive_failures,
        last_start_binary,
        last_complete_binary,
    }))
}
