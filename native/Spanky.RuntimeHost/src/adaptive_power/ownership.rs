use std::collections::BTreeSet;
use std::fs;
use std::io;
use std::sync::atomic::{AtomicBool, Ordering};
use std::time::Duration;

use super::profile::{AdaptivePowerProfile, AdaptiveRampTargets};
use crate::adaptive_power_types::{OwnershipJournal, OwnershipRecord, PowerGuid};
use crate::atomic_file;
use crate::cancel::{CancellationToken, Cancelled};
use crate::logging;
use crate::native::NativeCore;
use crate::paths;
use crate::sync::{self, PathFileGuard};

pub(super) const CPU_SUBGROUP: &str = "54533251-82be-4824-96c1-47b60b740d00";
pub(super) const EPP_SETTING: &str = "36687f9e-e3a5-4dbf-b1dc-15eb381c6863";
pub(super) const BOOST_SETTING: &str = "be337238-0d82-4146-a960-4f3749d470c7";
/// Práh, od kterého Windows začínají zvyšovat takt, a délka kroku, v němž se
/// zatížení přepočítává. Spolu s dobou držení taktu tvoří náběhovou rampu.
pub(super) const PERF_INC_THRESHOLD_SETTING: &str = "06cadf0e-64ed-448a-8927-ce7bf90eb35d";
pub(super) const PERF_CHECK_SETTING: &str = "4d2b0152-7d5c-498b-88e2-34345392a2c5";
/// Počet po za sebou jdoucích krocích pod poklesovým prahem, než se takt skutečně
/// sníží. Windows ho udávají v násobcích `PERF_CHECK_SETTING`, ne v milisekundách.
pub(super) const PERF_DEC_TIME_SETTING: &str = "d8edeb9b-95cf-4f95-a73c-b061973693c8";
pub(super) const CORE_PARK_MIN_SETTING: &str = "0cc5b647-c1df-4637-891a-dec35c318583";
pub(super) const MAX_OWNERSHIP_BYTES: u64 = 4 * 1024 * 1024;

fn ownership_path() -> std::path::PathBuf {
    paths::program_data_root().join("ai-power-ownership.json")
}

fn acquire_ownership(cancellation: &CancellationToken) -> io::Result<PathFileGuard> {
    sync::acquire_path_file_lock(&ownership_path(), cancellation)?
        .ok_or_else(|| io::Error::new(io::ErrorKind::Interrupted, Cancelled))
}

/// Hodnota mimo rozsah `i32` se navenek tváří jako absence, ale důsledek je
/// jiný: páku nikdo neovládl a v deníku se nikdy neobjeví. Značka je jen na
/// hraně přechodu, aby trvale neošetřitelná položka neopakovala text každý
/// druhý tick.
static OUT_OF_RANGE_REPORTED: AtomicBool = AtomicBool::new(false);

pub(super) fn read_ac_setting(
    native: &NativeCore,
    scheme: &PowerGuid,
    setting: &str,
) -> io::Result<Option<i32>> {
    let subgroup = PowerGuid::parse(CPU_SUBGROUP)?;
    let setting = PowerGuid::parse(setting)?;
    let Some(value) = native.read_ac_power_value(scheme, &subgroup, &setting)? else {
        OUT_OF_RANGE_REPORTED.store(false, Ordering::Relaxed);
        return Ok(None);
    };
    match i32::try_from(value) {
        Ok(read) => {
            OUT_OF_RANGE_REPORTED.store(false, Ordering::Relaxed);
            Ok(Some(read))
        }
        Err(_) => {
            if OUT_OF_RANGE_REPORTED
                .compare_exchange(false, true, Ordering::Relaxed, Ordering::Relaxed)
                .is_ok()
            {
                logging::error(
                    "power",
                    format!("AI_POWER_SETTING_OUT_OF_RANGE setting={setting} hodnota=0x{value:08X}"),
                    None,
                );
            }
            Ok(None)
        }
    }
}

/// Chyba čtení aktivního plánu se navenek chová jako „není náš“, ale pro
/// deset volajících je to jiná příčina. Značka se proto tiskne jen na
/// hraně přechodu: trvalé odmítnutí přístupu by jinak zaplavilo kanál v
/// každém druhém ticku.
static ACTIVE_SCHEME_FAULT_REPORTED: AtomicBool = AtomicBool::new(false);

fn report_active_scheme_fault(stage: &str, error: &io::Error) {
    if ACTIVE_SCHEME_FAULT_REPORTED
        .compare_exchange(false, true, Ordering::Relaxed, Ordering::Relaxed)
        .is_ok()
    {
        logging::error(
            "power",
            format!("AI_POWER_ACTIVE_SCHEME_UNREADABLE stage={stage} {error}"),
            None,
        );
    }
}

pub(super) fn active_spanky_scheme(native: &NativeCore) -> io::Result<Option<PowerGuid>> {
    let scheme = match native.get_active_power_scheme() {
        Ok(Some(scheme)) => scheme,
        Ok(None) => return Ok(None),
        Err(error) => {
            report_active_scheme_fault("scheme", &error);
            return Ok(None);
        }
    };
    let name = match native.get_active_power_scheme_name() {
        Ok(Some(name)) => name,
        Ok(None) => return Ok(None),
        Err(error) => {
            report_active_scheme_fault("name", &error);
            return Ok(None);
        }
    };
    ACTIVE_SCHEME_FAULT_REPORTED.store(false, Ordering::Relaxed);
    Ok(name
        .to_lowercase()
        .contains("spankyho performance")
        .then_some(scheme))
}

fn ownership_key(scheme: &PowerGuid, setting: &str) -> String {
    format!(
        "{}|{}",
        scheme.to_string().to_ascii_lowercase(),
        setting.to_ascii_lowercase()
    )
}

fn load_ownership() -> io::Result<OwnershipJournal> {
    let path = ownership_path();
    // Limit se kontroluje před čtením: bez toho si celý obsah bez ohledu na
    // velikost natáhne do paměti a teprve pak se zamítne.
    let declared_len = match fs::metadata(&path) {
        Ok(meta) => meta.len(),
        Err(error) if error.kind() == io::ErrorKind::NotFound => return Ok(OwnershipJournal::new()),
        Err(error) => return Err(error),
    };
    if declared_len > MAX_OWNERSHIP_BYTES {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            "AI power ownership snapshot překračuje limit",
        ));
    }
    let bytes = match fs::read(&path) {
        Ok(bytes) => bytes,
        Err(error) if error.kind() == io::ErrorKind::NotFound => return Ok(OwnershipJournal::new()),
        Err(error) => return Err(error),
    };
    if bytes.len() as u64 > MAX_OWNERSHIP_BYTES {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            "AI power ownership snapshot překračuje limit",
        ));
    }
    let loaded: OwnershipJournal = serde_json::from_slice(&bytes)
        .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))?;
    let mut rows = OwnershipJournal::new();
    for (key, row) in loaded {
        if rows.insert(key.to_ascii_lowercase(), row).is_some() {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "AI power ownership snapshot obsahuje duplicitní GUID klíč",
            ));
        }
    }
    Ok(rows)
}

pub(super) fn is_setting_suppressed(scheme: &PowerGuid, setting: &str) -> io::Result<bool> {
    let key = ownership_key(scheme, setting);
    Ok(load_ownership()?
        .get(&key)
        .is_some_and(|row| row.suppressed))
}

fn save_ownership(rows: &OwnershipJournal) -> io::Result<()> {
    let bytes = serde_json::to_vec(rows)
        .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))?;
    atomic_file::write_bytes_atomic(&ownership_path(), &bytes)
}

fn set_verified_power(
    native: &NativeCore,
    scheme: &PowerGuid,
    setting: &str,
    value: i32,
) -> io::Result<()> {
    if value < 0 {
        return Err(io::Error::new(
            io::ErrorKind::InvalidInput,
            "Záporná AC power hodnota",
        ));
    }
    let subgroup = PowerGuid::parse(CPU_SUBGROUP)?;
    let setting_guid = PowerGuid::parse(setting)?;
    let code = native.write_ac_power_value(scheme, &subgroup, &setting_guid, value as u32)?;
    if code != 0 {
        return Err(io::Error::other(format!(
            "AI power write selhal: {setting} code={code}"
        )));
    }
    if read_ac_setting(native, scheme, setting)? != Some(value) {
        return Err(io::Error::other(format!(
            "AI power read-back nepotvrdil hodnotu: {setting}={value}"
        )));
    }
    Ok(())
}

fn activate_scheme(native: &NativeCore, scheme: &PowerGuid) -> io::Result<()> {
    let code = native.set_active_power_scheme(scheme)?;
    if code != 0 {
        return Err(io::Error::other(format!(
            "Aktivace power plánu selhala kódem {code}"
        )));
    }
    if native.get_active_power_scheme()? != Some(*scheme) {
        return Err(io::Error::other(
            "Aktivní power plán neodpovídá očekávanému GUID",
        ));
    }
    Ok(())
}

/// Zda hodnota najela zpět na základ plánu, tedy na to, co v plánu bylo
/// dřív, než sáhla AI. `power-plan-guard` přesně tuto hodnotu vrací pokaždé,
/// kdy plán opravuje při startu nebo přihlášení; `restore_all` ji vrací při
/// vypínání. Pokud by se to považovalo za ruční zásah, AI by se po každém
/// restartu Windows trvale vypnula sama.
fn back_on_plan_base(current: i32, row: &OwnershipRecord) -> bool {
    current == row.original && current != row.applied
}

/// Ruční zásah je hodnota, kterou AI nezapsala a kterou nevrátil ani základ
/// plánu. Automatická EPP páka se posuzuje zvlášť: tu režim přepíná průběžně
/// a cizí hodnota na ní znamená jen to, že ji někdo jiný drží.
fn is_manual_override(current: i32, row: &OwnershipRecord, autonomous_epp: bool) -> bool {
    !autonomous_epp && current != row.applied && !back_on_plan_base(current, row)
}

fn is_manual_override_with_base(
    current: i32,
    row: &OwnershipRecord,
    autonomous_epp: bool,
    known_plan_base: Option<i32>,
) -> bool {
    if known_plan_base.is_some_and(|base| current == base) {
        return false;
    }
    is_manual_override(current, row, autonomous_epp)
}

fn is_suppressed_released(
    current: i32,
    row: &OwnershipRecord,
    known_plan_base: Option<i32>,
) -> bool {
    back_on_plan_base(current, row)
        || current == row.original
        || known_plan_base.is_some_and(|base| current == base)
}

fn mutate_setting(
    native: &NativeCore,
    scheme: &PowerGuid,
    setting: &str,
    value: i32,
    autonomous_epp: bool,
    known_plan_base: Option<i32>,
) -> io::Result<bool> {
    let Some(current) = read_ac_setting(native, scheme, setting)? else {
        return Ok(false);
    };
    let mut rows = load_ownership()?;
    let key = ownership_key(scheme, setting);
    let previous = rows.get(&key).cloned();
    let autonomous_epp = autonomous_epp && setting.eq_ignore_ascii_case(EPP_SETTING);
    let released_to_base = previous
        .as_ref()
        .is_some_and(|row| is_suppressed_released(current, row, known_plan_base));
    if previous.as_ref().is_some_and(|row| row.suppressed)
        && !autonomous_epp
        && !released_to_base
    {
        return Ok(false);
    }
    if let Some(mut row) = previous.clone().filter(|row| {
        row.managed && is_manual_override_with_base(current, row, autonomous_epp, known_plan_base)
    }) {
        row.managed = false;
        row.suppressed = true;
        rows.insert(key.clone(), row);
        save_ownership(&rows)?;
        // `error`, ne `info`: `power` je horký modul a v produkčním režimu se
        // jeho INFO zahazuje. Trvalé vypnutí páky přitom musí být vidět –
        // bez toho se AI odmlčí a navenek vypadá, že jen nic nemusí měnit.
        logging::error(
            "power",
            format!("AI_POWER_MANUAL_OVERRIDE suppressed {key}"),
            None,
        );
        return Ok(false);
    }
    if current == value {
        return Ok(false);
    }
    let original = native.power_ownership_original(
        previous.as_ref().is_some_and(|row| row.managed),
        previous.as_ref().map_or(0, |row| row.applied),
        previous.as_ref().map_or(0, |row| row.original),
        current,
        autonomous_epp,
    )?;
    rows.insert(
        key.clone(),
        OwnershipRecord {
            guid: scheme.to_string(),
            setting: setting.to_owned(),
            original,
            applied: value,
            managed: true,
            suppressed: false,
        },
    );
    // Původní hodnota musí být trvale uložená před každým zápisem.
    save_ownership(&rows)?;
    if let Err(error) = set_verified_power(native, scheme, setting, value) {
        let rollback = set_verified_power(native, scheme, setting, current);
        if let Some(row) = previous {
            rows.insert(key.clone(), row);
        } else {
            rows.remove(&key);
        }
        let journal = save_ownership(&rows);
        if let Err(rollback_error) = rollback {
            // Deník se vrátil na původní záznam, ale živá hodnota ne. Příští
            // `decide_restore` z toho odvodí cizí zásah, takže bez této značky
            // by se vlastní nezdařený rollback tvářil jako zásah uživatele.
            logging::error(
                "power",
                format!("AI_POWER_ROLLBACK_FAILED key={key} deník={}", match &journal {
                    Ok(()) => "zapsan".to_string(),
                    Err(journal_error) => format!("nezapsan: {journal_error}"),
                }),
                None,
            );
            return Err(match journal {
                Ok(()) => io::Error::new(
                    error.kind(),
                    format!("{error}; rollback selhal: {rollback_error}"),
                ),
                Err(journal_error) => io::Error::new(
                    error.kind(),
                    format!("{error}; rollback selhal: {rollback_error}; deník: {journal_error}"),
                ),
            });
        }
        journal?;
        return Err(error);
    }
    Ok(true)
}

/// Rozhodnutí pro jednu páku po přečtení živé hodnoty. `restore_core` musí
/// umět selhání jedné páky izolovat, proto je rozhodnutí čisté a bez I/O.
#[derive(PartialEq, Eq, Debug)]
enum RestoreDecision {
    Release,
    Suppress,
    WriteOriginal,
}

fn decide_restore(current: i32, row: &OwnershipRecord) -> RestoreDecision {
    if current == row.original {
        RestoreDecision::Release
    } else if current != row.applied {
        RestoreDecision::Suppress
    } else {
        RestoreDecision::WriteOriginal
    }
}

/// Plán, do kterého se má po obnově vracet aktivace. Syrový řetězec ze souboru
/// se pro to použít nedá: `Display` kanonizuje velikost písmen, takže by uložení
/// `GUID{...}` nebo `A1B2…` nikdy neodpovědělo `active.to_string()`.
fn restore_scheme_id(stored: &str) -> Option<PowerGuid> {
    PowerGuid::parse(stored).ok()
}

fn restore_core(native: &NativeCore, cancellation: &CancellationToken) -> io::Result<()> {
    let mut rows = load_ownership()?;
    let keys = rows
        .iter()
        .filter(|(_, row)| row.managed)
        .map(|(key, _)| key.clone())
        .collect::<Vec<_>>();
    let total = keys.len();
    let mut changed_schemes = BTreeSet::new();
    let mut failed = 0_usize;
    let mut first_error: Option<io::Error> = None;
    for key in keys {
        cancellation
            .run(|| ())
            .map_err(|_| io::Error::new(io::ErrorKind::Interrupted, Cancelled))?;
        let Some(mut row) = rows.get(&key).cloned() else {
            continue;
        };
        // Kanonický identifikátor držíme mimo closure, protože se jmenuje i sada
        // plánů k opětovné aktivaci. Řádek, jehož plán nelze přečíst, zůstává v
        // režimu AI a musí o tom být záznam – jinak je AI vypnutá a páka navždy
        // po ní.
        let scheme = restore_scheme_id(&row.guid);
        if scheme.is_none() {
            logging::error(
                "power",
                format!("AI_POWER_RESTORE_ROW_UNPARSEABLE key={key} ponecháno v režimu AI"),
                None,
            );
        }
        let step: io::Result<bool> = (|| {
            let Some(scheme) = scheme else {
                return Ok(false);
            };
            let Some(current) = read_ac_setting(native, &scheme, &row.setting)? else {
                // Hodnota nebo plán fyzicky neexistují (uživatel je smazal), takže
                // se nemá do čeho vracet. Páka zůstává vedená jako držená a bez
                // záznamu by byla nevysvětlitelná – proto marker, ne změna sémantiky.
                logging::error(
                    "power",
                    format!("AI_POWER_RESTORE_ROW_UNREADABLE key={key} ponecháno v režimu AI"),
                    None,
                );
                return Ok(false);
            };
            match decide_restore(current, &row) {
                RestoreDecision::Release => row.managed = false,
                RestoreDecision::Suppress => {
                    row.managed = false;
                    row.suppressed = true;
                    logging::error(
                        "power",
                        format!("AI_POWER_MANUAL_OVERRIDE suppressed {key}"),
                        None,
                    );
                }
                RestoreDecision::WriteOriginal => {
                    set_verified_power(native, &scheme, &row.setting, row.original)?;
                    row.managed = false;
                    return Ok(true);
                }
            }
            Ok(false)
        })();
        let changed = match step {
            Ok(changed) => changed,
            Err(error) => {
                // Jedna nedostupná páka (smazaný plán, odmítnutý zápis) nesmí
                // nechat zbytek navždy po aplikovaném AI režimu.
                failed += 1;
                if first_error.is_none() {
                    first_error = Some(error);
                }
                logging::error(
                    "power",
                    format!("AI_POWER_RESTORE_ROW_FAILED key={key} ponecháno v režimu AI"),
                    None,
                );
                continue;
            }
        };
        if let Some(found) = scheme {
            if changed {
                changed_schemes.insert(found.to_string());
            }
        }
        rows.insert(key.clone(), row);
        if let Err(error) = save_ownership(&rows) {
            failed += 1;
            if first_error.is_none() {
                first_error = Some(error);
            }
            // Bez značky by řádek zůstal držený a součet `failed/total` by
            // nesl pouze text první chyby z jiné páky – klíč by se nikam
            // nedostal a obnovu pak nelze dohledat.
            logging::error(
                "power",
                format!("AI_POWER_RESTORE_JOURNAL_WRITE_FAILED key={key} ponecháno v režimu AI"),
                None,
            );
        }
    }
    // Nezdařená opětovná aktivace se nesmí vrátit přes `?`: vynechala by
    // součet `failed/total` i text první pákové chyby, takže volající viděl
    // jedinou příčinu místo pěti a nevěděl, že obnova byla neúplná.
    let mut activation_error: Option<io::Error> = None;
    if let Some(active) = active_spanky_scheme(native)? {
        if changed_schemes.contains(&active.to_string()) {
            if let Err(error) = activate_scheme(native, &active) {
                logging::error(
                    "power",
                    format!(
                        "AI_POWER_RESTORE_ACTIVATE_FAILED scheme={active} ponecháno v režimu AI"
                    ),
                    None,
                );
                activation_error = Some(error);
            }
        }
    }
    if let Some(error) = first_error {
        let activation = match activation_error {
            Some(extra) => format!("; opětovná aktivace plánu selhala: {extra}"),
            None => String::new(),
        };
        return Err(io::Error::new(
            error.kind(),
            format!("Obnova AI pák je neúplná ({failed}/{total}): {error}{activation}"),
        ));
    }
    if let Some(error) = activation_error {
        return Err(error);
    }
    Ok(())
}

pub(super) fn restore_all(native: &NativeCore, cancellation: &CancellationToken) -> io::Result<()> {
    let _guard = acquire_ownership(cancellation)?;
    restore_core(native, cancellation)
}

pub(super) fn apply_mode(
    native: &NativeCore,
    expected: &PowerGuid,
    epp: i32,
    boost: i32,
    profile: &AdaptivePowerProfile,
    ramp: &AdaptiveRampTargets,
    cancellation: &CancellationToken,
) -> io::Result<bool> {
    let _guard = acquire_ownership(cancellation)?;
    let result = (|| {
        if active_spanky_scheme(native)?.as_ref() != Some(expected) {
            return Ok(false);
        }
        // Všechny páky se musí přepnout v jedné transakci: jinak by režim zůstal
        // polovičně (například krátký kontrolní krok se zpožděným držením taktu =
        // nejrychlejší možný pokles taktu, tedy přesně ta trhanost).
        let changed = mutate_setting(native, expected, EPP_SETTING, epp, true, None)?
            | mutate_setting(native, expected, BOOST_SETTING, boost, false, Some(4))?
            | mutate_setting(
                native,
                expected,
                PERF_INC_THRESHOLD_SETTING,
                ramp.inc_threshold,
                false,
                Some(profile.inc_threshold),
            )?
            | mutate_setting(
                native,
                expected,
                PERF_CHECK_SETTING,
                ramp.perf_check_ms,
                false,
                Some(profile.perf_check_ms),
            )?
            | mutate_setting(
                native,
                expected,
                PERF_DEC_TIME_SETTING,
                ramp.dec_time,
                false,
                Some(3),
            )?
            | mutate_setting(
                native,
                expected,
                CORE_PARK_MIN_SETTING,
                ramp.core_min,
                false,
                Some(profile.core_min),
            )?;
        if !changed {
            return Ok(false);
        }
        if active_spanky_scheme(native)?.as_ref() != Some(expected) {
            return Err(io::Error::other(
                "Aktivní Windows power plán se změnil během AI mutace",
            ));
        }
        activate_scheme(native, expected)?;
        Ok(true)
    })();
    if let Err(error) = result {
        let compensation = cancellation.child_with_timeout(Duration::from_secs(30));
        if let Err(rollback_error) = restore_core(native, &compensation) {
            return Err(io::Error::new(
                error.kind(),
                format!("{error}; kompenzace selhala: {rollback_error}"),
            ));
        }
        return Err(error);
    }
    result
}

/// Odkud self-heal bere cílovou hodnotu. Původně to byl `Option<i32>` plus
/// `unwrap_or(match name …)`, jenže `unwrap_or` vyhodnocuje svůj argument
/// vždy, i když je hodnota `Some` – takže pro každý pevný záznam (`cpu-min`,
/// `cpu-max`, `cppc`, `cpu-idle`, `cooling`, `core-max`, `perf-inc-policy`,
/// `perf-inc-time`) běžel `_ => unreachable!()` a celá adaptivní vrstva
/// skončila panicem v každém ticku. Výčet nechá kompilátoru na výběr ze
/// všech cílů, takže na nepopsanou větev se už nedá dosáhnout.
#[derive(Clone, Copy)]
enum BaseTarget {
    Fixed(i32),
    CoreMin,
    DecPolicy,
    DecThreshold,
    IncThreshold,
    PerfCheck,
    DecTime,
}

pub(super) fn ensure_base_settings(
    native: &NativeCore,
    expected: &PowerGuid,
    profile: &AdaptivePowerProfile,
    ramp: &AdaptiveRampTargets,
    cancellation: &CancellationToken,
) -> io::Result<i32> {
    let _guard = acquire_ownership(cancellation)?;
    if active_spanky_scheme(native)?.as_ref() != Some(expected) {
        return Ok(0);
    }
    let settings: [(&str, BaseTarget, &str); 14] = [
        (
            "893dee8e-2bef-41e0-89c6-b55d0929964c",
            BaseTarget::Fixed(5),
            "cpu-min",
        ),
        (
            "bc5038f7-23e0-4960-96da-33abaf5935ec",
            BaseTarget::Fixed(100),
            "cpu-max",
        ),
        (
            "8baa4a8a-14c6-4451-8e8b-14bdbd197537",
            BaseTarget::Fixed(1),
            "cppc",
        ),
        (
            "5d76a2ca-e8c0-402f-a133-2158492d58ad",
            BaseTarget::Fixed(0),
            "cpu-idle",
        ),
        (
            "94d3a615-a899-4ac5-ae2b-e4d8f634367f",
            BaseTarget::Fixed(1),
            "cooling",
        ),
        (
            "0cc5b647-c1df-4637-891a-dec35c318583",
            BaseTarget::CoreMin,
            "core-min",
        ),
        (
            "ea062031-0e34-4ff1-9b6d-eb1059334028",
            BaseTarget::Fixed(100),
            "core-max",
        ),
        (
            "465e1f50-b610-473a-ab58-00d1077dc418",
            BaseTarget::Fixed(2),
            "perf-inc-policy",
        ),
        (
            "40fbefc7-2e9d-4d25-a185-0cfd8574bac6",
            BaseTarget::DecPolicy,
            "perf-dec-policy",
        ),
        (
            "06cadf0e-64ed-448a-8927-ce7bf90eb35d",
            BaseTarget::IncThreshold,
            "perf-inc-threshold",
        ),
        (
            "12a0ab44-fe28-4fa9-b3bd-4b64f44960a6",
            BaseTarget::DecThreshold,
            "perf-dec-threshold",
        ),
        (
            "4d2b0152-7d5c-498b-88e2-34345392a2c5",
            BaseTarget::PerfCheck,
            "perf-check",
        ),
        (
            "984cf492-3bed-4488-a8f9-4286c97bf5aa",
            BaseTarget::Fixed(1),
            "perf-inc-time",
        ),
        (
            "d8edeb9b-95cf-4f95-a73c-b061973693c8",
            BaseTarget::DecTime,
            "perf-dec-time",
        ),
    ];
    let mut repaired = 0;
    for (setting, target, name) in settings {
        cancellation
            .run(|| ())
            .map_err(|_| io::Error::new(io::ErrorKind::Interrupted, Cancelled))?;
        let (desired, canonical_base) = match target {
            BaseTarget::Fixed(value) => (value, Some(value)),
            BaseTarget::CoreMin => (ramp.core_min, Some(profile.core_min)),
            BaseTarget::DecPolicy => (profile.dec_policy, Some(profile.dec_policy)),
            // Náběhové páky se léčí na cíle aktuálního režimu, ne na základ
            // profilu: jinak by self-heal každých pár minut smazal to, čeho
            // docílilo přepnutí režimu, a roztočil plán mezi dvěma hodnotami.
            BaseTarget::IncThreshold => (ramp.inc_threshold, Some(profile.inc_threshold)),
            BaseTarget::PerfCheck => (ramp.perf_check_ms, Some(profile.perf_check_ms)),
            BaseTarget::DecTime => (ramp.dec_time, Some(3)),
            BaseTarget::DecThreshold => (profile.dec_threshold, Some(profile.dec_threshold)),
        };
        if mutate_setting(native, expected, setting, desired, false, canonical_base)? {
            repaired += 1;
            logging::info(
                "power",
                format!("ADAPTIVE_SELF_HEAL setting={name} value={desired}"),
            );
        }
    }
    if repaired > 0 {
        if active_spanky_scheme(native)?.as_ref() != Some(expected) {
            return Ok(0);
        }
        activate_scheme(native, expected)?;
    }
    Ok(repaired)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn row(original: i32, applied: i32, managed: bool, suppressed: bool) -> OwnershipRecord {
        OwnershipRecord {
            guid: String::new(),
            setting: String::new(),
            original,
            applied,
            managed,
            suppressed,
        }
    }

    #[test]
    fn returning_to_plan_base_is_not_a_manual_override() {
        // Živý tvar deníku: základ plánu 100, AI aplikovala 25. Guard při
        // startu či přihlášení vrací 100 zpět – to není uživatel.
        let recorded = row(100, 25, true, false);
        assert!(back_on_plan_base(100, &recorded));
        assert!(!is_manual_override(100, &recorded, false));
        assert!(!is_manual_override(25, &recorded, false));
        assert!(is_manual_override(50, &recorded, false));
    }

    #[test]
    fn automatic_epp_never_reports_manual_override() {
        let recorded = row(20, 26, true, false);
        assert!(is_manual_override(50, &recorded, false));
        assert!(!is_manual_override(50, &recorded, true));
    }

    #[test]
    fn base_equal_to_applied_value_cannot_disguise_a_foreign_write() {
        // Když se základ a zápis AI rovnají, „návrat na základ“ nedává smysl:
        // cizí hodnota musí zůstat rozpoznána jako zásah.
        let recorded = row(20, 20, true, false);
        assert!(!back_on_plan_base(20, &recorded));
        assert!(is_manual_override(35, &recorded, false));
    }

    #[test]
    fn restore_decision_covers_every_live_journal_shape() {
        // Živé tvary z `ai-power-ownership.json`: návrat na základ, cizí
        // hodnota a stav po AI zápisu, který se musí skutečně zapsat zpět.
        assert_eq!(
            decide_restore(100, &row(100, 25, true, false)),
            RestoreDecision::Release
        );
        assert_eq!(
            decide_restore(50, &row(100, 25, true, false)),
            RestoreDecision::Suppress
        );
        assert_eq!(
            decide_restore(25, &row(100, 25, true, false)),
            RestoreDecision::WriteOriginal
        );
    }

    #[test]
    fn restored_scheme_id_matches_the_active_scheme_text() {
        // Sada pro opětovnou aktivaci se porovnává s `active.to_string()`, takže
        // musí z kanonického tvaru vyjít i základ zapsaný velkými písmeny.
        let upper = "0EDF4E96-2DF5-46E6-843D-ACA5B93E0861";
        let parsed = restore_scheme_id(upper).expect("velké písmeny zůstává GUID");
        assert_eq!(parsed.to_string(), upper.to_lowercase());
        // Tvar s kulatými závorkami, jak tiskne `powercfg`, nelze použít; řádek
        // musí zůstat nedotčený a musí o něm být záznam, ne tichá ztráta.
        assert!(restore_scheme_id(&format!("{{{upper}}}")).is_none());
    }

    #[test]
    fn suppressed_setting_releases_on_original_or_canonical_plan_base_only() {
        // Živý tvar po upgrade 17.271 -> 17.272:
        // CPMINCORES měl Original=100, Applied=100, Suppressed=true; nový základ Zen 2 je 50.
        let core_min = row(100, 100, false, true);
        assert!(is_suppressed_released(100, &core_min, Some(50)));
        assert!(is_suppressed_released(50, &core_min, Some(50)));
        assert!(!is_suppressed_released(77, &core_min, Some(50)));

        // PERFINCTHRESHOLD: Original=12, Applied=10, nový základ 20.
        let inc = row(12, 10, false, true);
        assert!(is_suppressed_released(20, &inc, Some(20)));
        assert!(!is_suppressed_released(45, &inc, Some(20)));

        // Při aktivním řízení nesmí upgrade na kanonický základ spustit falešné potlačení,
        // zatímco ruční hodnota uživatele ano.
        let active_inc = row(12, 10, true, false);
        assert!(!is_manual_override_with_base(20, &active_inc, false, Some(20)));
        assert!(is_manual_override_with_base(45, &active_inc, false, Some(20)));
    }
}
