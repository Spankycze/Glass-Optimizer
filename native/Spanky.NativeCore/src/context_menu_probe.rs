use windows::core::{w, PCWSTR};
use windows::Win32::Foundation::ERROR_SUCCESS;
use windows::Win32::System::Registry::{
    RegCloseKey, RegOpenKeyExW, RegQueryValueExW, HKEY, HKEY_CURRENT_USER, KEY_READ,
};

use crate::read_bounded_utf16_units;

const MAX_SUBKEY_UNITS: usize = 1024;
const MAX_CLSID_UNITS: usize = 256;

const BLOCKED_PATH: PCWSTR =
    w!(r"Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked");

const ENTRY_SUBKEYS: [PCWSTR; 16] = [
    w!(r"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32"),
    w!(r"Software\Classes\Spanky.PowerTools\shell\01Terminal\command"),
    w!(r"Software\Classes\Spanky.PowerTools\shell\05Cmd\command"),
    w!(r"Software\Classes\Spanky.PowerTools\shell\03PowerShell\command"),
    w!(r"Software\Classes\Spanky.PowerTools\shell\04PowerShellAdmin\command"),
    w!(r"Software\Classes\Spanky.PowerTools\shell\02TerminalAdmin\command"),
    w!(r"Software\Classes\*\shell\SpankyNotepad\command"),
    w!(r"Software\Classes\AllFilesystemObjects\shell\SpankyCopyPath\command"),
    w!(r"Software\Classes\*\shell\SpankyTakeOwnership\command"),
    w!(r"Software\Classes\*\shell\SpankySha256\command"),
    w!(r"Software\Classes\Directory\Background\shell\SpankyNewEmptyFile\command"),
    w!(r"Software\Classes\Directory\Background\shell\SpankyVsCode\command"),
    w!(r"Software\Classes\Spanky.SystemTools\shell\04AdvancedStartup\command"),
    w!(r"Software\Classes\Spanky.SystemTools\shell\03RestartExplorer\command"),
    w!(r"Software\Classes\Spanky.SystemTools\shell\01TaskManager\command"),
    w!(r"Software\Classes\Spanky.SystemTools\shell\02DeviceManager\command"),
];

struct RegKeyGuard(HKEY);

impl RegKeyGuard {
    fn open_hkcu_read(subkey: PCWSTR) -> Option<Self> {
        let mut handle = HKEY::default();
        // SAFETY: `subkey` is a valid NUL-terminated UTF-16 string and `handle` is writable.
        let status =
            unsafe { RegOpenKeyExW(HKEY_CURRENT_USER, subkey, Some(0), KEY_READ, &mut handle) };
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

fn hkcu_subkey_exists(subkey: PCWSTR) -> bool {
    RegKeyGuard::open_hkcu_read(subkey).is_some()
}

fn probe_entry_mask_with<F: Fn(usize) -> bool>(exists: F) -> u32 {
    let mut mask = 0u32;
    for bit in 0..ENTRY_SUBKEYS.len() {
        if exists(bit) {
            mask |= 1u32 << bit;
        }
    }
    mask
}

/// Probes all 16 Spankyho HKCU context-menu entry subkeys in a single FFI call,
/// returning a 16-bit mask in `*out_mask`.
/// Returns `1` on success, `-1` on invalid arguments.
///
/// # Safety
/// `out_mask` must be a valid writable pointer.
#[no_mangle]
pub unsafe extern "C" fn spanky_context_menu_probe_entries(out_mask: *mut u32) -> i32 {
    std::panic::catch_unwind(|| {
        if out_mask.is_null() {
            return -1;
        }
        *out_mask = probe_entry_mask_with(|bit| hkcu_subkey_exists(ENTRY_SUBKEYS[bit]));
        1
    })
    .unwrap_or(-1)
}

/// Checks whether an HKCU subkey exists (read-only `KEY_READ`).
/// Returns `1` if present, `0` if absent, `-1` on invalid arguments.
///
/// # Safety
/// `subkey` must be a valid NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_context_menu_hkcu_subkey_exists(subkey: *const u16) -> i32 {
    std::panic::catch_unwind(|| {
        let Some(units) = read_bounded_utf16_units(subkey, MAX_SUBKEY_UNITS) else {
            return -1;
        };
        if units.is_empty() {
            return -1;
        }
        let mut wide = Vec::with_capacity(units.len() + 1);
        wide.extend_from_slice(&units);
        wide.push(0);
        i32::from(hkcu_subkey_exists(PCWSTR(wide.as_ptr())))
    })
    .unwrap_or(-1)
}

/// Checks whether a shell extension CLSID is enabled (i.e. NOT present in
/// `HKCU\Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked`).
/// Returns `1` if enabled, `0` if blocked, `-1` on invalid arguments.
///
/// # Safety
/// `clsid` must be a valid NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_context_menu_is_handler_enabled(clsid: *const u16) -> i32 {
    std::panic::catch_unwind(|| {
        let Some(units) = read_bounded_utf16_units(clsid, MAX_CLSID_UNITS) else {
            return -1;
        };
        if units.is_empty() {
            return -1;
        }
        let Some(blocked_key) = RegKeyGuard::open_hkcu_read(BLOCKED_PATH) else {
            return 1;
        };
        let mut wide = Vec::with_capacity(units.len() + 1);
        wide.extend_from_slice(&units);
        wide.push(0);
        let status = RegQueryValueExW(
            blocked_key.raw(),
            PCWSTR(wide.as_ptr()),
            None,
            None,
            None,
            None,
        );
        i32::from(status != ERROR_SUCCESS)
    })
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn entry_mask_packs_all_sixteen_bits_accurately() {
        assert_eq!(ENTRY_SUBKEYS.len(), 16);
        assert_eq!(probe_entry_mask_with(|_| false), 0);
        assert_eq!(probe_entry_mask_with(|_| true), 0xFFFF);
        assert_eq!(
            probe_entry_mask_with(|bit| bit == 0 || bit == 7 || bit == 15),
            (1u32 << 0) | (1u32 << 7) | (1u32 << 15)
        );
    }

    #[test]
    fn exports_reject_null_and_empty_arguments() {
        assert_eq!(
            unsafe { spanky_context_menu_probe_entries(std::ptr::null_mut()) },
            -1
        );
        assert_eq!(
            unsafe { spanky_context_menu_hkcu_subkey_exists(std::ptr::null()) },
            -1
        );
        assert_eq!(
            unsafe { spanky_context_menu_is_handler_enabled(std::ptr::null()) },
            -1
        );
        let empty = [0u16];
        assert_eq!(
            unsafe { spanky_context_menu_hkcu_subkey_exists(empty.as_ptr()) },
            -1
        );
        assert_eq!(
            unsafe { spanky_context_menu_is_handler_enabled(empty.as_ptr()) },
            -1
        );
    }

    #[test]
    fn live_read_only_probes_return_valid_results() {
        let mut mask = u32::MAX;
        assert_eq!(unsafe { spanky_context_menu_probe_entries(&mut mask) }, 1);
        assert_eq!(mask & !0xFFFF, 0);

        let missing: Vec<u16> = r"Software\SpankyhoOptimizer\__NonExistentProbeKey_42__"
            .encode_utf16()
            .chain(std::iter::once(0))
            .collect();
        assert_eq!(
            unsafe { spanky_context_menu_hkcu_subkey_exists(missing.as_ptr()) },
            0
        );

        let bogus_clsid: Vec<u16> = "{00000000-0000-0000-0000-000000000000}"
            .encode_utf16()
            .chain(std::iter::once(0))
            .collect();
        assert_eq!(
            unsafe { spanky_context_menu_is_handler_enabled(bogus_clsid.as_ptr()) },
            1
        );
    }
}
