//! The power plan guard, in Rust.
//!
//! This module is why `power-plan-guard.cmd` no longer exists. The scheduled
//! ONSTART/ONLOGON task launches this binary with `--power-plan-guard`, so the
//! machine keeps no second script in `ProgramData` that has to reconstruct
//! Windows state by scraping `powercfg` text through `findstr`.
//!
//! The rules carried over from the script are the ones that matter:
//!
//! * a plan the user deleted is refused, never silently re-created;
//! * a setting is already correct when the plan's own explicit
//!   `ACSettingIndex` says so, and otherwise when the effective AC value
//!   Windows reports says so, so an inherited default is not churned into an
//!   explicit override;
//! * every write is confirmed by reading that registry value back, and an
//!   unconfirmed write ends the run with a `FAIL` record;
//! * activation is confirmed from the active scheme, retried, and a run that
//!   cannot confirm it reports `active-readback-mismatch`.
//!
//! The status log keeps the grammar the application validates:
//! `[stamp] OK guid=… repaired=… attempt=1..3`, one record per line, UTF-8,
//! appended after the previous run's bytes. `powercfg` exits codes stay the
//! same: 0 ok, 1 unusable request, 2 missing plan, 3 setting refused,
//! 4 activation unconfirmed.

use std::fs::OpenOptions;

use std::io::{self, Write};

use std::path::PathBuf;

use std::time::Duration;


use windows::core::PCWSTR;

use windows::Win32::Foundation::{ERROR_FILE_NOT_FOUND, ERROR_SUCCESS};

use windows::Win32::System::Registry::{
    RegCloseKey, RegOpenKeyExW, RegQueryValueExW, HKEY, HKEY_LOCAL_MACHINE, KEY_READ,
    KEY_WOW64_64KEY, REG_DWORD, REG_VALUE_TYPE,
};


use crate::adaptive_power_types::PowerGuid;

use crate::cancel::{CancellationToken, WaitOutcome};

use crate::logging;

use crate::native::NativeCore;

use crate::paths;

use crate::sync;

use crate::time::DotNetDateTime;


/// The mode flag the application writes into the scheduled task's arguments and
/// the ownership rule recognises. Keep both spellings in step.
pub const FLAG: &str = "--power-plan-guard";

pub const EXIT_INVALID_REQUEST: i32 = 1;

pub const EXIT_PLAN_MISSING: i32 = 2;

pub const EXIT_SETTING_FAILED: i32 = 3;

pub const EXIT_ACTIVE_MISMATCH: i32 = 4;

const ACTIVATION_ATTEMPTS: u32 = 3;

const ACTIVATION_RETRY_DELAY: Duration = Duration::from_secs(2);

/// Processor and scheduler subgroup; the script spelled it `SUB_PROCESSOR`.
const CPU_SUBGROUP: &str = "54533251-82be-4824-96c1-47b60b740d00";

const DISK_SUBGROUP: &str = "0012ee47-9041-4b5d-9b77-535fba8b1442";

const VIDEO_SUBGROUP: &str = "7516b95f-f776-4464-8c53-06167f40cc99";

const SLEEP_SUBGROUP: &str = "238c9fa8-0aad-41ed-83f4-97be242c8f20";

/// Registry root where each plan stores its own explicit setting overrides. The
/// guard reads `ACSettingIndex` here because that is the only place where an
/// inherited value and a written one differ.
const POWER_SCHEMES_ROOT: &str = r"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes";

/// Where the desired value of one setting comes from. The script received eleven
/// positional parameters because CMD cannot expand parameters ten and eleven
/// without shifting; the native contract passes each profile value once.
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
enum Source {
    Fixed(u32),
    Epp,
    CoreMin,
    IncThreshold,
    DecThreshold,
    PerfCheck,
}

#[derive(Clone, Copy, Debug)]
struct Setting {
    subgroup: &'static str,
    guid: &'static str,
    label: &'static str,
    source: Source,
}

/// The full table the guard owns, in the order the script applied it. The order
/// is not cosmetic: `if errorlevel 1 exit /b 3` stopped at the first refusal, so
/// a plan that fails an early setting never reaches the later ones.
const SETTINGS: [Setting; 19] = [
    Setting {
        subgroup: CPU_SUBGROUP,
        guid: "893dee8e-2bef-41e0-89c6-b55d0929964c",
        label: "cpu-min",
        source: Source::Fixed(5),
    },
    Setting {
        subgroup: CPU_SUBGROUP,
        guid: "bc5038f7-23e0-4960-96da-33abaf5935ec",
        label: "cpu-max",
        source: Source::Fixed(100),
    },
    Setting {
        subgroup: CPU_SUBGROUP,
        guid: "be337238-0d82-4146-a960-4f3749d470c7",
        label: "boost",
        source: Source::Fixed(4),
    },
    Setting {
        subgroup: CPU_SUBGROUP,
        guid: "36687f9e-e3a5-4dbf-b1dc-15eb381c6863",
        label: "epp",
        source: Source::Epp,
    },
    Setting {
        subgroup: CPU_SUBGROUP,
        guid: "8baa4a8a-14c6-4451-8e8b-14bdbd197537",
        label: "cppc",
        source: Source::Fixed(1),
    },
    Setting {
        subgroup: CPU_SUBGROUP,
        guid: "5d76a2ca-e8c0-402f-a133-2158492d58ad",
        label: "cpu-idle",
        source: Source::Fixed(0),
    },
    Setting {
        subgroup: CPU_SUBGROUP,
        guid: "94d3a615-a899-4ac5-ae2b-e4d8f634367f",
        label: "cooling",
        source: Source::Fixed(1),
    },
    Setting {
        subgroup: CPU_SUBGROUP,
        guid: "0cc5b647-c1df-4637-891a-dec35c318583",
        label: "core-min",
        source: Source::CoreMin,
    },
    Setting {
        subgroup: CPU_SUBGROUP,
        guid: "ea062031-0e34-4ff1-9b6d-eb1059334028",
        label: "core-max",
        source: Source::Fixed(100),
    },
    Setting {
        subgroup: CPU_SUBGROUP,
        guid: "465e1f50-b610-473a-ab58-00d1077dc418",
        label: "perf-inc-policy",
        source: Source::Fixed(2),
    },
    Setting {
        subgroup: CPU_SUBGROUP,
        guid: "40fbefc7-2e9d-4d25-a185-0cfd8574bac6",
        label: "perf-dec-policy",
        source: Source::Fixed(1),
    },
    Setting {
        subgroup: CPU_SUBGROUP,
        guid: "06cadf0e-64ed-448a-8927-ce7bf90eb35d",
        label: "perf-inc-threshold",
        source: Source::IncThreshold,
    },
    Setting {
        subgroup: CPU_SUBGROUP,
        guid: "12a0ab44-fe28-4fa9-b3bd-4b64f44960a6",
        label: "perf-dec-threshold",
        source: Source::DecThreshold,
    },
    Setting {
        subgroup: CPU_SUBGROUP,
        guid: "4d2b0152-7d5c-498b-88e2-34345392a2c5",
        label: "perf-check",
        source: Source::PerfCheck,
    },
    Setting {
        subgroup: DISK_SUBGROUP,
        guid: "6738e2c4-e8a5-4a42-b16a-e040e769756e",
        label: "disk",
        source: Source::Fixed(0),
    },
    Setting {
        subgroup: VIDEO_SUBGROUP,
        guid: "3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e",
        label: "display",
        source: Source::Fixed(0),
    },
    Setting {
        subgroup: SLEEP_SUBGROUP,
        guid: "29f6c1db-86da-48c5-9fdb-f2b67b1f44da",
        label: "sleep",
        source: Source::Fixed(0),
    },
    Setting {
        subgroup: SLEEP_SUBGROUP,
        guid: "9d7815a6-7ee4-497e-8888-515a05f02364",
        label: "hibernate",
        source: Source::Fixed(0),
    },
    // Náběhová doba musí následovat až za čtyřmi `Never` časovači: smyčka končí
    // při prvním odmítnutí (`Outcome::Failed => EXIT_SETTING_FAILED`), takže
    // jakékoli selhání musí nastat až poté, co je chráněný stav zapsán.
    // Hodnota není odhad: `ensure_base_settings` léčí `perf-inc-time` na 1 a
    // `powercfg /qh` ukázal na živém plánu shodnou hodnotu `0x00000001`, tedy
    // zásah je posílení, ne změna.
    Setting {
        subgroup: CPU_SUBGROUP,
        guid: "984cf492-3bed-4488-a8f9-4286c97bf5aa",
        label: "perf-inc-time",
        source: Source::Fixed(1),
    },
    // `perf-dec-time` (d8edeb9b) tu záměrně není. Deník vlastnictví ji má jako
    // AI páku (`Managed` se základem `Original=1`), takže strážce nemůže psát
    // konstantu: buď by přepsal uživatelův základ, nebo by kolidoval s režimovým
    // cílem, který si host sám léčí podle profilu.
];

/// One guard request: which plan to keep, and the profile values that plan's
/// adaptive settings must hold.
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub(crate) struct Request {
    pub scheme: PowerGuid,
    pub epp: u32,
    pub core_min: u32,
    pub inc_threshold: u32,
    pub dec_threshold: u32,
    pub perf_check: u32,
}

/// What the activation loop concluded.
enum Activated {
    /// The `OK` record is written; the run exits 0.
    Confirmed,
    /// No attempt's read-back named this plan; `None` = no plan was reported.
    Mismatch(Option<PowerGuid>),
    /// The run stops early with this exit code (cancelled or unreadable).
    Refused(i32),
}

enum Outcome {
    Already,
    Repaired,
    Failed,
}

mod part1;
mod part2;

#[allow(unused_imports)]
pub use part1::{run, status_path};
#[allow(unused_imports)]
pub(crate) use part1::{parse};
#[cfg(test)]
mod tests;
