//! Windows Firewall profile state and the all-profiles toggle.

use crate::firewall;

/// Reads the active profile mask and the Domain/Private/Public enabled mask.
/// Returns `-1` when COM cannot supply a complete snapshot.
///
/// # Safety
/// Both out pointers must be writable for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_firewall_state(active: *mut i32, enabled: *mut u32) -> i32 {
    if active.is_null() || enabled.is_null() {
        return -1;
    }
    // SAFETY: the caller guarantees writable, aligned storage for both outputs.
    unsafe {
        active.write(-1);
        enabled.write(0);
    }
    match std::panic::catch_unwind(firewall::snapshot) {
        Ok(Some((active_profiles, enabled_mask))) => {
            // SAFETY: the pointers passed the null check above and remain valid
            // for this call, so these writes satisfy the FFI contract.
            unsafe {
                active.write(active_profiles);
                enabled.write(enabled_mask);
            }
            0
        }
        _ => -1,
    }
}

/// Enables or disables all three firewall profiles and reads every profile back.
/// Returns `0` only for a verified match, `-1` when COM is unavailable.
///
/// # Safety
/// This function has no pointer parameters.
#[no_mangle]
pub extern "C" fn spanky_set_firewall_all_profiles(enabled: i32) -> i32 {
    std::panic::catch_unwind(|| firewall::set_all(enabled != 0)).unwrap_or(-1)
}
