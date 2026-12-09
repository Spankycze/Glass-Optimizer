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

impl Request {
    fn desired(&self, source: Source) -> u32 {
        match source {
            Source::Fixed(value) => value,
            Source::Epp => self.epp,
            Source::CoreMin => self.core_min,
            Source::IncThreshold => self.inc_threshold,
            Source::DecThreshold => self.dec_threshold,
            Source::PerfCheck => self.perf_check,
        }
    }
}

/// Reads the request out of the process arguments, exactly as the scheduled
/// task's `<Arguments>` element carries them. Anything else is refused: the
/// arguments end up in a LocalSystem action, so an unreadable or overlong
/// request must never be interpreted generously.
pub(crate) fn parse(args: &[String]) -> Option<Request> {
    let flag_at = args.iter().position(|arg| arg.eq_ignore_ascii_case(FLAG))?;
    // Flags before the mode would be silently ignored; the application emits the
    // mode first, so this is a contract violation rather than a variant.
    if flag_at != 0 {
        return None;
    }
    let values = &args[flag_at + 1..];
    if values.len() != 6 {
        return None;
    }
    let scheme = PowerGuid::parse(values.first()?).ok()?;
    let [epp, core_min, inc_threshold, dec_threshold, perf_check] = [
        percent(values.get(1)?)?,
        percent(values.get(2)?)?,
        percent(values.get(3)?)?,
        percent(values.get(4)?)?,
        millis(values.get(5)?)?,
    ];
    Some(Request {
        scheme,
        epp,
        core_min,
        inc_threshold,
        dec_threshold,
        perf_check,
    })
}

/// A throttle or preference percentage: plain decimal digits, at most 100. Every
/// branch of the profile table stays inside that range, and a larger number
/// would be a corrupted argument rather than a profile choice - Windows clamps
/// silently, which is exactly the kind of drift this guard exists to catch.
fn percent(text: &str) -> Option<u32> {
    let value = decimal(text)?;
    (value <= 100).then_some(value)
}

/// A check interval in milliseconds: plain decimal digits. The unit has no
/// percentage meaning, so only the numeric form is validated here.
fn millis(text: &str) -> Option<u32> {
    decimal(text)
}

/// Rejects signs, separators and non-ASCII digits: `u32::from_str` would accept
/// `+5`, and a signed token has no place in a power setting argument.
fn decimal(text: &str) -> Option<u32> {
    if text.is_empty() || !text.bytes().all(|byte| byte.is_ascii_digit()) {
        return None;
    }
    text.parse::<u32>().ok()
}

pub fn status_path() -> PathBuf {
    paths::program_data_root().join("power-plan-guard-status.log")
}

/// Appends one timestamped record. The file is opened per record, so a run that
/// dies half way leaves at most the record it was writing, which the application
/// already treats as an incomplete tail.
fn record(line: &str) -> io::Result<()> {
    let path = status_path();
    if let Some(parent) = path.parent() {
        std::fs::create_dir_all(parent)?;
    }
    let stamp = DotNetDateTime::utc_now().to_roundtrip();
    let mut payload = String::with_capacity(stamp.len() + line.len() + 5);
    payload.push('[');
    payload.push_str(&stamp);
    payload.push_str("] ");
    payload.push_str(line);
    payload.push_str("\r\n");
    let mut file = OpenOptions::new().create(true).append(true).open(&path)?;
    file.write_all(payload.as_bytes())?;
    file.flush()
}

/// Runs the guard for one scheduled launch and returns the process exit code.
pub fn run(args: &[String], native: &NativeCore, cancellation: &CancellationToken) -> i32 {
    let Some(request) = parse(args) else {
        logging::error(
            "power-guard",
            "Odmítnut požadavek power plan guardu: neočekávané argumenty",
            None,
        );
        return EXIT_INVALID_REQUEST;
    };
    match guard(native, cancellation, request) {
        Ok(code) => code,
        Err(error) => {
            // A failure that stops the run before it can report a reason is the
            // one case where the status log stays silent, so the host log has
            // to carry it instead.
            logging::error(
                "power-guard",
                format!("Power plan guard selhal guid={}", request.scheme),
                Some(&error),
            );
            let _ = record(&format!(
                "FAIL guid={} reason=host-error detail={}",
                request.scheme,
                one_line(&error.to_string())
            ));
            EXIT_SETTING_FAILED
        }
    }
}

/// Keeps one record on one line. The application reads the log from its tail and
/// counts records by newline, so a cause that carried CR, LF or a NUL (an OS
/// error text can) would either split this record or hide the previous one.
fn one_line(text: &str) -> String {
    text.chars()
        .map(|ch| if ch.is_control() { ' ' } else { ch })
        .collect::<String>()
        .trim()
        .chars()
        .take(200)
        .collect()
}

fn guard(
    native: &NativeCore,
    cancellation: &CancellationToken,
    request: Request,
) -> io::Result<i32> {
    let scheme = request.scheme;
    // Boot and logon tasks can overlap on a fast machine. One run at a time
    // keeps the appended records whole, and the second run then reads the
    // values the first one just wrote.
    let _lock =
        sync::acquire_path_file_lock(&status_path(), cancellation)?.ok_or_else(cancelled)?;

    if !native.has_power_scheme(&scheme)? {
        record(&format!("FAIL guid={scheme} reason=plan-missing"))?;
        return Ok(EXIT_PLAN_MISSING);
    }

    let Some(repaired) = republish_settings(native, &scheme, &request, cancellation)? else {
        return Ok(EXIT_SETTING_FAILED);
    };

    match activate_scheme(native, &scheme, cancellation, repaired)? {
        Activated::Confirmed => Ok(0),
        Activated::Refused(code) => Ok(code),
        Activated::Mismatch(read_back) => {
            // The guid that won is printed because a competing activator - a
            // second plan, a logon script, Windows itself - is the only way
            // this happens, and "which plan" is the first question such a
            // report has to answer.
            record(&format!(
                "FAIL guid={scheme} reason=active-readback-mismatch actual={}",
                read_back.map_or_else(|| "none".to_owned(), |found| found.to_string())
            ))?;
            Ok(EXIT_ACTIVE_MISMATCH)
        }
    }
}

/// The table's two guids, or the reason an entry cannot be used at all. Every
/// entry is a literal, so this only fires if the table itself was mistyped.
fn decode_setting(setting: &Setting) -> Result<(PowerGuid, PowerGuid), &'static str> {
    let subgroup = PowerGuid::parse(setting.subgroup).map_err(|_| "invalid-subgroup-guid")?;
    let guid = PowerGuid::parse(setting.guid).map_err(|_| "invalid-setting-guid")?;
    Ok((subgroup, guid))
}

/// Applies every setting in table order and counts the repairs. `None` means the
/// run has to stop with `EXIT_SETTING_FAILED`; the refusing record is already
/// written by then.
fn republish_settings(
    native: &NativeCore,
    scheme: &PowerGuid,
    request: &Request,
    cancellation: &CancellationToken,
) -> io::Result<Option<u32>> {
    let mut repaired = 0u32;
    for setting in SETTINGS {
        if cancellation.is_cancelled() {
            record(&format!("FAIL guid={scheme} reason=cancelled"))?;
            return Ok(None);
        }
        let (subgroup, guid) = match decode_setting(&setting) {
            Ok(pair) => pair,
            Err(reason) => {
                record(&format!("FAIL guid={scheme} reason={reason}"))?;
                return Ok(None);
            }
        };
        let desired = request.desired(setting.source);
        match ensure_setting(native, scheme, &subgroup, &guid, setting.label, desired)? {
            Outcome::Already => {}
            Outcome::Repaired => repaired += 1,
            Outcome::Failed => return Ok(None),
        }
    }
    Ok(Some(repaired))
}

/// Asks Windows to switch plans. The core forwards the HRESULT of
/// `PowerSetActiveScheme`: zero is acceptance. A refusal does not end the run,
/// because only the read-back says whether the plan is really active - and a
/// plan that already is active has nothing to refuse.
fn request_activation(native: &NativeCore, scheme: &PowerGuid) {
    match native.set_active_power_scheme(scheme) {
        Ok(0) => {}
        Ok(code) => logging::error(
            "power-guard",
            format!("Aktivace plánu guid={scheme} vrátila kód {code}"),
            None,
        ),
        Err(error) => logging::error(
            "power-guard",
            format!("Aktivace plánu guid={scheme} nepověděla"),
            Some(&error),
        ),
    }
}

/// The pause between activation attempts; `false` means the wait was cancelled.
/// The last attempt has no successor, so it never pays the delay.
fn retry_allowed(cancellation: &CancellationToken, attempt: u32) -> bool {
    if attempt >= ACTIVATION_ATTEMPTS {
        return true;
    }
    cancellation.sleep(ACTIVATION_RETRY_DELAY) != WaitOutcome::Cancelled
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

/// Activates the plan and reads it back until it agrees, or until the attempts
/// run out. The record of a `FAIL` is left to the caller that owns the reason.
fn activate_scheme(
    native: &NativeCore,
    scheme: &PowerGuid,
    cancellation: &CancellationToken,
    repaired: u32,
) -> io::Result<Activated> {
    let mut read_back: Option<PowerGuid> = None;
    for attempt in 1..=ACTIVATION_ATTEMPTS {
        if cancellation.is_cancelled() {
            record(&format!("FAIL guid={scheme} reason=cancelled"))?;
            return Ok(Activated::Refused(EXIT_SETTING_FAILED));
        }
        request_activation(native, scheme);
        // A scheme Windows refuses to report is a broken verification, not a
        // wrong plan: the record has to say which of the two the operator sees.
        match native.get_active_power_scheme() {
            Ok(Some(active)) if active == *scheme => {
                record(&format!(
                    "OK guid={scheme} repaired={repaired} attempt={attempt}"
                ))?;
                return Ok(Activated::Confirmed);
            }
            Ok(other) => read_back = other,
            Err(error) => {
                record(&format!("FAIL guid={scheme} reason=active-read-failed"))?;
                logging::error(
                    "power-guard",
                    format!("Čtení aktivního plánu selhalo guid={scheme}"),
                    Some(&error),
                );
                return Ok(Activated::Refused(EXIT_ACTIVE_MISMATCH));
            }
        }
        if !retry_allowed(cancellation, attempt) {
            record(&format!("FAIL guid={scheme} reason=cancelled"))?;
            return Ok(Activated::Refused(EXIT_SETTING_FAILED));
        }
    }
    Ok(Activated::Mismatch(read_back))
}

enum Outcome {
    Already,
    Repaired,
    Failed,
}

fn ensure_setting(
    native: &NativeCore,
    scheme: &PowerGuid,
    subgroup: &PowerGuid,
    setting: &PowerGuid,
    label: &str,
    desired: u32,
) -> io::Result<Outcome> {
    // Explicit override first: a plan can state the value the guard wants
    // without the effective read ever being consulted, and writing it again
    // would count as a repair that changed nothing.
    if explicit_ac_value(scheme, subgroup, setting)? == Some(desired) {
        return Ok(Outcome::Already);
    }
    // Then the effective value, which is what the user actually experiences.
    if native.read_ac_power_value(scheme, subgroup, setting)? == Some(desired) {
        return Ok(Outcome::Already);
    }

    let code = native.write_ac_power_value(scheme, subgroup, setting, desired)?;
    if code != 0 {
        record(&format!(
            "FAIL guid={scheme} setting={label} desired={desired} code={code}"
        ))?;
        return Ok(Outcome::Failed);
    }
    if explicit_ac_value(scheme, subgroup, setting)? == Some(desired) {
        record(&format!(
            "REPAIR guid={scheme} setting={label} value={desired}"
        ))?;
        return Ok(Outcome::Repaired);
    }
    record(&format!(
        "FAIL guid={scheme} setting={label} desired={desired} reason=readback-mismatch"
    ))?;
    Ok(Outcome::Failed)
}

/// The plan's own `ACSettingIndex`, read from the registry the power subsystem
/// writes. `None` means the plan inherits, which is not the same as a value.
fn explicit_ac_value(
    scheme: &PowerGuid,
    subgroup: &PowerGuid,
    setting: &PowerGuid,
) -> io::Result<Option<u32>> {
    let key_name = format!(r"{POWER_SCHEMES_ROOT}\{scheme}\{subgroup}\{setting}");
    let key_name: Vec<u16> = key_name.encode_utf16().chain(Some(0)).collect();
    let value_name: Vec<u16> = "ACSettingIndex".encode_utf16().chain(Some(0)).collect();
    let mut key = HKEY::default();
    // SAFETY: Oba řetězce zůstávají platní po dobu volání a `key` je výstupní
    // handle RegOpenKeyExW, který tento úsek uzavře na cestě bez větve.
    let status = unsafe {
        RegOpenKeyExW(
            HKEY_LOCAL_MACHINE,
            PCWSTR(key_name.as_ptr()),
            Some(0),
            KEY_READ | KEY_WOW64_64KEY,
            &mut key,
        )
    };
    if status != ERROR_SUCCESS {
        // Jedině „klíč neexistuje" znamená, že plán override nemá a dědí.
        // Odepřený přístup nebo jiná chyba registru se „děděním" tvářit nesmí:
        // volající by na základě nich zapsal explicitní override, který plán
        // nikdy neměl, a pak ho označil za opravu.
        if status == ERROR_FILE_NOT_FOUND {
            return Ok(None);
        }
        return Err(io::Error::other(format!(
            "RegOpenKeyExW vrátil 0x{:08X} pro {subgroup}\\{setting}",
            status.0
        )));
    }
    let mut bytes = [0_u8; 4];
    let mut kind = REG_VALUE_TYPE::default();
    let mut size = bytes.len() as u32;
    // SAFETY: `key` je právě otevřený handle, buffer má velikost `size` a oba
    // výstupy žijí po celé volání.
    let status = unsafe {
        RegQueryValueExW(
            key,
            PCWSTR(value_name.as_ptr()),
            None,
            Some(&mut kind),
            Some(bytes.as_mut_ptr()),
            Some(&mut size),
        )
    };
    // SAFETY: Handle patří tomuto otevření a dál se nepoužívá; zavření se nesmí
    // stát jedinou cestou ven, proto následuje až po přečtení `status`.
    let _ = unsafe { RegCloseKey(key) };
    if status != ERROR_SUCCESS {
        if status == ERROR_FILE_NOT_FOUND {
            return Ok(None);
        }
        return Err(io::Error::other(format!(
            "RegQueryValueExW vrátil 0x{:08X} pro {subgroup}\\{setting}",
            status.0
        )));
    }
    if kind.0 != REG_DWORD.0 || size != 4 {
        // Hodnota jiného typu nebo délky se nedá porovnat, tedy ani prohlásit,
        // že plán má správně. Tiché „dědí" by vedlo ke zbytečnému přepisu.
        return Err(io::Error::other(format!(
            "ACSettingIndex má typ {} a délku {size}, očekáván REG_DWORD o 4 bajtech",
            kind.0
        )));
    }
    Ok(Some(u32::from_le_bytes(bytes)))
}

fn cancelled() -> io::Error {
    io::Error::new(io::ErrorKind::Interrupted, "Power plan guard zrušen")
}

#[cfg(test)]
mod tests {
    use super::*;

    fn units(text: &str) -> Vec<String> {
        text.split(' ').map(str::to_owned).collect()
    }

    #[test]
    fn every_setting_guid_parses_and_labels_are_unique() {
        let mut labels: Vec<&str> = SETTINGS.iter().map(|setting| setting.label).collect();
        let unique = labels.len();
        labels.sort_unstable();
        labels.dedup();
        assert_eq!(labels.len(), unique, "guard štítky se opakují");
        assert_eq!(SETTINGS.len(), 19);
        // Čtyři chráněné `Never` časovače musí zůstat před náběhovou dobou:
        // smyčka se při prvním odmítnutí zastaví a nesmí se stát, že by selhání
        // novější položky zabránilo zápisu požadovaného stavu.
        let order: Vec<&str> = SETTINGS.iter().map(|setting| setting.label).collect();
        let last_never = order
            .iter()
            .rposition(|label| matches!(*label, "disk" | "display" | "sleep" | "hibernate"))
            .expect("časovače Never jsou v tabulce");
        let first_ramp = order
            .iter()
            .position(|label| *label == "perf-inc-time")
            .expect("náběhová doba je v tabulce");
        assert!(
            last_never < first_ramp,
            "náběhová doba předchází chráněné časovače: {order:?}"
        );
        for setting in SETTINGS {
            assert!(
                PowerGuid::parse(setting.subgroup).is_ok(),
                "{}",
                setting.label
            );
            assert!(PowerGuid::parse(setting.guid).is_ok(), "{}", setting.label);
        }
    }

    #[test]
    fn a_broken_table_entry_names_the_guid_it_could_not_read() {
        let broken_guid = Setting {
            subgroup: CPU_SUBGROUP,
            guid: "not-a-guid",
            label: "probe",
            source: Source::Fixed(5),
        };
        assert_eq!(
            decode_setting(&broken_guid).err(),
            Some("invalid-setting-guid")
        );
        let broken_subgroup = Setting {
            subgroup: "nope",
            guid: SETTINGS[0].guid,
            label: "probe",
            source: Source::Fixed(5),
        };
        assert_eq!(
            decode_setting(&broken_subgroup).err(),
            Some("invalid-subgroup-guid")
        );
        // A good entry reports the pair the run then writes.
        let (subgroup, guid) = decode_setting(&SETTINGS[0]).expect("tabulka je platná");
        assert_eq!(subgroup, PowerGuid::parse(SETTINGS[0].subgroup).unwrap());
        assert_eq!(guid, PowerGuid::parse(SETTINGS[0].guid).unwrap());
    }

    #[test]
    fn the_wait_before_a_retry_is_skipped_after_the_last_attempt() {
        let cancellation = CancellationToken::new();
        // No successor means no sleep, even on a live token.
        assert!(retry_allowed(&cancellation, ACTIVATION_ATTEMPTS));
        // A cancelled token wakes the wait at once instead of paying the delay.
        let cancelled = CancellationToken::new();
        cancelled.cancel();
        assert!(!retry_allowed(&cancelled, 1));
    }

    #[test]
    fn the_request_is_the_six_values_the_task_carries() {
        let scheme = "0edf4e96-2df5-46e6-843d-aca5b93e0861";
        let request =
            parse(&units(&format!("{FLAG} {scheme} 20 10 85 10 20"))).expect("platný požadavek");
        assert_eq!(request.epp, 20);
        assert_eq!(request.core_min, 10);
        assert_eq!(request.perf_check, 20);
        assert_eq!(request.desired(Source::Fixed(5)), 5);

        // Missing, extra, signed, non-decimal or malformed values are refused.
        assert!(parse(&units(&format!("{FLAG} {scheme} 20 10 85 10"))).is_none());
        assert!(parse(&units(&format!("{FLAG} {scheme} 20 10 85 10 20 30"))).is_none());
        assert!(parse(&units(&format!("{FLAG} {scheme} +20 10 85 10 20"))).is_none());
        assert!(parse(&units(&format!("{FLAG} {scheme} 101 10 85 10 20"))).is_none());
        assert!(parse(&units(&format!("{FLAG} {scheme} 20 101 85 10 20"))).is_none());
        assert!(parse(&units(&format!("{FLAG} {scheme} 20 10 101 10 20"))).is_none());
        assert!(parse(&units(&format!("{FLAG} {scheme} 20 10 85 101 20"))).is_none());
        // The interval is milliseconds, not a percentage, so 100 is legal there.
        assert_eq!(
            parse(&units(&format!("{FLAG} {scheme} 20 10 85 10 100")))
                .expect("interval nad 100 ms je platný")
                .perf_check,
            100
        );
        assert!(parse(&units(&format!("{FLAG} {scheme} 20 10 85 10 x"))).is_none());
        assert!(parse(&units(&format!(
            "{FLAG} 0edf4e96-2df5-46e6-843d-aca5b93e08"
        )))
        .is_none());
        assert!(parse(&units(&format!("--other {FLAG} x"))).is_none());
        assert!(parse(&units(FLAG)).is_none());
    }
}
