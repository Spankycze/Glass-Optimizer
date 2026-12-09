use std::collections::BTreeSet;
use std::io;

use super::journal::{acquire_ownership, load_ownership, save_ownership};
use super::state::{activate_scheme, active_spanky_scheme, read_ac_setting, set_verified_power};
use crate::adaptive_power_types::{OwnershipJournal, OwnershipRecord, PowerGuid};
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
    let keys = managed_keys(&rows);
    let total = keys.len();
    let mut changed_schemes = BTreeSet::new();
    let mut failures = RestoreFailures::default();
    for key in keys {
        cancellation
            .run(|| ())
            .map_err(|_| io::Error::new(io::ErrorKind::Interrupted, Cancelled))?;
        let Some(mut row) = rows.get(&key).cloned() else {
            continue;
        };
        match restore_row(native, &key, &mut row) {
            Ok(Some(scheme)) => {
                changed_schemes.insert(scheme.to_string());
            }
            Ok(None) => {}
            Err(error) => {
                note_row_failure(&mut failures, &key, error);
                continue;
            }
        }
        commit_row(&mut rows, &key, row, &mut failures);
    }
    let activation_error = reactivate_schemes(native, &changed_schemes)?;
    failures.finish(total, activation_error)
}

/// The keys the journal marks as held by the AI runtime, in journal order.
pub(super) fn managed_keys(rows: &OwnershipJournal) -> Vec<String> {
    rows.iter()
        .filter(|(_, row)| row.managed)
        .map(|(key, _)| key.clone())
        .collect()
}

/// Restores one lever and returns the plan that has to be re-activated, if any.
fn restore_row(
    native: &NativeCore,
    key: &str,
    row: &mut OwnershipRecord,
) -> io::Result<Option<PowerGuid>> {
    // Kanonický identifikátor držíme mimo closure, protože se jmenuje i sada
    // plánů k opětovné aktivaci. Řádek, jehož plán nelze přečíst, zůstává v
    // režimu AI a musí o tom být záznam – jinak je AI vypnutá a páka navždy
    // po ní.
    let Some(scheme) = restore_scheme_id(&row.guid) else {
        logging::error(
            "power",
            format!("AI_POWER_RESTORE_ROW_UNPARSEABLE key={key} ponecháno v režimu AI"),
            None,
        );
        return Ok(None);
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
        return Ok(None);
    };
    match decide_restore(current, row) {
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
            return Ok(Some(scheme));
        }
    }
    Ok(None)
}

fn note_row_failure(failures: &mut RestoreFailures, key: &str, error: io::Error) {
    // Jedna nedostupná páka (smazaný plán, odmítnutý zápis) nesmí nechat zbytek
    // navždy po aplikovaném AI režimu.
    failures.record(error);
    logging::error(
        "power",
        format!("AI_POWER_RESTORE_ROW_FAILED key={key} ponecháno v režimu AI"),
        None,
    );
}

fn commit_row(
    rows: &mut OwnershipJournal,
    key: &str,
    row: OwnershipRecord,
    failures: &mut RestoreFailures,
) {
    rows.insert(key.to_string(), row);
    if let Err(error) = save_ownership(rows) {
        failures.record(error);
        // Bez značky by řádek zůstal držený a součet `failed/total` by nesl
        // pouze text první chyby z jiné páky – klíč by se nikam nedostal a
        // obnovu pak nelze dohledat.
        logging::error(
            "power",
            format!("AI_POWER_RESTORE_JOURNAL_WRITE_FAILED key={key} ponecháno v režimu AI"),
            None,
        );
    }
}

/// Re-activates the plan the runtime left behind; an activation failure is
/// reported beside the lever failures instead of replacing them.
fn reactivate_schemes(
    native: &NativeCore,
    changed_schemes: &BTreeSet<String>,
) -> io::Result<Option<io::Error>> {
    let Some(active) = active_spanky_scheme(native)? else {
        return Ok(None);
    };
    if !changed_schemes.contains(&active.to_string()) {
        return Ok(None);
    }
    match activate_scheme(native, &active) {
        Ok(()) => Ok(None),
        Err(error) => {
            logging::error(
                "power",
                format!("AI_POWER_RESTORE_ACTIVATE_FAILED scheme={active} ponecháno v režimu AI"),
                None,
            );
            Ok(Some(error))
        }
    }
}

/// Collects the per-lever failures the summary reports.
#[derive(Default)]
pub(super) struct RestoreFailures {
    failed: usize,
    first: Option<io::Error>,
}

impl RestoreFailures {
    pub(super) fn record(&mut self, error: io::Error) {
        self.failed += 1;
        if self.first.is_none() {
            self.first = Some(error);
        }
    }

    // Nezdařená opětovná aktivace se nesmí vrátit přes `?`: vynechala by součet
    // `failed/total` i text první pákové chyby, takže volající viděl jedinou
    // příčinu místo pěti a nevěděl, že obnova byla neúplná.
    pub(super) fn finish(
        self,
        total: usize,
        activation_error: Option<io::Error>,
    ) -> io::Result<()> {
        if let Some(error) = self.first {
            let activation = activation_error
                .map(|extra| format!("; opětovná aktivace plánu selhala: {extra}"))
                .unwrap_or_default();
            return Err(io::Error::new(
                error.kind(),
                format!(
                    "Obnova AI pák je neúplná ({}/{total}): {error}{activation}",
                    self.failed
                ),
            ));
        }
        match activation_error {
            Some(error) => Err(error),
            None => Ok(()),
        }
    }
}

pub(in crate::adaptive_power) fn restore_all(
    native: &NativeCore,
    cancellation: &CancellationToken,
) -> io::Result<()> {
    let _guard = acquire_ownership(cancellation)?;
    restore_core(native, cancellation)
}
