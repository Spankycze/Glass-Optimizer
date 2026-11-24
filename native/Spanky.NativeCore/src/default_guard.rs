//! The Default Guard decision table, answered by the core.
//!
//! `WindowsDefaultGuardService` decides whether a documented Windows registry
//! override is bad enough to be reverted, and whether reverting it means
//! deleting the value or writing a number back. That answer gates a machine
//! registry write and an elevated worker request, so it is the boundary the
//! port law allows: it must be fail-closed, and the managed rules stay in
//! charge for every input the core declines to judge.
//!
//! The table here is the managed `Rules` array reduced to the columns the
//! decisions read. The hive is kept as a single `machine` flag because the only
//! question asked of it is whether a group needs administrator rights.
//!
//! Answer classes, as everywhere in the crate:
//!
//! * `Some(true)` / `Some(false)` - the verdict, identical to the managed one;
//! * `None` - no verdict. The core declines an unknown rule or group name and a
//!   number that is not the canonical decimal `Convert.ToString` produces for a
//!   `REG_DWORD`, because then the caller is holding something the table cannot
//!   judge and the managed rule has to answer.
//!
//! `devtools/probe-default-guard-table-native.ps1` compares these answers with
//! the managed table over every rule, kind and value shape the product builds.

use crate::upgrade_table::trim;

const KIND_STRING: i32 = 1;
const KIND_DWORD: i32 = 4;

const MINUS: u16 = 0x002D;
const PLUS: u16 = 0x002B;
const DIGIT_ZERO: u16 = 0x0030;
const DIGIT_NINE: u16 = 0x0039;

#[derive(Clone, Copy, PartialEq)]
enum Group {
    AppShutdown,
    ServiceShutdown,
    GpuTdr,
    Fullscreen,
    GpuPriority,
    MemoryDefaults,
    MmcssDefaults,
}

/// One guarded value. `bad_value` and `bad_at_most` are the two shapes the
/// managed tail matches; `any_override` is the "any override is a drift" flag.
struct Rule {
    name: &'static str,
    group: Group,
    machine: bool,
    bad_value: Option<&'static str>,
    bad_at_most: Option<i32>,
    any_override: bool,
}

const RULES: [Rule; 11] = [
    Rule {
        name: "AutoEndTasks",
        group: Group::AppShutdown,
        machine: false,
        bad_value: Some("1"),
        bad_at_most: None,
        any_override: false,
    },
    Rule {
        name: "HungAppTimeout",
        group: Group::AppShutdown,
        machine: false,
        bad_value: None,
        bad_at_most: Some(2000),
        any_override: false,
    },
    Rule {
        name: "WaitToKillAppTimeout",
        group: Group::AppShutdown,
        machine: false,
        bad_value: None,
        bad_at_most: Some(2000),
        any_override: false,
    },
    Rule {
        name: "WaitToKillServiceTimeout",
        group: Group::ServiceShutdown,
        machine: true,
        bad_value: None,
        bad_at_most: Some(4999),
        any_override: false,
    },
    Rule {
        name: "TdrDelay",
        group: Group::GpuTdr,
        machine: true,
        bad_value: None,
        bad_at_most: None,
        any_override: true,
    },
    Rule {
        name: "GameDVR_FSEBehaviorMode",
        group: Group::Fullscreen,
        machine: false,
        bad_value: Some("2"),
        bad_at_most: None,
        any_override: false,
    },
    Rule {
        name: "GPU Priority",
        group: Group::GpuPriority,
        machine: true,
        bad_value: None,
        bad_at_most: None,
        any_override: false,
    },
    Rule {
        name: "DisablePagingExecutive",
        group: Group::MemoryDefaults,
        machine: true,
        bad_value: None,
        bad_at_most: None,
        any_override: false,
    },
    Rule {
        name: "LargeSystemCache",
        group: Group::MemoryDefaults,
        machine: true,
        bad_value: None,
        bad_at_most: None,
        any_override: false,
    },
    Rule {
        name: "SvcHostSplitThresholdInKB",
        group: Group::MemoryDefaults,
        machine: true,
        bad_value: None,
        bad_at_most: None,
        any_override: true,
    },
    Rule {
        name: "SystemResponsiveness",
        group: Group::MmcssDefaults,
        machine: true,
        bad_value: None,
        bad_at_most: None,
        any_override: false,
    },
];

/// Every group identifier the managed table offers, including the read-only
/// NIC group that owns no registry rule, so an unknown id is declined instead
/// of quietly answered as "no elevation needed".
const GROUPS: [&str; 8] = [
    "app-shutdown",
    "service-shutdown",
    "gpu-tdr",
    "fullscreen",
    "gpu-priority",
    "memory-defaults",
    "mmcss-defaults",
    "green-ethernet",
];

fn rule(name: &[u16]) -> Option<&'static Rule> {
    RULES.iter().find(|found| equals_ordinal(name, found.name))
}

/// Ordinal comparison of a UTF-16 value name against an ASCII table literal.
fn equals_ordinal(units: &[u16], text: &str) -> bool {
    let bytes = text.as_bytes();
    units.len() == bytes.len()
        && units
            .iter()
            .zip(bytes)
            .all(|(&unit, &byte)| unit == u16::from(byte))
}

fn identifier(group: Group) -> &'static str {
    match group {
        Group::AppShutdown => "app-shutdown",
        Group::ServiceShutdown => "service-shutdown",
        Group::GpuTdr => "gpu-tdr",
        Group::Fullscreen => "fullscreen",
        Group::GpuPriority => "gpu-priority",
        Group::MemoryDefaults => "memory-defaults",
        Group::MmcssDefaults => "mmcss-defaults",
    }
}

/// `IsExpectedKind`: shutdown values are strings, everything else a number.
pub fn expected_kind(name: &[u16]) -> Option<i32> {
    match rule(name)?.group {
        Group::AppShutdown | Group::ServiceShutdown => Some(KIND_STRING),
        _ => Some(KIND_DWORD),
    }
}

/// `RestoresByRemovingValue`: user overrides and the two documented manual
/// tweaks are deleted so Windows puts its own default back; the rest is a
/// number written into the existing value.
pub fn restores_by_removing(name: &[u16]) -> Option<bool> {
    let found = rule(name)?;
    Some(
        matches!(
            found.group,
            Group::AppShutdown | Group::GpuTdr | Group::Fullscreen
        ) || equals_ordinal(name, "SvcHostSplitThresholdInKB"),
    )
}

/// `NeedsAdministrator`: a group is elevated exactly when one of its rules
/// lives under `HKEY_LOCAL_MACHINE`.
pub fn needs_administrator(group: &[u16]) -> Option<bool> {
    GROUPS
        .iter()
        .any(|known| equals_ordinal(group, known))
        .then(|| {
            RULES
                .iter()
                .any(|found| equals_ordinal(group, identifier(found.group)) && found.machine)
        })
}

/// `ShouldRestore`, over the text the caller already holds. `kind` is the
/// registry value kind, or `-1` when .NET reported no kind; `value` is
/// `Convert.ToString(raw, InvariantCulture)`, or `None` for an absent value.
pub fn should_restore(name: &[u16], kind: i32, value: Option<&[u16]>) -> Option<bool> {
    let found = rule(name)?;
    if value.is_none() || kind < 0 {
        return Some(false);
    }
    // An unrecognised kind is never deleted and never counted as drift.
    if kind != expected_kind(name)? {
        return Some(false);
    }
    let text = value?;
    match found.group {
        // A known user override: Windows uses the missing value.
        Group::AppShutdown => Some(true),
        // Driver timeout override, normally REG_DWORD.
        Group::GpuTdr => Some(true),
        Group::ServiceShutdown => Some(!equals_ordinal(text, "5000")),
        _ => scoped_verdict(found, text),
    }
}

/// The remaining branches, in the managed order: the confirmed service-grouping
/// tweak, then "any override is drift", then the numeric defaults, then the
/// textual bad value or threshold.
fn scoped_verdict(found: &'static Rule, text: &[u16]) -> Option<bool> {
    if found.name == "SvcHostSplitThresholdInKB" {
        // Only undo the confirmed 0xFFFFFFFF tweak, not a normal Windows value.
        return Some(decimal_i32(text)? == -1);
    }
    if found.any_override {
        return Some(true);
    }
    if matches!(
        found.group,
        Group::GpuPriority | Group::MmcssDefaults | Group::MemoryDefaults
    ) {
        let expected = match found.group {
            Group::GpuPriority => 8,
            Group::MmcssDefaults => 20,
            _ => 0,
        };
        return Some(decimal_i32(text)? != expected);
    }
    let trimmed = trim(text);
    if let Some(bad) = found.bad_value {
        return Some(equals_ordinal(trimmed, bad));
    }
    if let Some(at_most) = found.bad_at_most {
        return Some(match integer_text(trimmed) {
            Some(value) => (0..=at_most).contains(&value),
            None => false,
        });
    }
    Some(false)
}

/// The canonical decimal `Convert.ToString` produces for a `REG_DWORD`: an
/// optional minus and digits, nothing else.
fn decimal_i32(units: &[u16]) -> Option<i32> {
    parse(units, false, false)
}

/// `int.TryParse` with `NumberStyles.Integer` over text that was already
/// trimmed: an optional sign and digits, leading zeros allowed, an
/// out-of-range text failing rather than wrapping.
fn integer_text(units: &[u16]) -> Option<i32> {
    parse(units, true, true)
}

fn parse(units: &[u16], allow_plus: bool, allow_leading_zeros: bool) -> Option<i32> {
    if units.is_empty() {
        return None;
    }
    let (negative, digits) = match units[0] {
        MINUS => (true, &units[1..]),
        PLUS if allow_plus => (false, &units[1..]),
        _ => (false, units),
    };
    if digits.is_empty()
        || digits
            .iter()
            .any(|&unit| !(DIGIT_ZERO..=DIGIT_NINE).contains(&unit))
    {
        return None;
    }
    if !allow_leading_zeros && digits.len() > 1 && digits[0] == DIGIT_ZERO {
        return None;
    }
    let limit: i64 = if negative {
        2_147_483_648
    } else {
        2_147_483_647
    };
    let mut value: i64 = 0;
    for &unit in digits {
        value = value * 10 + i64::from(unit - DIGIT_ZERO);
        if value > limit {
            return None;
        }
    }
    i32::try_from(if negative { -value } else { value }).ok()
}

#[cfg(test)]
mod tests {
    use super::*;

    fn units(text: &str) -> Vec<u16> {
        text.encode_utf16().collect()
    }

    fn restore(name: &str, kind: i32, value: &str) -> Option<bool> {
        should_restore(&units(name), kind, Some(&units(value)))
    }

    #[test]
    fn shutdown_overrides_restore_any_string() {
        assert_eq!(restore("AutoEndTasks", KIND_STRING, "1"), Some(true));
        assert_eq!(restore("AutoEndTasks", KIND_STRING, "0"), Some(true));
        assert_eq!(
            should_restore(&units("AutoEndTasks"), KIND_STRING, None),
            Some(false)
        );
        assert_eq!(restore("HungAppTimeout", KIND_STRING, "10000"), Some(true));
    }

    #[test]
    fn an_absent_value_or_kind_is_healthy() {
        assert_eq!(
            should_restore(&units("AutoEndTasks"), -1, None),
            Some(false)
        );
        assert_eq!(
            should_restore(&units("TdrDelay"), KIND_DWORD, None),
            Some(false)
        );
        assert_eq!(restore("SvcHostSplitThresholdInKB", -1, ""), Some(false));
    }

    #[test]
    fn an_unexpected_kind_is_never_restored() {
        assert_eq!(restore("AutoEndTasks", KIND_DWORD, "1"), Some(false));
        assert_eq!(restore("HungAppTimeout", 3, "2000"), Some(false));
        assert_eq!(restore("TdrDelay", KIND_STRING, "10"), Some(false));
        assert_eq!(
            restore("GameDVR_FSEBehaviorMode", KIND_STRING, "2"),
            Some(false)
        );
    }

    #[test]
    fn service_timeout_only_differs_from_the_windows_default() {
        assert_eq!(
            restore("WaitToKillServiceTimeout", KIND_STRING, "2000"),
            Some(true)
        );
        assert_eq!(
            restore("WaitToKillServiceTimeout", KIND_STRING, "5000"),
            Some(false)
        );
        assert_eq!(
            restore("WaitToKillServiceTimeout", KIND_STRING, "abc"),
            Some(true)
        );
    }

    #[test]
    fn gpu_and_mmcss_defaults_are_exact_numbers() {
        assert_eq!(restore("GPU Priority", KIND_DWORD, "8"), Some(false));
        assert_eq!(restore("GPU Priority", KIND_DWORD, "16"), Some(true));
        assert_eq!(
            restore("SystemResponsiveness", KIND_DWORD, "20"),
            Some(false)
        );
        assert_eq!(
            restore("SystemResponsiveness", KIND_DWORD, "10"),
            Some(true)
        );
        assert_eq!(
            restore("DisablePagingExecutive", KIND_DWORD, "0"),
            Some(false)
        );
        assert_eq!(
            restore("DisablePagingExecutive", KIND_DWORD, "1"),
            Some(true)
        );
        assert_eq!(restore("LargeSystemCache", KIND_DWORD, "1"), Some(true));
        assert_eq!(restore("TdrDelay", KIND_DWORD, "10"), Some(true));
    }

    #[test]
    fn only_the_confirmed_service_grouping_tweak_is_reverted() {
        assert_eq!(
            restore("SvcHostSplitThresholdInKB", KIND_DWORD, "-1"),
            Some(true)
        );
        assert_eq!(
            restore("SvcHostSplitThresholdInKB", KIND_DWORD, "3670016"),
            Some(false)
        );
        assert_eq!(
            restore("SvcHostSplitThresholdInKB", KIND_DWORD, "4294967295"),
            None
        );
    }

    #[test]
    fn fullscreen_bad_value_compares_after_trimming() {
        assert_eq!(
            restore("GameDVR_FSEBehaviorMode", KIND_DWORD, "2"),
            Some(true)
        );
        assert_eq!(
            restore("GameDVR_FSEBehaviorMode", KIND_DWORD, "0"),
            Some(false)
        );
    }

    #[test]
    fn an_unknown_rule_or_unparsable_number_is_no_verdict() {
        assert_eq!(restore("NetworkThrottlingIndex", KIND_DWORD, "10"), None);
        assert_eq!(restore("", KIND_DWORD, "8"), None);
        assert_eq!(restore("GPU Priority", KIND_DWORD, " 8"), None);
        assert_eq!(restore("GPU Priority", KIND_DWORD, "+8"), None);
        assert_eq!(restore("GPU Priority", KIND_DWORD, "08"), None);
        assert_eq!(restore("GPU Priority", KIND_DWORD, "2147483648"), None);
    }

    #[test]
    fn the_expected_kind_follows_the_group() {
        assert_eq!(expected_kind(&units("AutoEndTasks")), Some(KIND_STRING));
        assert_eq!(
            expected_kind(&units("WaitToKillServiceTimeout")),
            Some(KIND_STRING)
        );
        assert_eq!(expected_kind(&units("TdrDelay")), Some(KIND_DWORD));
        assert_eq!(
            expected_kind(&units("SystemResponsiveness")),
            Some(KIND_DWORD)
        );
        assert_eq!(expected_kind(&units("HwSchMode")), None);
    }

    #[test]
    fn deletes_and_writes_split_as_managed() {
        assert_eq!(restores_by_removing(&units("AutoEndTasks")), Some(true));
        assert_eq!(restores_by_removing(&units("TdrDelay")), Some(true));
        assert_eq!(
            restores_by_removing(&units("GameDVR_FSEBehaviorMode")),
            Some(true)
        );
        assert_eq!(
            restores_by_removing(&units("SvcHostSplitThresholdInKB")),
            Some(true)
        );
        assert_eq!(
            restores_by_removing(&units("LargeSystemCache")),
            Some(false)
        );
        assert_eq!(
            restores_by_removing(&units("DisablePagingExecutive")),
            Some(false)
        );
        assert_eq!(restores_by_removing(&units("GPU Priority")), Some(false));
        assert_eq!(
            restores_by_removing(&units("SystemResponsiveness")),
            Some(false)
        );
        assert_eq!(restores_by_removing(&units("unknown")), None);
    }

    #[test]
    fn machine_groups_need_an_administrator() {
        for elevated in [
            "service-shutdown",
            "gpu-tdr",
            "gpu-priority",
            "memory-defaults",
            "mmcss-defaults",
        ] {
            assert_eq!(needs_administrator(&units(elevated)), Some(true));
        }
        assert_eq!(needs_administrator(&units("app-shutdown")), Some(false));
        assert_eq!(needs_administrator(&units("fullscreen")), Some(false));
        assert_eq!(needs_administrator(&units("green-ethernet")), Some(false));
        assert_eq!(needs_administrator(&units("unknown-group")), None);
    }

    #[test]
    fn the_threshold_tail_still_uses_the_managed_parser() {
        // Every rule carrying `bad_at_most` is an app-shutdown rule, which
        // answers before the tail is reached, so prove the parser itself.
        assert_eq!(integer_text(&units("2000")), Some(2000));
        assert_eq!(integer_text(&units("+7")), Some(7));
        assert_eq!(integer_text(&units("0012")), Some(12));
        assert_eq!(integer_text(&units("-1")), Some(-1));
        assert_eq!(integer_text(&units("2147483648")), None);
        assert_eq!(integer_text(&units("")), None);
        assert_eq!(integer_text(&units("2000 ")), None);
    }
}
