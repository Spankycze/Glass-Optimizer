use std::collections::HashSet;

use windows::core::{w, PCWSTR};
use windows::Win32::Foundation::ERROR_SUCCESS;
use windows::Win32::Storage::FileSystem::{
    GetFileAttributesW, FILE_ATTRIBUTE_DIRECTORY, INVALID_FILE_ATTRIBUTES,
};
use windows::Win32::System::Environment::ExpandEnvironmentStringsW;
use windows::Win32::System::Registry::{
    RegCloseKey, RegOpenKeyExW, RegQueryValueExW, HKEY, HKEY_CURRENT_USER, HKEY_LOCAL_MACHINE,
    KEY_READ, REG_EXPAND_SZ, REG_SZ, REG_VALUE_TYPE,
};

const ENV_SUBKEY: PCWSTR = w!("Environment");
const VAL_PATH: PCWSTR = w!("PATH");
const CMD_PROCESSOR_SUBKEY: PCWSTR = w!(r"Software\Microsoft\Command Processor");
const VAL_AUTORUN: PCWSTR = w!("AutoRun");
const MAX_REG_STRING_BYTES: u32 = 128 * 1024;
const MAX_EXPANDED_UNITS: usize = 32_768;

#[repr(C)]
#[derive(Clone, Copy, Default, Debug, PartialEq, Eq)]
pub struct UserPathProbe {
    pub duplicates: i32,
    pub empty: i32,
    pub missing: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Default, Debug, PartialEq, Eq)]
pub struct CmdAutorunProbe {
    pub both_set: u8,
    pub user_custom_non_clink: u8,
    pub _reserved0: u8,
    pub _reserved1: u8,
}

struct RegKeyGuard(HKEY);

impl RegKeyGuard {
    fn open_read(root: HKEY, subkey: PCWSTR) -> Option<Self> {
        let mut handle = HKEY::default();
        // SAFETY: `subkey` is a valid NUL-terminated UTF-16 string and `handle` is writable.
        let status = unsafe { RegOpenKeyExW(root, subkey, Some(0), KEY_READ, &mut handle) };
        if status == ERROR_SUCCESS {
            Some(Self(handle))
        } else {
            None
        }
    }

    fn raw(&self) -> HKEY {
        self.0
    }
}

impl Drop for RegKeyGuard {
    fn drop(&mut self) {
        if !self.0.is_invalid() {
            // SAFETY: Exclusively owns this HKEY and closes it once.
            unsafe {
                let _ = RegCloseKey(self.0);
            }
        }
    }
}

fn read_reg_string(root: HKEY, subkey: PCWSTR, value_name: PCWSTR) -> String {
    let Some(key) = RegKeyGuard::open_read(root, subkey) else {
        return String::new();
    };
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = 0u32;
    // SAFETY: Querying required byte length with null data pointer.
    let status = unsafe {
        RegQueryValueExW(
            key.raw(),
            value_name,
            None,
            Some(&mut kind),
            None,
            Some(&mut bytes),
        )
    };
    if status != ERROR_SUCCESS
        || (kind != REG_SZ && kind != REG_EXPAND_SZ)
        || bytes == 0
        || bytes > MAX_REG_STRING_BYTES
    {
        return String::new();
    }

    let unit_count = (bytes as usize).div_ceil(2);
    let mut units = vec![0u16; unit_count];
    let mut read_bytes = (unit_count * 2) as u32;
    // SAFETY: `units` is a naturally aligned `Vec<u16>` matching `read_bytes`.
    let status = unsafe {
        RegQueryValueExW(
            key.raw(),
            value_name,
            None,
            Some(&mut kind),
            Some(units.as_mut_ptr().cast::<u8>()),
            Some(&mut read_bytes),
        )
    };
    if status != ERROR_SUCCESS || (kind != REG_SZ && kind != REG_EXPAND_SZ) {
        return String::new();
    }
    let filled = (read_bytes as usize / 2).min(units.len());
    let len = units[..filled]
        .iter()
        .position(|&u| u == 0)
        .unwrap_or(filled);
    String::from_utf16_lossy(&units[..len])
}

fn expand_env_vars(text: &str) -> String {
    if !text.contains('%') {
        return text.to_string();
    }
    let wide: Vec<u16> = text.encode_utf16().chain(std::iter::once(0)).collect();
    // SAFETY: `wide` is NUL-terminated UTF-16; querying required size with None buffer.
    let needed = unsafe { ExpandEnvironmentStringsW(PCWSTR(wide.as_ptr()), None) } as usize;
    if needed == 0 || needed > MAX_EXPANDED_UNITS {
        return text.to_string();
    }
    let mut out = vec![0u16; needed];
    // SAFETY: `out` has room for `needed` UTF-16 code units.
    let written =
        unsafe { ExpandEnvironmentStringsW(PCWSTR(wide.as_ptr()), Some(out.as_mut_slice())) }
            as usize;
    if written == 0 {
        return text.to_string();
    }
    let len = out[..written.min(out.len())]
        .iter()
        .position(|&u| u == 0)
        .unwrap_or(written.min(out.len()));
    String::from_utf16_lossy(&out[..len])
}

fn directory_exists_win32(path: &str) -> bool {
    if path.is_empty() {
        return false;
    }
    let wide: Vec<u16> = path.encode_utf16().chain(std::iter::once(0)).collect();
    // SAFETY: `wide` is a valid NUL-terminated UTF-16 path.
    let attrs = unsafe { GetFileAttributesW(PCWSTR(wide.as_ptr())) };
    attrs != INVALID_FILE_ATTRIBUTES && (attrs & FILE_ATTRIBUTE_DIRECTORY.0) != 0
}

fn analyze_user_path_with<E, D>(raw: &str, mut expand: E, mut dir_exists: D) -> UserPathProbe
where
    E: FnMut(&str) -> String,
    D: FnMut(&str) -> bool,
{
    let mut seen: HashSet<String> = HashSet::new();
    let mut duplicates = 0i32;
    let mut empty = 0i32;
    let mut missing = 0i32;

    for part in raw.split(';') {
        let entry = part.trim();
        if entry.is_empty() {
            empty = empty.saturating_add(1);
            continue;
        }
        let unquoted = entry.trim_matches('"');
        let expanded = expand(unquoted);
        let normalized = expanded.trim_end_matches(['\\', '/']).to_lowercase();
        if !seen.insert(normalized) {
            duplicates = duplicates.saturating_add(1);
        }
        if !dir_exists(&expanded) {
            missing = missing.saturating_add(1);
        }
    }

    UserPathProbe {
        duplicates,
        empty,
        missing,
    }
}

fn contains_ascii_case_insensitive(haystack: &str, needle: &str) -> bool {
    if needle.is_empty() {
        return true;
    }
    let h = haystack.as_bytes();
    let n = needle.as_bytes();
    if n.len() > h.len() {
        return false;
    }
    h.windows(n.len()).any(|w| w.eq_ignore_ascii_case(n))
}

fn classify_cmd_autorun(user: &str, machine: &str) -> CmdAutorunProbe {
    let user_present = !user.trim().is_empty();
    let machine_present = !machine.trim().is_empty();
    let both_set = u8::from(user_present && machine_present);
    let user_custom_non_clink =
        u8::from(user_present && !contains_ascii_case_insensitive(user, "clink"));
    CmdAutorunProbe {
        both_set,
        user_custom_non_clink,
        _reserved0: 0,
        _reserved1: 0,
    }
}

/// Probes `HKCU\Environment\PATH` for duplicates, empty entries, and missing directories.
/// Returns `1` on success, `-1` on invalid arguments.
///
/// # Safety
/// `out_probe` must be a valid writable pointer.
#[no_mangle]
pub unsafe extern "C" fn spanky_shell_health_probe_user_path(out_probe: *mut UserPathProbe) -> i32 {
    std::panic::catch_unwind(|| {
        if out_probe.is_null() {
            return -1;
        }
        let raw = read_reg_string(HKEY_CURRENT_USER, ENV_SUBKEY, VAL_PATH);
        *out_probe = analyze_user_path_with(&raw, expand_env_vars, directory_exists_win32);
        1
    })
    .unwrap_or(-1)
}

/// Probes `HKCU` and `HKLM` `Command Processor\AutoRun` values and classifies shell-health findings.
/// Returns `1` on success, `-1` on invalid arguments.
///
/// # Safety
/// `out_probe` must be a valid writable pointer.
#[no_mangle]
pub unsafe extern "C" fn spanky_shell_health_probe_cmd_autorun(
    out_probe: *mut CmdAutorunProbe,
) -> i32 {
    std::panic::catch_unwind(|| {
        if out_probe.is_null() {
            return -1;
        }
        let user = read_reg_string(HKEY_CURRENT_USER, CMD_PROCESSOR_SUBKEY, VAL_AUTORUN);
        let machine = read_reg_string(HKEY_LOCAL_MACHINE, CMD_PROCESSOR_SUBKEY, VAL_AUTORUN);
        *out_probe = classify_cmd_autorun(&user, &machine);
        1
    })
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn struct_layouts_are_stable() {
        assert_eq!(std::mem::size_of::<UserPathProbe>(), 12);
        assert_eq!(std::mem::size_of::<CmdAutorunProbe>(), 4);
    }

    #[test]
    fn analyze_user_path_counts_duplicates_empty_and_missing() {
        let raw = r#"C:\Tools\; "c:\tools" ; ; C:\MissingDir ;"#;
        let probe = analyze_user_path_with(
            raw,
            |s| s.to_string(),
            |p| p.eq_ignore_ascii_case(r"C:\Tools\") || p.eq_ignore_ascii_case(r"c:\tools"),
        );
        assert_eq!(probe.duplicates, 1);
        assert_eq!(probe.empty, 2);
        assert_eq!(probe.missing, 1);
    }

    #[test]
    fn classify_cmd_autorun_flags_dual_and_non_clink_values() {
        assert_eq!(
            classify_cmd_autorun("", ""),
            CmdAutorunProbe {
                both_set: 0,
                user_custom_non_clink: 0,
                _reserved0: 0,
                _reserved1: 0,
            }
        );
        assert_eq!(
            classify_cmd_autorun(r"C:\clink\clink.bat", "echo hi"),
            CmdAutorunProbe {
                both_set: 1,
                user_custom_non_clink: 0,
                _reserved0: 0,
                _reserved1: 0,
            }
        );
        assert_eq!(
            classify_cmd_autorun("doskey ll=dir", ""),
            CmdAutorunProbe {
                both_set: 0,
                user_custom_non_clink: 1,
                _reserved0: 0,
                _reserved1: 0,
            }
        );
    }

    #[test]
    fn exports_reject_null_pointers() {
        assert_eq!(
            unsafe { spanky_shell_health_probe_user_path(std::ptr::null_mut()) },
            -1
        );
        assert_eq!(
            unsafe { spanky_shell_health_probe_cmd_autorun(std::ptr::null_mut()) },
            -1
        );
    }
}
