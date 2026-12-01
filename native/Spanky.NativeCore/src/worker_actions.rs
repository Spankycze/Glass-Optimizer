//! Which worker action is which, answered by the core.
//!
//! Two fixed name lists decide how a worker request is routed. The first says
//! whether an action may only run in an elevated worker process; getting it
//! wrong runs a machine mutation in the unelevated controller, or starts a
//! worker that refuses the action with `UnauthorizedAccessException`. The second
//! says whether the worker host dispatches the action at all, which the Default
//! Guard wiring checks before it accepts a privileged repair scope. Both are
//! pure functions of one name the caller already holds, so this is the boundary
//! the port law allows: the answer has to be fail-closed, and the managed lists
//! stay in place for every name the core declines to judge.
//!
//! The core judges only a pure ASCII name. Below U+0080 an ignore-case match is
//! arithmetic - a lower-case letter differs from its upper case by `0x20` and no
//! other unit has a case at all - so the two engines cannot disagree about the
//! comparison. Above it the folding comes from tables this port does not own,
//! and the measured behaviour is inconsistent across the application's own
//! rules: `OrdinalIgnoreCase` leaves U+017F and U+0131 alone, while the
//! `ToLowerInvariant` branch in `IsCriticalService` folds U+212A all the way to
//! an ASCII `k`. A non-ASCII name is therefore `None` and the managed set
//! decides exactly as it did before the lists moved.
//!
//! A name outside the list is answered `Some(false)`, not declined: absence from
//! the list is the verdict, while `None` means the core could not read the text.
//!
//! `WorkerPrivilegePolicy.RequiresElevation` also refuses a name that is null or
//! only whitespace before consulting the list. That guard cannot change the
//! answer: membership compares the whole text and no action name is whitespace,
//! so an empty or whitespace-only name matches no entry and answers `false` on
//! both paths. `devtools/probe-worker-actions-native.ps1` measures that claim.

use crate::tool_output::{all_ascii, equals_ignore_case};

/// `WorkerPrivilegePolicy.PrivilegedActions`, in the order the managed list
/// carries them.
const PRIVILEGED: [&str; 34] = [
    "service-set",
    "service-set-batch",
    "feature-set",
    "debloat-remove",
    "debloat-restore",
    "repair-network",
    "repair-bad-tweaks",
    "default-guard-repair",
    "green-ethernet-disable",
    "interface-mtu-set",
    "sfc",
    "dism-repair",
    "ai-option",
    "tweak-set",
    "tweak-restore",
    "process-run",
    "intel-bluetooth-device-state",
    "windows-update-pause",
    "task-set",
    "task-set-batch",
    "usb-power-disable",
    // `SetupDiRemoveDevice` needs an elevated token; without this entry the
    // worker would run it in the unelevated controller and only ever fail with
    // access denied.
    "disconnected-usb-hid-remove",
    "startup-set",
    "startup-delete",
    "modernizer-adaptive",
    "modernizer-startup-apply",
    "modernizer-startup-restore",
    "modernizer-maintenance-apply",
    "modernizer-maintenance-restore",
    "modernizer-vendor-apply",
    "modernizer-vendor-restore",
    "modernizer-network-optimize",
    "modernizer-network-restore",
    "modernizer-retrim",
];

/// `WorkerHostService.HandledActions`, in the order the managed list carries
/// them. The three smoke actions are listed because the host dispatches them;
/// they are deliberately absent from the privileged list.
const HANDLED: [&str; 38] = [
    "service-set",
    "service-set-batch",
    "debloat-remove",
    "debloat-restore",
    "repair-scan",
    "repair-network",
    "repair-bad-tweaks",
    "default-guard-repair",
    "green-ethernet-disable",
    "interface-mtu-set",
    "feature-set",
    "tweak-set",
    "tweak-restore",
    "process-run",
    "windows-update-pause",
    "task-set",
    "task-set-batch",
    "usb-power-disable",
    "intel-bluetooth-device-state",
    "disconnected-usb-hid-remove",
    "startup-set",
    "startup-delete",
    "modernizer-adaptive",
    "modernizer-startup-apply",
    "modernizer-startup-restore",
    "modernizer-maintenance-apply",
    "modernizer-maintenance-restore",
    "modernizer-vendor-apply",
    "modernizer-vendor-restore",
    "modernizer-network-optimize",
    "modernizer-network-restore",
    "modernizer-retrim",
    "sfc",
    "dism-repair",
    "ai-option",
    "stream-smoke",
    "delay-smoke",
    "selfdiag",
];

fn listed(list: &[&str], units: &[u16]) -> Option<bool> {
    if !all_ascii(units) {
        return None;
    }
    Some(list.iter().any(|name| equals_ignore_case(units, name)))
}

/// `WorkerPrivilegePolicy.RequiresElevation`: `true` only for an action that
/// has to run in an elevated worker process.
pub fn requires_elevation(units: &[u16]) -> Option<bool> {
    listed(&PRIVILEGED, units)
}

/// `WorkerHostService.HandledActions.Contains`: whether the worker host
/// dispatches the action at all.
pub fn is_handled(units: &[u16]) -> Option<bool> {
    listed(&HANDLED, units)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn ask(list: &[&str], text: &str) -> Option<bool> {
        listed(list, &text.encode_utf16().collect::<Vec<u16>>())
    }

    #[test]
    fn every_privileged_action_is_also_dispatched() {
        for name in PRIVILEGED {
            assert!(
                HANDLED.contains(&name),
                "privileged action {name} has no worker handler"
            );
        }
    }

    #[test]
    fn the_membership_ignores_ascii_case() {
        for name in HANDLED {
            assert_eq!(ask(&HANDLED, name), Some(true), "lost {name}");
            assert_eq!(
                ask(&HANDLED, &name.to_uppercase()),
                Some(true),
                "lost {name} upper case"
            );
        }
        assert_eq!(ask(&PRIVILEGED, "DEFAULT-GUARD-REPAIR"), Some(true));
        assert_eq!(ask(&PRIVILEGED, "modernizer-Retrim"), Some(true));
    }

    #[test]
    fn a_name_outside_the_list_is_a_verdict_not_a_decline() {
        for text in [
            "",
            " ",
            "\t",
            "service",
            "service-setx",
            "sfc.exe",
            "--worker",
        ] {
            assert_eq!(ask(&PRIVILEGED, text), Some(false), "accepted {text:?}");
            assert_eq!(ask(&HANDLED, text), Some(false), "accepted {text:?}");
        }
        assert_eq!(ask(&HANDLED, "stream-smoke"), Some(true));
        assert_eq!(ask(&PRIVILEGED, "stream-smoke"), Some(false));
        assert_eq!(ask(&HANDLED, "repair-scan"), Some(true));
        assert_eq!(ask(&PRIVILEGED, "repair-scan"), Some(false));
    }

    #[test]
    fn a_name_that_is_not_pure_ascii_is_no_verdict() {
        // The same text with one non-ASCII unit is the class the managed list
        // still decides, because its case tables are not arithmetic.
        assert_eq!(ask(&PRIVILEGED, "sfc"), Some(true));
        assert_eq!(ask(&PRIVILEGED, "sfé"), None);
        assert_eq!(ask(&PRIVILEGED, "sfc\u{00a0}"), None);
        assert_eq!(ask(&HANDLED, "selfdiag\u{130}"), None);
        // A NUL never reaches here: a C string ends at it, so the managed
        // prelude refuses the text before asking.
    }
}
