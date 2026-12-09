use std::collections::BTreeSet;
use std::io;

use super::journal::{acquire_ownership, load_ownership, save_ownership};
use super::state::{activate_scheme, active_spanky_scheme, read_ac_setting, set_verified_power};
use crate::adaptive_power_types::{OwnershipRecord, PowerGuid};
use crate::cancel::{CancellationToken, Cancelled};
use crate::logging;
use crate::native::NativeCore;

/// Rozhodnutí pro jednu páku po přečtení živé hodnoty. `restore_core` musí
/// umět selhání jedné páky izolovat, proto je rozhodnutí čisté a bez I/O.
#[derive(PartialEq, Eq, Debug)]
pub(super) enum RestoreDecision {
    Release,
    Suppress,
    WriteOriginal,
}

pub(super) fn decide_restore(current: i32, row: &OwnershipRecord) -> RestoreDecision {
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
pub(super) fn restore_scheme_id(stored: &str) -> Option<PowerGuid> {
    PowerGuid::parse(stored).ok()
}

pub(super) fn restore_core(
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

pub(in crate::adaptive_power) fn restore_all(
    native: &NativeCore,
    cancellation: &CancellationToken,
) -> io::Result<()> {
    let _guard = acquire_ownership(cancellation)?;
    restore_core(native, cancellation)
}
