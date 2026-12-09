//! FFI entry point that disables USB/HID device power saving.

use std::panic::{catch_unwind, AssertUnwindSafe};

use windows::Win32::Foundation::ERROR_ACCESS_DENIED;

use super::disable::{disable_device_power_saving_with, DisableOutcome, Win32RegistryTree};

/// Return codes for [`spanky_usb_power_disable_device_power_saving`].
pub const USB_POWER_OK: i32 = 0;
pub const USB_POWER_ACCESS_DENIED: i32 = 1;
pub const USB_POWER_ERROR: i32 = -1;

/// Recursively disables USB, USBSTOR, and HID device power saving under HKLM
/// `SYSTEM\CurrentControlSet\Enum\{USB,USBSTOR,HID}\<device>\<instance>\Device Parameters`
/// by writing DWORD `0` to `EnhancedPowerManagementEnabled`, `SelectiveSuspendEnabled`,
/// and `DeviceSelectiveSuspended`.
///
/// Returns:
/// - `0` (`USB_POWER_OK`): completed; `*out_changed` holds updated device count,
///   `*out_failed` holds non-fatal per-device error count, `*out_error` holds last Win32 error.
/// - `1` (`USB_POWER_ACCESS_DENIED`): aborted on `ERROR_ACCESS_DENIED` (`*out_error = 5`).
/// - `-1` (`USB_POWER_ERROR`): invalid null output pointer or internal panic.
///
/// # Safety
/// `out_changed`, `out_failed`, and `out_error` must be valid, writable pointers.
#[no_mangle]
pub unsafe extern "C" fn spanky_usb_power_disable_device_power_saving(
    out_changed: *mut u32,
    out_failed: *mut u32,
    out_error: *mut i32,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if out_changed.is_null() || out_failed.is_null() || out_error.is_null() {
            return USB_POWER_ERROR;
        }
        *out_changed = 0;
        *out_failed = 0;
        *out_error = 0;

        let mut tree = Win32RegistryTree;
        match disable_device_power_saving_with(&mut tree) {
            DisableOutcome::Completed {
                changed,
                failed,
                last_error,
            } => {
                *out_changed = changed;
                *out_failed = failed;
                *out_error = last_error as i32;
                USB_POWER_OK
            }
            DisableOutcome::AccessDenied => {
                *out_error = ERROR_ACCESS_DENIED.0 as i32;
                USB_POWER_ACCESS_DENIED
            }
        }
    }))
    .unwrap_or(USB_POWER_ERROR)
}
