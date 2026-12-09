use std::io;
use std::time::Duration;

use super::journal::{acquire_ownership, load_ownership, ownership_key, save_ownership};
use super::restore::restore_core;
use super::state::{
    activate_scheme, active_spanky_scheme, is_manual_override_with_base, is_suppressed_released,
    read_ac_setting, set_verified_power,
};
use super::{
    BOOST_SETTING, CORE_PARK_MIN_SETTING, EPP_SETTING, PERF_CHECK_SETTING, PERF_DEC_TIME_SETTING,
    PERF_INC_THRESHOLD_SETTING,
};
use crate::adaptive_power::profile::{AdaptivePowerProfile, AdaptiveRampTargets};
use crate::adaptive_power_types::{OwnershipRecord, PowerGuid};
use crate::cancel::{CancellationToken, Cancelled};
use crate::logging;
use crate::native::NativeCore;

pub(super) fn mutate_setting(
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

pub(in crate::adaptive_power) fn apply_mode(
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

pub(in crate::adaptive_power) fn ensure_base_settings(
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
