use std::collections::BTreeSet;
use std::io;
use std::time::Duration;

use super::super::profile::{AdaptivePowerProfile, AdaptiveRampTargets};
use crate::adaptive_power_types::{OwnershipRecord, PowerGuid};
use crate::cancel::{CancellationToken, Cancelled};
use crate::logging;
use crate::native::NativeCore;

use super::*;

/// Rozhodnutí pro jednu páku po přečtení živé hodnoty. `restore_core` musí
/// umět selhání jedné páky izolovat, proto je rozhodnutí čisté a bez I/O.
#[derive(PartialEq, Eq, Debug)]
pub(crate) enum RestoreDecision {
    Release,
    Suppress,
    WriteOriginal,
}

pub(crate) fn decide_restore(current: i32, row: &OwnershipRecord) -> RestoreDecision {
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
pub(crate) fn restore_scheme_id(stored: &str) -> Option<PowerGuid> {
    PowerGuid::parse(stored).ok()
}

pub(crate) fn restore_core(
    native: &NativeCore,
    cancellation: &CancellationToken,
) -> io::Result<()> {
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

pub(crate) fn restore_all(native: &NativeCore, cancellation: &CancellationToken) -> io::Result<()> {
    let _guard = acquire_ownership(cancellation)?;
    restore_core(native, cancellation)
}

pub(crate) fn apply_mode(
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
pub(crate) enum BaseTarget {
    Fixed(i32),
    CoreMin,
    DecPolicy,
    DecThreshold,
    IncThreshold,
    PerfCheck,
    DecTime,
}

pub(crate) fn ensure_base_settings(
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
