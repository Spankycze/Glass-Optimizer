//! Read-only Windows security hardening Registry health probe
//! for `AiSecurityHardeningService`.
//!
//! Opens each of the 6 distinct HKLM/HKCU policy keys once (RAII `OwnedHkey`,
//! `KEY_READ | KEY_WOW64_64KEY`), reads all 11 hardening targets in a single
//! FFI round-trip, and coerces values identically to `RustNativeCore.TryCoerceDword`.

use std::panic::catch_unwind;

use windows::core::PCWSTR;
use windows::Win32::Foundation::{
    ERROR_FILE_NOT_FOUND, ERROR_MORE_DATA, ERROR_PATH_NOT_FOUND, ERROR_SUCCESS, WIN32_ERROR,
};
use windows::Win32::System::Registry::{
    RegCloseKey, RegOpenKeyExW, RegQueryValueExW, HKEY, HKEY_CURRENT_USER, HKEY_LOCAL_MACHINE,
    KEY_READ, KEY_WOW64_64KEY, REG_DWORD, REG_EXPAND_SZ, REG_QWORD, REG_SZ, REG_VALUE_TYPE,
};

pub const TARGET_COUNT: usize = 11;
pub const NON_NUMERIC_VALUE: i32 = i32::MIN;
pub const RC_OK: i32 = 0;
pub const RC_ERROR: i32 = -1;

/// Batched read-only security hardening snapshot across all 11 targets.
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct SecurityHealthSnapshot {
    pub total: i32,
    pub compliant: i32,
    pub present_mask: u32,
    pub compliant_mask: u32,
    pub values: [i32; TARGET_COUNT],
}

#[derive(Clone, Copy)]
struct SecurityTargetSpec {
    hive_is_hkcu: bool,
    subkey: &'static str,
    value_name: &'static str,
    expected: i32,
}

const TARGETS: [SecurityTargetSpec; TARGET_COUNT] = [
    SecurityTargetSpec {
        hive_is_hkcu: false,
        subkey: r"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System",
        value_name: "EnableLUA",
        expected: 1,
    },
    SecurityTargetSpec {
        hive_is_hkcu: false,
        subkey: r"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System",
        value_name: "PromptOnSecureDesktop",
        expected: 1,
    },
    SecurityTargetSpec {
        hive_is_hkcu: false,
        subkey: r"SYSTEM\CurrentControlSet\Control\SecurityProviders\WDigest",
        value_name: "UseLogonCredential",
        expected: 0,
    },
    SecurityTargetSpec {
        hive_is_hkcu: false,
        subkey: r"SOFTWARE\Policies\Microsoft\Windows\Installer",
        value_name: "AlwaysInstallElevated",
        expected: 0,
    },
    SecurityTargetSpec {
        hive_is_hkcu: false,
        subkey: r"SYSTEM\CurrentControlSet\Control\Lsa",
        value_name: "RestrictAnonymousSAM",
        expected: 1,
    },
    SecurityTargetSpec {
        hive_is_hkcu: false,
        subkey: r"SYSTEM\CurrentControlSet\Control\Lsa",
        value_name: "RestrictAnonymous",
        expected: 1,
    },
    SecurityTargetSpec {
        hive_is_hkcu: false,
        subkey: r"SYSTEM\CurrentControlSet\Control\Lsa",
        value_name: "NoLMHash",
        expected: 1,
    },
    SecurityTargetSpec {
        hive_is_hkcu: false,
        subkey: r"SYSTEM\CurrentControlSet\Control\Lsa",
        value_name: "LimitBlankPasswordUse",
        expected: 1,
    },
    SecurityTargetSpec {
        hive_is_hkcu: false,
        subkey: r"SYSTEM\CurrentControlSet\Control\Lsa",
        value_name: "EveryoneIncludesAnonymous",
        expected: 0,
    },
    SecurityTargetSpec {
        hive_is_hkcu: false,
        subkey: r"SYSTEM\CurrentControlSet\Control\Session Manager",
        value_name: "SafeDllSearchMode",
        expected: 1,
    },
    SecurityTargetSpec {
        hive_is_hkcu: true,
        subkey: r"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer",
        value_name: "NoDriveTypeAutoRun",
        expected: 255,
    },
];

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

fn open_readonly_64(hive_is_hkcu: bool, subkey: &str) -> Result<Option<OwnedHkey>, WIN32_ERROR> {
    let root = if hive_is_hkcu {
        HKEY_CURRENT_USER
    } else {
        HKEY_LOCAL_MACHINE
    };
    let wide_subkey = to_wide_nul(subkey);
    let mut raw_key = HKEY::default();
    // SAFETY: `wide_subkey` is NUL-terminated UTF-16 and `raw_key` is a valid output pointer.
    let status = unsafe {
        RegOpenKeyExW(
            root,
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

/// Coerces raw Registry value bytes into a DWORD `i32`, returning `NON_NUMERIC_VALUE`
/// for non-numeric or out-of-range kinds (exact `RustNativeCore.TryCoerceDword` parity).
pub(crate) fn coerce_registry_dword(kind: REG_VALUE_TYPE, bytes: &[u8]) -> i32 {
    match kind {
        REG_DWORD if bytes.len() >= 4 => {
            i32::from_le_bytes([bytes[0], bytes[1], bytes[2], bytes[3]])
        }
        REG_QWORD if bytes.len() >= 8 => {
            let wide = i64::from_le_bytes([
                bytes[0], bytes[1], bytes[2], bytes[3], bytes[4], bytes[5], bytes[6], bytes[7],
            ]);
            i32::try_from(wide).unwrap_or(NON_NUMERIC_VALUE)
        }
        REG_SZ | REG_EXPAND_SZ => {
            let mut units: Vec<u16> = bytes
                .as_chunks::<2>()
                .0
                .iter()
                .map(|pair| u16::from_le_bytes([pair[0], pair[1]]))
                .collect();
            while units.last() == Some(&0) {
                units.pop();
            }
            let text = String::from_utf16_lossy(&units);
            let trimmed = text.trim();
            if let Ok(signed) = trimmed.parse::<i32>() {
                signed
            } else if let Ok(unsigned) = trimmed.parse::<u32>() {
                unsigned as i32
            } else {
                NON_NUMERIC_VALUE
            }
        }
        _ => NON_NUMERIC_VALUE,
    }
}

fn query_target_from_hkey(key: HKEY, value_name: &str) -> Result<Option<i32>, WIN32_ERROR> {
    let wide_name = to_wide_nul(value_name);
    let mut buf = [0u8; 128];
    let mut kind = REG_VALUE_TYPE(0);
    let mut len = buf.len() as u32;
    // SAFETY: `key` is an open registry key, `wide_name` is NUL-terminated UTF-16, and `buf` is writable.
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
        // Any value > 128 bytes is not a valid DWORD policy value; report present + non-numeric.
        return Ok(Some(NON_NUMERIC_VALUE));
    }
    if status != ERROR_SUCCESS {
        return Err(status);
    }
    let usable = (len as usize).min(buf.len());
    Ok(Some(coerce_registry_dword(kind, &buf[..usable])))
}

pub(crate) fn probe_all_security_targets() -> SecurityHealthSnapshot {
    let mut snapshot = SecurityHealthSnapshot {
        total: TARGET_COUNT as i32,
        ..SecurityHealthSnapshot::default()
    };

    // Group targets by distinct (hive, subkey) so each of the 6 keys is opened at most once.
    const GROUPS: &[(bool, &str, &[usize])] = &[
        (
            false,
            r"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System",
            &[0, 1],
        ),
        (
            false,
            r"SYSTEM\CurrentControlSet\Control\SecurityProviders\WDigest",
            &[2],
        ),
        (
            false,
            r"SOFTWARE\Policies\Microsoft\Windows\Installer",
            &[3],
        ),
        (
            false,
            r"SYSTEM\CurrentControlSet\Control\Lsa",
            &[4, 5, 6, 7, 8],
        ),
        (
            false,
            r"SYSTEM\CurrentControlSet\Control\Session Manager",
            &[9],
        ),
        (
            true,
            r"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer",
            &[10],
        ),
    ];

    for &(hive_is_hkcu, subkey, indices) in GROUPS {
        let Ok(Some(key)) = open_readonly_64(hive_is_hkcu, subkey) else {
            continue;
        };
        for &idx in indices {
            let spec = TARGETS[idx];
            if let Ok(Some(val)) = query_target_from_hkey(key.0, spec.value_name) {
                snapshot.present_mask |= 1u32 << idx;
                snapshot.values[idx] = val;
                if val == spec.expected {
                    snapshot.compliant_mask |= 1u32 << idx;
                    snapshot.compliant += 1;
                }
            }
        }
    }

    snapshot
}

/// Probes all 11 security hardening Registry targets in one native call.
///
/// Return codes:
/// - `0`: success (`out_snapshot` populated)
/// - `-1`: null output pointer or internal error
#[no_mangle]
pub extern "C" fn spanky_ai_security_probe_health(
    out_snapshot: *mut SecurityHealthSnapshot,
) -> i32 {
    catch_unwind(|| {
        if out_snapshot.is_null() {
            return RC_ERROR;
        }
        let snapshot = probe_all_security_targets();
        // SAFETY: `out_snapshot` was verified non-null and points to caller-owned `SecurityHealthSnapshot`.
        unsafe {
            *out_snapshot = snapshot;
        }
        RC_OK
    })
    .unwrap_or(RC_ERROR)
}

/// Reads a single security hardening Registry target by index (`0..11`).
///
/// Return codes:
/// - `0`: success (`*out_exists` set to `0` or `1`, `*out_value` set to coerced DWORD or `0` when absent)
/// - `-1`: invalid target index, null pointer, or OS error
#[no_mangle]
pub extern "C" fn spanky_ai_security_read_target(
    target_index: i32,
    out_exists: *mut u8,
    out_value: *mut i32,
) -> i32 {
    catch_unwind(|| {
        if out_exists.is_null() || out_value.is_null() {
            return RC_ERROR;
        }
        let Ok(idx) = usize::try_from(target_index) else {
            return RC_ERROR;
        };
        let Some(spec) = TARGETS.get(idx) else {
            return RC_ERROR;
        };

        let key = match open_readonly_64(spec.hive_is_hkcu, spec.subkey) {
            Ok(Some(k)) => k,
            Ok(None) => {
                // SAFETY: Output pointers verified non-null.
                unsafe {
                    *out_exists = 0;
                    *out_value = 0;
                }
                return RC_OK;
            }
            Err(_) => return RC_ERROR,
        };

        match query_target_from_hkey(key.0, spec.value_name) {
            Ok(Some(val)) => {
                // SAFETY: Output pointers verified non-null.
                unsafe {
                    *out_exists = 1;
                    *out_value = val;
                }
                RC_OK
            }
            Ok(None) => {
                // SAFETY: Output pointers verified non-null.
                unsafe {
                    *out_exists = 0;
                    *out_value = 0;
                }
                RC_OK
            }
            Err(_) => RC_ERROR,
        }
    })
    .unwrap_or(RC_ERROR)
}

#[cfg(test)]
mod tests {
    use super::*;
    use windows::Win32::System::Registry::REG_BINARY;

    #[test]
    fn coerce_registry_dword_matches_managed_rules() {
        assert_eq!(coerce_registry_dword(REG_DWORD, &1i32.to_le_bytes()), 1);
        assert_eq!(coerce_registry_dword(REG_DWORD, &255i32.to_le_bytes()), 255);
        assert_eq!(coerce_registry_dword(REG_DWORD, &[1, 2]), NON_NUMERIC_VALUE);

        assert_eq!(coerce_registry_dword(REG_QWORD, &42i64.to_le_bytes()), 42);
        assert_eq!(
            coerce_registry_dword(REG_QWORD, &(i64::from(i32::MAX) + 1).to_le_bytes()),
            NON_NUMERIC_VALUE
        );

        let wide_255: Vec<u8> = " 255 "
            .encode_utf16()
            .chain(std::iter::once(0))
            .flat_map(u16::to_le_bytes)
            .collect();
        assert_eq!(coerce_registry_dword(REG_SZ, &wide_255), 255);

        let wide_bad: Vec<u8> = "abc"
            .encode_utf16()
            .chain(std::iter::once(0))
            .flat_map(u16::to_le_bytes)
            .collect();
        assert_eq!(coerce_registry_dword(REG_SZ, &wide_bad), NON_NUMERIC_VALUE);

        assert_eq!(
            coerce_registry_dword(REG_BINARY, &[1, 0, 0, 0]),
            NON_NUMERIC_VALUE
        );
    }

    #[test]
    fn ffi_rejects_null_pointers_and_out_of_range_target_indices() {
        assert_eq!(
            spanky_ai_security_probe_health(std::ptr::null_mut()),
            RC_ERROR
        );
        let mut exists = 0u8;
        let mut value = 0i32;
        assert_eq!(
            spanky_ai_security_read_target(-1, &mut exists, &mut value),
            RC_ERROR
        );
        assert_eq!(
            spanky_ai_security_read_target(TARGET_COUNT as i32, &mut exists, &mut value),
            RC_ERROR
        );
        assert_eq!(
            spanky_ai_security_read_target(0, std::ptr::null_mut(), &mut value),
            RC_ERROR
        );
        assert_eq!(
            spanky_ai_security_read_target(0, &mut exists, std::ptr::null_mut()),
            RC_ERROR
        );
    }

    #[test]
    fn target_table_covers_all_eleven_specs() {
        assert_eq!(TARGETS.len(), 11);
        assert_eq!(TARGETS[0].value_name, "EnableLUA");
        assert_eq!(TARGETS[10].value_name, "NoDriveTypeAutoRun");
        assert!(TARGETS[10].hive_is_hkcu);
    }
}
