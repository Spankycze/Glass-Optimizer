//! Startup crash-loop failure counter state machine and HKCU mirror
//! for `CrashLoopGuardService`.

use std::panic::catch_unwind;

use windows::core::PCWSTR;
use windows::Win32::Foundation::{
    ERROR_FILE_NOT_FOUND, ERROR_PATH_NOT_FOUND, ERROR_SUCCESS, WIN32_ERROR,
};
use windows::Win32::System::Registry::{
    RegCloseKey, RegCreateKeyExW, RegOpenKeyExW, RegQueryValueExW, RegSetValueExW, HKEY,
    HKEY_CURRENT_USER, KEY_READ, KEY_SET_VALUE, REG_DWORD, REG_OPTION_NON_VOLATILE, REG_QWORD,
    REG_SZ, REG_VALUE_TYPE,
};

const MAX_SUBKEY_UNITS: usize = 512;
const MAX_VERSION_UNITS: usize = 256;
const SAFE_MODE_FAILURE_THRESHOLD: i32 = 3;

pub const RC_ERROR: i32 = -1;
pub const RC_ABSENT: i32 = 0;
pub const RC_PRESENT: i32 = 1;
pub const RC_OK: i32 = 0;

/// Result of evaluating a startup transition against the previous persisted state.
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct CrashLoopEvaluation {
    pub consecutive_failures: i32,
    pub safe_mode: u8,
    pub previous_incomplete: u8,
    pub version_matched: u8,
    pub _reserved: u8,
}

struct OwnedHkey(HKEY);

impl Drop for OwnedHkey {
    fn drop(&mut self) {
        if !self.0.is_invalid() && !self.0 .0.is_null() {
            // SAFETY: Key handle was returned by `RegOpenKeyExW` or `RegCreateKeyExW`.
            let _ = unsafe { RegCloseKey(self.0) };
        }
    }
}

fn to_wide_nul(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(std::iter::once(0)).collect()
}

fn parse_flag(value: u8) -> Option<bool> {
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

fn versions_equal_ignore_case(left: &str, right: &str) -> bool {
    if left.is_ascii() && right.is_ascii() {
        left.eq_ignore_ascii_case(right)
    } else {
        left.to_lowercase() == right.to_lowercase()
    }
}

fn decode_reg_sz_utf16(bytes: &[u8]) -> Vec<u16> {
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

fn decode_reg_dword(kind: REG_VALUE_TYPE, bytes: &[u8]) -> Option<i32> {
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

fn decode_reg_qword(kind: REG_VALUE_TYPE, bytes: &[u8]) -> Option<i64> {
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

fn query_value_raw(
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

struct PersistedRegistryState {
    version_units: Vec<u16>,
    consecutive_failures: i32,
    last_start_binary: i64,
    last_complete_binary: i64,
}

fn read_hkcu_state(subkey: &str) -> Result<Option<PersistedRegistryState>, WIN32_ERROR> {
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

fn write_hkcu_state(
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

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn first_run_starts_clean_unless_forced() {
        let eval = evaluate_transition("13.95.0", None, false);
        assert_eq!(eval.consecutive_failures, 0);
        assert_eq!(eval.safe_mode, 0);
        assert_eq!(eval.previous_incomplete, 0);
        assert_eq!(eval.version_matched, 0);

        let forced = evaluate_transition("13.95.0", None, true);
        assert_eq!(forced.consecutive_failures, 0);
        assert_eq!(forced.safe_mode, 1);
    }

    #[test]
    fn incomplete_same_version_escalates_and_triggers_safe_mode_at_three() {
        let e1 = evaluate_transition("13.95.0", Some(("13.95.0", 0, 1000, None)), false);
        assert_eq!(e1.consecutive_failures, 1);
        assert_eq!(e1.safe_mode, 0);
        assert_eq!(e1.previous_incomplete, 1);
        assert_eq!(e1.version_matched, 1);

        let e2 = evaluate_transition("13.95.0", Some(("13.95.0", 1, 2000, Some(1500))), false);
        assert_eq!(e2.consecutive_failures, 2);
        assert_eq!(e2.safe_mode, 0);
        assert_eq!(e2.previous_incomplete, 1);

        let e3 = evaluate_transition("13.95.0", Some(("13.95.0", 2, 3000, Some(1500))), false);
        assert_eq!(e3.consecutive_failures, 3);
        assert_eq!(e3.safe_mode, 1);
        assert_eq!(e3.previous_incomplete, 1);
    }

    #[test]
    fn completed_run_and_equal_timestamps_reset_failures() {
        let exact_equal =
            evaluate_transition("13.95.0", Some(("13.95.0", 2, 5000, Some(5000))), false);
        assert_eq!(exact_equal.consecutive_failures, 0);
        assert_eq!(exact_equal.safe_mode, 0);
        assert_eq!(exact_equal.previous_incomplete, 0);
        assert_eq!(exact_equal.version_matched, 1);

        let later = evaluate_transition("13.95.0", Some(("13.95.0", 4, 5000, Some(5001))), false);
        assert_eq!(later.consecutive_failures, 0);
        assert_eq!(later.safe_mode, 0);
    }

    #[test]
    fn version_comparison_is_case_insensitive_and_version_change_resets() {
        let same_case_folded =
            evaluate_transition("13.95.0-BETA", Some(("13.95.0-beta", 2, 1000, None)), false);
        assert_eq!(same_case_folded.consecutive_failures, 3);
        assert_eq!(same_case_folded.safe_mode, 1);
        assert_eq!(same_case_folded.version_matched, 1);

        let upgraded = evaluate_transition("13.96.0", Some(("13.95.0", 5, 1000, None)), false);
        assert_eq!(upgraded.consecutive_failures, 0);
        assert_eq!(upgraded.safe_mode, 0);
        assert_eq!(upgraded.version_matched, 0);
    }

    #[test]
    fn registry_value_decoders_handle_unaligned_bytes_safely() {
        let wide_hello = to_wide_nul("13.95.0");
        let mut raw = Vec::new();
        for u in &wide_hello {
            raw.extend_from_slice(&u.to_le_bytes());
        }
        assert_eq!(
            String::from_utf16_lossy(&decode_reg_sz_utf16(&raw)),
            "13.95.0"
        );
        // Odd trailing byte is ignored cleanly without panic.
        raw.push(0xAA);
        assert_eq!(
            String::from_utf16_lossy(&decode_reg_sz_utf16(&raw)),
            "13.95.0"
        );

        let dword_bytes = 2i32.to_le_bytes();
        assert_eq!(decode_reg_dword(REG_DWORD, &dword_bytes), Some(2));
        assert_eq!(decode_reg_dword(REG_DWORD, &[1, 2]), None);

        let binary_utc: i64 = 0x48DC_1234_5678_9ABC_u64 as i64;
        let qword_bytes = binary_utc.to_le_bytes();
        assert_eq!(decode_reg_qword(REG_QWORD, &qword_bytes), Some(binary_utc));
        assert_eq!(decode_reg_qword(REG_QWORD, &[0; 4]), None);
    }

    #[test]
    fn ffi_evaluate_roundtrip_and_invalid_argument_rejection() {
        let cur = to_wide_nul("13.95.0");
        let prev = to_wide_nul("13.95.0");
        let mut out = CrashLoopEvaluation::default();

        let rc = spanky_crash_loop_evaluate(
            cur.as_ptr(),
            1,
            prev.as_ptr(),
            2,
            10_000,
            1,
            9_000,
            0,
            &mut out,
        );
        assert_eq!(rc, RC_OK);
        assert_eq!(out.consecutive_failures, 3);
        assert_eq!(out.safe_mode, 1);
        assert_eq!(out.previous_incomplete, 1);
        assert_eq!(out.version_matched, 1);

        // Null output pointer or invalid boolean flag must return RC_ERROR.
        assert_eq!(
            spanky_crash_loop_evaluate(
                cur.as_ptr(),
                0,
                std::ptr::null(),
                0,
                0,
                0,
                0,
                0,
                std::ptr::null_mut()
            ),
            RC_ERROR
        );
        assert_eq!(
            spanky_crash_loop_evaluate(cur.as_ptr(), 2, std::ptr::null(), 0, 0, 0, 0, 0, &mut out),
            RC_ERROR
        );
        assert_eq!(
            spanky_crash_loop_write_hkcu(std::ptr::null(), cur.as_ptr(), 0, 1, 0),
            RC_ERROR
        );
    }
}
