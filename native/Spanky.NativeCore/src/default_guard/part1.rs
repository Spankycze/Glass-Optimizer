use super::*;
use super::part2::*;

pub(super) fn rule(name: &[u16]) -> Option<&'static Rule> {
    RULES.iter().find(|found| equals_ordinal(name, found.name))
}

/// Ordinal comparison of a UTF-16 value name against an ASCII table literal.
pub(super) fn equals_ordinal(units: &[u16], text: &str) -> bool {
    let bytes = text.as_bytes();
    units.len() == bytes.len()
        && units
            .iter()
            .zip(bytes)
            .all(|(&unit, &byte)| unit == u16::from(byte))
}

pub(super) fn identifier(group: Group) -> &'static str {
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
