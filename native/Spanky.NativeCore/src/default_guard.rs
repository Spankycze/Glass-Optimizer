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

mod part1;
mod part2;

#[allow(unused_imports)]
pub use part1::{expected_kind, needs_administrator, restores_by_removing, should_restore};
#[cfg(test)]
mod tests;
