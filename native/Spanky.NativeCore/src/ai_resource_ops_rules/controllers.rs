//! Service pre/post-`ServiceController` gates and the quiet-baseline check.

use std::panic::{catch_unwind, AssertUnwindSafe};

use super::inputs::AiServicePostControllerInput;
use super::units::flag;

/// Service pre-controller gate codes (`spanky_ai_ops_service_pre_controller_gate`).
pub const SVC_PRE_PROCEED: i32 = 0;
pub const SVC_PRE_RESET_OBSERVATION: i32 = 1;
pub const SVC_PRE_BLOCK_UNTRUSTED_OWNED: i32 = 2;
pub const SVC_PRE_BLOCK_UNTRUSTED_UNOWNED: i32 = 3;

/// Service post-controller gate codes (`spanky_ai_ops_service_post_controller_gate`).
pub const SVC_POST_OBSERVE: i32 = 0;
pub const SVC_POST_BLOCK_UNKNOWN_START_RETAIN: i32 = 1;
pub const SVC_POST_WAKEUP_RELINQUISH_EXTERNAL: i32 = 2;
pub const SVC_POST_WAKEUP_RESTORE_OWNED: i32 = 3;
pub const SVC_POST_VERIFIED_EXTERNAL_OVERRIDE: i32 = 4;
pub const SVC_POST_HOLD_RELEASE_CHECK: i32 = 5;
pub const SVC_POST_BLOCK_RECENT_DEMAND: i32 = 6;
pub const SVC_POST_RESET_OBSERVATION: i32 = 7;
pub const SVC_POST_BLOCK_CANNOT_STOP: i32 = 8;
pub const SVC_POST_BLOCK_RUNNING_DEPENDENTS: i32 = 9;

fn service_pre_controller_gate(
    managed: bool,
    sleeping: bool,
    status_running: bool,
    quiet_enough: bool,
    windows_owned: bool,
) -> i32 {
    if !managed && (!status_running || !quiet_enough) {
        return SVC_PRE_RESET_OBSERVATION;
    }
    if !windows_owned {
        return if managed && sleeping {
            SVC_PRE_BLOCK_UNTRUSTED_OWNED
        } else {
            SVC_PRE_BLOCK_UNTRUSTED_UNOWNED
        };
    }
    SVC_PRE_PROCEED
}

fn service_post_controller_gate(input: &AiServicePostControllerInput) -> Option<i32> {
    let managed = flag(input.managed)?;
    let sleeping = flag(input.sleeping)?;
    let performance_verified = flag(input.performance_verified)?;
    let status_running = flag(input.status_running)?;
    let wakeup_restore_owned = flag(input.wakeup_restore_owned)?;
    let start_mode_still_owned = flag(input.start_mode_still_owned)?;
    let should_release_hold = flag(input.should_release_hold)?;
    let has_recent_demand = flag(input.has_recent_demand)?;
    let quiet_enough = flag(input.quiet_enough)?;
    let can_stop = flag(input.can_stop)?;
    let has_running_dependents = flag(input.has_running_dependents)?;

    if managed && sleeping && input.live_start < 0 {
        return Some(SVC_POST_BLOCK_UNKNOWN_START_RETAIN);
    }
    if managed && sleeping && status_running {
        return Some(if wakeup_restore_owned {
            SVC_POST_WAKEUP_RESTORE_OWNED
        } else {
            SVC_POST_WAKEUP_RELINQUISH_EXTERNAL
        });
    }
    if managed && sleeping && performance_verified && !start_mode_still_owned {
        return Some(SVC_POST_VERIFIED_EXTERNAL_OVERRIDE);
    }
    if should_release_hold {
        return Some(SVC_POST_HOLD_RELEASE_CHECK);
    }
    if !managed && has_recent_demand {
        return Some(SVC_POST_BLOCK_RECENT_DEMAND);
    }
    if !quiet_enough || !status_running {
        return Some(SVC_POST_RESET_OBSERVATION);
    }
    if !can_stop {
        return Some(SVC_POST_BLOCK_CANNOT_STOP);
    }
    if has_running_dependents {
        return Some(SVC_POST_BLOCK_RUNNING_DEPENDENTS);
    }
    Some(SVC_POST_OBSERVE)
}

/// Evaluates whether a quiet baseline load measurement is stable enough for a service trial.
/// Returns `1` (`baseline_load.is_finite() && baseline_load >= 0.75`), `0` otherwise.
#[no_mangle]
pub extern "C" fn spanky_ai_ops_service_baseline_stable(baseline_load: f64) -> i32 {
    catch_unwind(|| i32::from(baseline_load.is_finite() && baseline_load >= 0.75)).unwrap_or(-1)
}

/// Evaluates the pre-`ServiceController` gate in `EvaluateServicesAsync`.
/// Returns `SVC_PRE_*` (`0..=3`) or `-1` on invalid flags.
#[no_mangle]
pub extern "C" fn spanky_ai_ops_service_pre_controller_gate(
    managed: u8,
    sleeping: u8,
    status_running: u8,
    quiet_enough: u8,
    windows_owned: u8,
) -> i32 {
    catch_unwind(|| {
        let Some(m) = flag(managed) else {
            return -1;
        };
        let Some(s) = flag(sleeping) else {
            return -1;
        };
        let Some(r) = flag(status_running) else {
            return -1;
        };
        let Some(q) = flag(quiet_enough) else {
            return -1;
        };
        let Some(w) = flag(windows_owned) else {
            return -1;
        };
        service_pre_controller_gate(m, s, r, q, w)
    })
    .unwrap_or(-1)
}

/// Evaluates the post-`ServiceController` gate in `EvaluateServicesAsync`.
/// Returns `SVC_POST_*` (`0..=9`) or `-1` on invalid input.
///
/// # Safety
/// `input` must be non-null and valid for reading `AiServicePostControllerInput`.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_ops_service_post_controller_gate(
    input: *const AiServicePostControllerInput,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if input.is_null() {
            return -1;
        }
        service_post_controller_gate(&*input).unwrap_or(-1)
    }))
    .unwrap_or(-1)
}
