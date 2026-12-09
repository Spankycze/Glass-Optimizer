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
    let flags = ServicePostFlags::decode(input)?;
    if flags.sleeping && flags.managed {
        if let Some(&(_, status)) = SLEEPING_GATES
            .iter()
            .find(|(matches, _)| matches(&flags, input.live_start))
        {
            return Some(status(&flags));
        }
    }
    Some(
        AWAKE_GATES
            .iter()
            .find(|(matches, _)| matches(&flags))
            .map_or(SVC_POST_OBSERVE, |&(_, status)| status),
    )
}

/// The validated flags of one post-`ServiceController` evaluation.
struct ServicePostFlags {
    managed: bool,
    sleeping: bool,
    performance_verified: bool,
    status_running: bool,
    wakeup_restore_owned: bool,
    start_mode_still_owned: bool,
    should_release_hold: bool,
    has_recent_demand: bool,
    quiet_enough: bool,
    can_stop: bool,
    has_running_dependents: bool,
}

impl ServicePostFlags {
    fn decode(input: &AiServicePostControllerInput) -> Option<Self> {
        Some(Self {
            managed: flag(input.managed)?,
            sleeping: flag(input.sleeping)?,
            performance_verified: flag(input.performance_verified)?,
            status_running: flag(input.status_running)?,
            wakeup_restore_owned: flag(input.wakeup_restore_owned)?,
            start_mode_still_owned: flag(input.start_mode_still_owned)?,
            should_release_hold: flag(input.should_release_hold)?,
            has_recent_demand: flag(input.has_recent_demand)?,
            quiet_enough: flag(input.quiet_enough)?,
            can_stop: flag(input.can_stop)?,
            has_running_dependents: flag(input.has_running_dependents)?,
        })
    }
}

/// The gates that only answer for a sleeping managed item, in the managed order.
/// One gate that only answers while the item is sleeping and managed:
/// the condition that closes it and the status it reports.
type SleepingGate = (
    fn(&ServicePostFlags, i32) -> bool,
    fn(&ServicePostFlags) -> i32,
);

const SLEEPING_GATES: [SleepingGate; 3] = [
    (
        |_, live_start| live_start < 0,
        |_| SVC_POST_BLOCK_UNKNOWN_START_RETAIN,
    ),
    (|flags, _| flags.status_running, wakeup_status),
    (
        |flags, _| flags.performance_verified && !flags.start_mode_still_owned,
        |_| SVC_POST_VERIFIED_EXTERNAL_OVERRIDE,
    ),
];

fn wakeup_status(flags: &ServicePostFlags) -> i32 {
    if flags.wakeup_restore_owned {
        SVC_POST_WAKEUP_RESTORE_OWNED
    } else {
        SVC_POST_WAKEUP_RELINQUISH_EXTERNAL
    }
}

/// The gates that answer once the item is awake or unmanaged, in the managed order.
/// One gate that answers once the item is awake or unmanaged.
type AwakeGate = (fn(&ServicePostFlags) -> bool, i32);

const AWAKE_GATES: [AwakeGate; 5] = [
    (
        |flags| flags.should_release_hold,
        SVC_POST_HOLD_RELEASE_CHECK,
    ),
    (
        |flags| !flags.managed && flags.has_recent_demand,
        SVC_POST_BLOCK_RECENT_DEMAND,
    ),
    (
        |flags| !flags.quiet_enough || !flags.status_running,
        SVC_POST_RESET_OBSERVATION,
    ),
    (|flags| !flags.can_stop, SVC_POST_BLOCK_CANNOT_STOP),
    (
        |flags| flags.has_running_dependents,
        SVC_POST_BLOCK_RUNNING_DEPENDENTS,
    ),
];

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
