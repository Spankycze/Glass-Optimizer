//! WinGet install/update exit codes and `Microsoft.WinGet.Client` availability.

use std::panic::catch_unwind;

use crate::read_bounded_utf16_units;

/// WinGet `APPINSTALLER_CLI_ERROR_UPDATE_NOT_APPLICABLE` / already installed (`0x8A15002B`).
pub(super) const WINGET_ALREADY_INSTALLED: i32 = 0x8A15_002Bu32 as i32;

pub(super) fn classify_winget_exit(success: bool, exit_code: i32, is_install: bool) -> bool {
    success || (is_install && exit_code == WINGET_ALREADY_INSTALLED)
}

pub(super) fn classify_winget_availability(text: Option<&str>, is_native_version: bool) -> bool {
    if is_native_version {
        text.unwrap_or("") != "Missing"
    } else {
        text.is_some_and(|t| t.trim() == "1")
    }
}

/// Classifies a WinGet install/update process result.
/// Returns `1` if acceptable (success, or install with `0x8A15002B`), `0` if failed,
/// or `-1` on invalid boolean flag values.
#[no_mangle]
pub extern "C" fn spanky_ps_classify_winget_exit(
    success: u8,
    exit_code: i32,
    is_install: u8,
) -> i32 {
    catch_unwind(|| {
        if success > 1 || is_install > 1 {
            return -1;
        }
        i32::from(classify_winget_exit(
            success != 0,
            exit_code,
            is_install != 0,
        ))
    })
    .unwrap_or(-1)
}

/// Classifies whether `Microsoft.WinGet.Client` is available from either a native version string
/// (`is_native_version == 1`, available when `!= "Missing"`) or a pwsh probe text
/// (`is_native_version == 0`, available when `text.trim() == "1"`).
/// Returns `1` if available, `0` if not, or `-1` on invalid arguments.
///
/// # Safety
/// `text` must be null or a valid NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_ps_classify_winget_availability(
    text: *const u16,
    is_native_version: u8,
) -> i32 {
    catch_unwind(|| {
        if is_native_version > 1 {
            return -1;
        }
        let parsed = if text.is_null() {
            None
        } else {
            let Some(units) = read_bounded_utf16_units(text, 256) else {
                return -1;
            };
            Some(String::from_utf16_lossy(&units))
        };
        i32::from(classify_winget_availability(
            parsed.as_deref(),
            is_native_version != 0,
        ))
    })
    .unwrap_or(-1)
}
