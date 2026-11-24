//! Which service identity the AI resource manager must never touch.
//!
//! `AiSystemResourceManagerService.IsCriticalService` is the last stop before a
//! service is deferred, prioritised or restored: a name it calls critical is
//! excluded from every automatic action. The rule is two lists - exact service
//! identities and name fragments - and it is a pure function of text the caller
//! already holds, so it is the boundary the port law allows: the answer has to
//! be fail-closed and the managed lists stay in place for every name the core
//! declines to judge.
//!
//! The managed rule is not one predicate but two, and it picks between them by
//! looking at the text: for a name made only of units below U+0080 it asks
//! `Contains(fragment, OrdinalIgnoreCase)`, for anything else it lowercases the
//! whole name with `ToLowerInvariant` and compares ordinally. Those branches
//! disagree, and the disagreement is measured, not assumed: `DIS\u{212A}` - with
//! U+212A KELVIN SIGN - becomes the ASCII word `disk` when lowercased, so the
//! `ToLowerInvariant` branch calls it critical while the ignore-case branch,
//! which does not fold that letter at all, does not. (Nor does it fold U+017F
//! or U+0131 to ASCII either, so a name like `hıd` is not critical either way.)
//! The core therefore answers only the ASCII branch, where folding is
//! arithmetic rather than a table lookup, and declines every other name so that
//! the managed branch keeps deciding it the way it always did.
//!
//! `devtools/probe-worker-actions-native.ps1` compares the answers with both
//! managed branches and reports the disagreement the gate prevents.

use crate::tool_output::{all_ascii, contains_ignore_case, equals_ignore_case};

/// `CriticalServiceDenylist`: identities that are critical by their exact name.
const CRITICAL_SERVICES: [&str; 38] = [
    "RpcSs",
    "DcomLaunch",
    "RpcEptMapper",
    "PlugPlay",
    "Power",
    "EventLog",
    "Schedule",
    "Winmgmt",
    "W32Time",
    "Dhcp",
    "Dnscache",
    "NlaSvc",
    "Netman",
    "LanmanWorkstation",
    "LanmanServer",
    "BFE",
    "MpsSvc",
    "WinDefend",
    "WdNisSvc",
    "SecurityHealthService",
    "CryptSvc",
    "TrustedInstaller",
    "wuauserv",
    "UsoSvc",
    "BITS",
    "DoSvc",
    "msiserver",
    "AudioSrv",
    "AudioEndpointBuilder",
    "MMCSS",
    "StorSvc",
    "stornvme",
    "disk",
    "partmgr",
    "USBHUB3",
    "usbhub",
    "HidServ",
    "PawnIO",
];

/// `CriticalServiceFragments`: a name holding one of these is critical too.
const CRITICAL_FRAGMENTS: [&str; 16] = [
    "rpc",
    "storage",
    "stor",
    "disk",
    "nvme",
    "usb",
    "hid",
    "network",
    "defender",
    "security",
    "firewall",
    "update",
    "installer",
    "crypt",
    "eventlog",
    "audio",
];

/// `IsCriticalService` for the ASCII branch it takes.
pub fn service_is_critical(units: &[u16]) -> Option<bool> {
    if !all_ascii(units) {
        return None;
    }
    if CRITICAL_SERVICES
        .iter()
        .any(|name| equals_ignore_case(units, name))
    {
        return Some(true);
    }
    Some(
        CRITICAL_FRAGMENTS
            .iter()
            .any(|fragment| contains_ignore_case(units, fragment)),
    )
}

#[cfg(test)]
mod tests {
    use super::*;

    fn ask(text: &str) -> Option<bool> {
        service_is_critical(&text.encode_utf16().collect::<Vec<u16>>())
    }

    #[test]
    fn an_identity_on_the_list_is_critical_whichever_way_it_is_spelled() {
        for name in CRITICAL_SERVICES {
            assert_eq!(ask(name), Some(true), "lost {name}");
            assert_eq!(ask(&name.to_uppercase()), Some(true), "lost {name} upper");
            assert_eq!(ask(&name.to_lowercase()), Some(true), "lost {name} lower");
        }
    }

    #[test]
    fn a_fragment_anywhere_in_the_name_is_critical() {
        for fragment in CRITICAL_FRAGMENTS {
            assert_eq!(
                ask(&format!("Dependent {fragment} Service")),
                Some(true),
                "lost {fragment}"
            );
            assert_eq!(
                ask(&format!("Dependent {} Service", fragment.to_uppercase())),
                Some(true),
                "lost {fragment} upper"
            );
        }
        assert_eq!(ask("Windows Update Orchestrator Service"), Some(true));
        assert_eq!(ask("RPC EP MAPPER"), Some(true));
        assert_eq!(ask("nvme"), Some(true));
    }

    #[test]
    fn an_ordinary_service_is_not_critical() {
        for name in [
            "",
            "Spooler",
            "WlanSvc",
            "PrintNotify",
            "Themes",
            "SysMain",
            "DiagTrack",
            "MapsBroker",
            "XblAuthManager",
        ] {
            assert_eq!(ask(name), Some(false), "kept {name:?}");
        }
    }

    #[test]
    fn a_name_that_is_not_pure_ascii_is_no_verdict() {
        // The managed rule takes its `ToLowerInvariant` branch here, which is
        // not the comparison this module answers.
        assert_eq!(ask("hıd"), None);
        assert_eq!(ask("Ström"), None);
        assert_eq!(ask("İ"), None);
        // A fragment inside non-ASCII text declines too: the managed
        // `ToLowerInvariant` branch owns it, and the gate runs before the list.
        assert_eq!(ask("Závislost rpc X"), None);
        // The measured case for the gate: `ToLowerInvariant` turns U+212A into
        // an ASCII `k`, so the managed branch calls this name critical and an
        // ignore-case answer from the core would have contradicted it.
        assert_eq!(ask("DIS\u{212A}"), None);
    }
}
