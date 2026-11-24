//! The tier tables that stand in front of a mutation, answered by the core.
//!
//! Three rules grade what a mutation is about to touch: the scheduled-task path
//! prefixes say which tasks must never be switched off, the service name tables
//! say which services are critical and which are only conditionally safe, and
//! the manual-only sections say what the automatic tuner may not apply at all.
//! Each is a decision over text the caller already holds, and each one fails
//! closed: read wrong in the permissive direction, the answer disables a
//! servicing task, stops a critical service, or lets the tuner write into a
//! section the user reserved for themselves. Speed is not the reason for any of
//! them.
//!
//! The tables hold ASCII entries only, and above U+007F the two engines do not
//! share a case model: `crate::upgrade_table::fold_unit` folds a single unit
//! through `char::to_uppercase`, so it reads a long s as an `S`, while the
//! managed ignore-case comparers map each unit through the invariant case table
//! and never fold a unit at or above U+0080 onto an ASCII one. That difference
//! is what lets this module answer instead of declining: a name can only match
//! one of these entries if every unit in the compared window is ASCII and
//! agrees, so where a window holds a non-ASCII unit this module answers what
//! the managed rule answers - no match - rather than a guess. The probe sweeps
//! every BMP unit against the distinct ASCII units of these tables to prove it.
//!
//! What stays managed is stated, not implied: the Czech reason strings that go
//! with a tier, the `build >= 26100` style gates of the callers, and the
//! `TweakDefinition` lookup that hands this module the section, group and id in
//! the first place.

use crate::tool_output::{all_ascii, equals_ignore_case};
use crate::upgrade_table::fold_unit;

/// `TaskSafetyLevel` and `ServiceSafetyLevel` share these numbers in managed
/// code, so the ABI answer is the enum value the caller already casts.
pub(super) const SAFE: i32 = 0;
pub(super) const CONDITIONAL: i32 = 1;
pub(super) const CRITICAL: i32 = 2;

/// `TaskSafetyService.Classify`: tasks whose off switch breaks scheduling,
/// servicing or update delivery.
const TASK_CRITICAL_PREFIXES: [&str; 7] = [
    "\\Microsoft\\Windows\\TaskScheduler\\",
    "\\Microsoft\\Windows\\Servicing\\",
    "\\Microsoft\\Windows\\WindowsUpdate\\",
    "\\Microsoft\\Windows\\UpdateOrchestrator\\",
    "\\Microsoft\\Windows\\WaaSMedic\\",
    "\\Microsoft\\Windows\\Registry\\",
    "\\Microsoft\\Windows\\RecoveryEnvironment\\",
];

/// `TaskSafetyService.Classify`: maintenance the user may stop, but only when
/// something else takes over the job.
const TASK_CONDITIONAL_PREFIXES: [&str; 7] = [
    "\\Microsoft\\Windows\\Defrag\\",
    "\\Microsoft\\Windows\\DiskCleanup\\",
    "\\Microsoft\\Windows\\Maintenance\\",
    "\\Microsoft\\Windows\\Diagnosis\\",
    "\\Microsoft\\Windows\\DiskDiagnostic\\",
    "\\Microsoft\\Windows Defender\\",
    "\\Microsoft\\Windows\\Windows Error Reporting\\",
];

/// `ServiceSafetyService.Critical`: stopping these takes down the session.
const SERVICE_CRITICAL_NAMES: [&str; 25] = [
    "RpcSs",
    "RpcEptMapper",
    "DcomLaunch",
    "PlugPlay",
    "Power",
    "EventLog",
    "Winmgmt",
    "Dhcp",
    "Dnscache",
    "NlaSvc",
    "NSI",
    "LanmanWorkstation",
    "ProfSvc",
    "UserManager",
    "Schedule",
    "CryptSvc",
    "Appinfo",
    "BFE",
    "SamSs",
    "LSM",
    "BrokerInfrastructure",
    "CoreMessagingRegistrar",
    "StateRepository",
    "SystemEventsBroker",
    "gpsvc",
];

/// `ServiceSafetyService.Conditional`: tied to a Windows feature or to hardware
/// the user may or may not have.
const SERVICE_CONDITIONAL_NAMES: [&str; 20] = [
    "WSearch",
    "SysMain",
    "Spooler",
    "BluetoothUserService",
    "bthserv",
    "XboxGipSvc",
    "XblAuthManager",
    "XblGameSave",
    "WpnService",
    "WpnUserService",
    "WbioSrvc",
    "TabletInputService",
    "OneSyncSvc",
    "CDPUserSvc",
    "UserDataSvc",
    "UnistoreSvc",
    "cbdhsvc",
    "DevicesFlowUserSvc",
    "Audiosrv",
    "AudioEndpointBuilder",
];

/// `AiAutomaticMutationGuard.IsProtectedManualSection`: sections the automatic
/// tuner may only read, never write.
const MANUAL_ONLY_SECTIONS: [&str; 4] = ["system", "ui", "privacy", "defender"];

/// The group half of the same rule.
const MANUAL_ONLY_GROUP: &str = "Explorer";

/// The id half of `IsAiOwnedMutation`: only tuner-owned tweaks are checked at
/// all, so a prefix read wrong would block ordinary tweaks or free protected
/// ones.
const AI_OWNED_ID_PREFIX: &str = "ai.";

/// `TaskSafetyService.Classify` for the path the caller already resolved.
pub(super) fn task_path_level(units: &[u16]) -> i32 {
    if any_prefix_matches(units, &TASK_CRITICAL_PREFIXES) {
        return CRITICAL;
    }
    if any_prefix_matches(units, &TASK_CONDITIONAL_PREFIXES) {
        return CONDITIONAL;
    }
    SAFE
}

/// `ServiceSafetyService.Classify`, including the per-user instance suffix the
/// managed rule strips before it asks its tables.
pub(super) fn service_name_level(units: &[u16]) -> i32 {
    let name = without_hex_instance_suffix(units);
    let ascii = all_ascii(name);
    if ascii
        && SERVICE_CRITICAL_NAMES
            .iter()
            .any(|entry| equals_ignore_case(name, entry))
    {
        return CRITICAL;
    }
    if ascii
        && SERVICE_CONDITIONAL_NAMES
            .iter()
            .any(|entry| equals_ignore_case(name, entry))
    {
        return CONDITIONAL;
    }
    SAFE
}

/// `IsProtectedManualSection`: the section table plus the Explorer group test.
pub(super) fn section_is_manual_only(section: &[u16], group: &[u16]) -> Option<bool> {
    let ascii_sections = all_ascii(section);
    let in_section_table = ascii_sections
        && MANUAL_ONLY_SECTIONS
            .iter()
            .any(|entry| equals_ignore_case(section, entry));
    Some(in_section_table || contains_ascii_ignore_case(group, MANUAL_ONLY_GROUP))
}

/// `IsAiOwnedMutation`.
pub(super) fn id_is_ai_owned(units: &[u16]) -> Option<bool> {
    Some(prefix_matches_ascii_ignore_case(units, AI_OWNED_ID_PREFIX))
}

/// The suffix rule of `NormalizeServiceName`: a name whose last underscore is
/// followed by four to eight hex digits is a per-user service instance, and the
/// table holds the base name. `Uri.IsHexDigit` is ASCII-only in managed code
/// too, so no case model enters here.
fn without_hex_instance_suffix(units: &[u16]) -> &[u16] {
    let Some(split) = units.iter().rposition(|&unit| unit == UNDERSCORE) else {
        return units;
    };
    if split == 0 || split + 1 >= units.len() {
        return units;
    }
    let suffix = &units[split + 1..];
    if suffix.len() >= 4 && suffix.len() <= 8 && suffix.iter().copied().all(ascii_hex_digit) {
        return &units[..split];
    }
    units
}

fn any_prefix_matches(units: &[u16], table: &[&str]) -> bool {
    table
        .iter()
        .any(|entry| prefix_matches_ascii_ignore_case(units, entry))
}

/// `StartsWith(entry, OrdinalIgnoreCase)`, restricted to windows that are pure
/// ASCII: an entry whose window holds a unit at or above U+0080 matches for
/// neither engine, because every one of these entries is ASCII.
fn prefix_matches_ascii_ignore_case(units: &[u16], entry: &str) -> bool {
    entry
        .encode_utf16()
        .enumerate()
        .all(|(index, wanted)| match units.get(index) {
            Some(&here) => here < 0x0080 && fold_unit(here) == fold_unit(wanted),
            None => false,
        })
}

/// `Contains(entry, OrdinalIgnoreCase)` with the same window restriction.
fn contains_ascii_ignore_case(units: &[u16], entry: &str) -> bool {
    let length = entry.encode_utf16().count();
    units.len() >= length
        && (0..=units.len() - length).any(|start| matches_window(&units[start..], entry))
}

fn matches_window(window: &[u16], entry: &str) -> bool {
    entry.encode_utf16().enumerate().all(|(index, wanted)| {
        window
            .get(index)
            .is_some_and(|&here| here < 0x0080 && fold_unit(here) == fold_unit(wanted))
    })
}

const UNDERSCORE: u16 = 0x005F;

/// `Uri.IsHexDigit`: ASCII digits and the two spellings of A-F, nothing else.
fn ascii_hex_digit(unit: u16) -> bool {
    matches!(unit, 0x0030..=0x0039 | 0x0041..=0x0046 | 0x0061..=0x0066)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn units(text: &str) -> Vec<u16> {
        text.encode_utf16().collect()
    }

    #[test]
    fn every_entry_is_pure_ascii_so_no_window_can_fold_onto_it() {
        // The answer-not-decline design holds only while the needles are ASCII;
        // a non-ASCII entry added later would be matched differently by the two
        // engines and this module would stop being the managed rule.
        let tables: [&[&str]; 6] = [
            &TASK_CRITICAL_PREFIXES,
            &TASK_CONDITIONAL_PREFIXES,
            &SERVICE_CRITICAL_NAMES,
            &SERVICE_CONDITIONAL_NAMES,
            &MANUAL_ONLY_SECTIONS,
            &[MANUAL_ONLY_GROUP, AI_OWNED_ID_PREFIX],
        ];
        for table in tables {
            for entry in table {
                assert!(
                    entry.chars().all(|c| (c as u32) < 0x0080),
                    "{entry} is not ASCII"
                );
            }
        }
    }

    #[test]
    fn a_task_path_under_a_critical_prefix_is_critical_whichever_way_it_is_spelled() {
        for prefix in TASK_CRITICAL_PREFIXES {
            assert_eq!(task_path_level(&units(prefix)), CRITICAL);
            assert_eq!(
                task_path_level(&units(&prefix.to_uppercase())),
                CRITICAL,
                "lost {} upper",
                prefix.to_uppercase()
            );
            assert_eq!(
                task_path_level(&units(&format!("{prefix}Foo\\Bar"))),
                CRITICAL,
                "lost {prefix} with a leaf"
            );
        }
        for prefix in TASK_CONDITIONAL_PREFIXES {
            assert_eq!(task_path_level(&units(&prefix.to_lowercase())), CONDITIONAL);
        }
    }

    #[test]
    fn a_near_miss_is_not_a_protected_task() {
        // Each of these is one character away from a prefix that would have to
        // block the switch-off, and the managed chain blocks none of them: the
        // terminating backslash is part of the entry, so a shorter path or a
        // longer segment matches nothing.
        for path in [
            "",
            "\\Microsoft\\Windows\\TaskScheduler",
            "\\Microsoft\\Windows\\Task_schedular\\X",
            "\\Microsoft\\Windows\\ServicingX\\X",
            "\\Microsoft\\Windows\\Defrag",
            "\\Microsoft\\Windows\\Defrags\\X",
            "\\Microsoft\\Windows Defender",
            "\\Microsoft\\Windows\\Windows Error Reporting",
            "\\Microsoft\\Windows\\Registry",
            "\\TaskScheduler\\X",
            "\\Foo\\Microsoft\\Windows\\Servicing\\X",
            "\\Microsoft\\Windows\\WaaSMedic",
        ] {
            assert_eq!(task_path_level(&units(path)), SAFE, "graded {path:?}");
        }
    }

    #[test]
    fn a_critical_prefix_wins_over_a_conditional_one_and_the_tiers_are_apart() {
        // The managed chain tests critical first; a name in one tier must not
        // borrow the answer of the other. A path deeper inside a critical
        // folder is still critical, in any spelling.
        assert_eq!(
            task_path_level(&units("\\Microsoft\\Windows\\Registry\\Backup")),
            CRITICAL
        );
        assert_eq!(
            task_path_level(&units("\\microsoft\\windows\\registry\\x")),
            CRITICAL
        );
        assert_eq!(
            task_path_level(&units(
                "\\Microsoft\\Windows\\UpdateOrchestrator\\Sub\\Reboot"
            )),
            CRITICAL
        );
        assert_eq!(
            task_path_level(&units("\\MICROSOFT\\WINDOWS\\WAASMEDIC\\X")),
            CRITICAL
        );
        assert_eq!(
            task_path_level(&units("\\Microsoft\\Windows\\Maintenance\\x")),
            CONDITIONAL
        );
        assert_eq!(
            task_path_level(&units("\\Microsoft\\Windows Defender\\ConfigurationUpdate")),
            CONDITIONAL
        );
        assert_eq!(service_name_level(&units("Schedule")), CRITICAL);
        assert_eq!(service_name_level(&units("Spooler")), CONDITIONAL);
        assert_eq!(service_name_level(&units("WSearch")), CONDITIONAL);
        assert_eq!(service_name_level(&units("gpsvc")), CRITICAL);
    }

    #[test]
    fn a_service_instance_name_is_graded_by_its_base_name() {
        // The suffix rule is what makes the per-user services grade at all.
        assert_eq!(service_name_level(&units("CDPUserSvc_a1b2")), CONDITIONAL);
        assert_eq!(
            service_name_level(&units("WpnUserService_1F2E3D")),
            CONDITIONAL
        );
        assert_eq!(service_name_level(&units("cbdhsvc_ABCD")), CONDITIONAL);
        assert_eq!(service_name_level(&units("StateRepository_00ff")), CRITICAL);
        // Three digits is not a suffix, nine is too long, a non-hex character
        // stops it, and an underscore at the very start or end leaves the name.
        assert_eq!(service_name_level(&units("CDPUserSvc_123")), SAFE);
        assert_eq!(service_name_level(&units("CDPUserSvc_123456789")), SAFE);
        assert_eq!(service_name_level(&units("CDPUserSvc_123g")), SAFE);
        assert_eq!(service_name_level(&units("_1234")), SAFE);
        assert_eq!(service_name_level(&units("WSearch_")), SAFE);
        assert_eq!(service_name_level(&units("_WSearch")), SAFE);
    }

    #[test]
    fn an_unknown_service_is_safe_and_the_tables_do_not_bleed() {
        assert_eq!(service_name_level(&units("")), SAFE);
        assert_eq!(service_name_level(&units("NotAService")), SAFE);
        assert_eq!(service_name_level(&units("WSearchr")), SAFE);
        assert_eq!(service_name_level(&units("Power Scheme")), SAFE);
        // "Power" is critical and "WSearch" conditional: a substring of either
        // must not grade, which is what a set answers and a scan would not.
        assert_eq!(service_name_level(&units("MyPowerService")), SAFE);
        assert_eq!(service_name_level(&units("XSearch")), SAFE);
    }

    #[test]
    fn the_manual_only_sections_and_the_explorer_group_block_the_tuner() {
        for section in MANUAL_ONLY_SECTIONS {
            assert_eq!(
                section_is_manual_only(&units(section), &units("Background")),
                Some(true),
                "section {section}"
            );
            assert_eq!(
                section_is_manual_only(&units(&section.to_uppercase()), &units("")),
                Some(true)
            );
        }
        assert_eq!(
            section_is_manual_only(&units("performance"), &units("Explorer")),
            Some(true),
            "the group alone blocks"
        );
        assert_eq!(
            section_is_manual_only(&units("explorer"), &units("explorer")),
            Some(true)
        );
        assert_eq!(
            section_is_manual_only(&units("performance"), &units("ExplorerX")),
            Some(true),
            "the group test is a substring scan, not an equality"
        );
        assert_eq!(
            section_is_manual_only(&units("performance"), &units("File Explorer")),
            Some(true)
        );
        assert_eq!(
            section_is_manual_only(&units("performance"), &units("explorer")),
            Some(true)
        );
        for group in ["", "Explore", "Expor", "Explore-r", "explore r"] {
            assert_eq!(
                section_is_manual_only(&units("performance"), &units(group)),
                Some(false),
                "unprotected group {group:?}"
            );
        }
        for section in ["", "performance", "network", "systemx", "syst", "defend"] {
            assert_eq!(
                section_is_manual_only(&units(section), &units("Background")),
                Some(false),
                "unprotected {section:?}"
            );
        }
    }

    #[test]
    fn only_tuner_owned_ids_are_blocks_in_the_first_place() {
        assert_eq!(id_is_ai_owned(&units("ai.perf.synthetic")), Some(true));
        assert_eq!(id_is_ai_owned(&units("AI.")), Some(true));
        assert_eq!(id_is_ai_owned(&units("Ai_x")), Some(false));
        for id in ["", "ai", "a.", "sys.inventory", "privacy.websearch"] {
            assert_eq!(id_is_ai_owned(&units(id)), Some(false), "owned {id:?}");
        }
    }

    #[test]
    fn a_non_ascii_name_is_answered_the_way_the_managed_rule_answers_it() {
        // Not a decline: the managed comparers never fold a unit at or above
        // U+0080 onto an ASCII one, so they find no match either, and this
        // module says the same thing without leaving the caller to guess.
        assert_eq!(
            task_path_level(&units("\\Microsoft\\Windows\\Taskſcheduler\\x")),
            SAFE
        );
        assert_eq!(service_name_level(&units("Wſearch")), SAFE);
        assert_eq!(service_name_level(&units("Pr\u{160}ehled")), SAFE);
        assert_eq!(
            section_is_manual_only(&units("syste\u{160}"), &units("")),
            Some(false)
        );
        assert_eq!(
            section_is_manual_only(&units("performance"), &units("Expl\u{160}orer")),
            Some(false)
        );
        assert_eq!(id_is_ai_owned(&units("a\u{0131}.")), Some(false));
        // Astral units make the length differ, which no comparer folds away.
        assert_eq!(service_name_level(&units("Power\u{1D42B}")), SAFE);
    }
}
