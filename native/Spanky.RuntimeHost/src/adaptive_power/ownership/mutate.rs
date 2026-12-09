use std::io;

use crate::adaptive_power_types::{OwnershipRecord, PowerGuid};
use crate::logging;
use crate::native::NativeCore;

use super::*;

pub(crate) fn set_verified_power(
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

pub(crate) fn activate_scheme(native: &NativeCore, scheme: &PowerGuid) -> io::Result<()> {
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
pub(crate) fn back_on_plan_base(current: i32, row: &OwnershipRecord) -> bool {
    current == row.original && current != row.applied
}

/// Ruční zásah je hodnota, kterou AI nezapsala a kterou nevrátil ani základ
/// plánu. Automatická EPP páka se posuzuje zvlášť: tu režim přepíná průběžně
/// a cizí hodnota na ní znamená jen to, že ji někdo jiný drží.
pub(crate) fn is_manual_override(
    current: i32,
    row: &OwnershipRecord,
    autonomous_epp: bool,
) -> bool {
    !autonomous_epp && current != row.applied && !back_on_plan_base(current, row)
}

pub(crate) fn is_manual_override_with_base(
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

pub(crate) fn is_suppressed_released(
    current: i32,
    row: &OwnershipRecord,
    known_plan_base: Option<i32>,
) -> bool {
    back_on_plan_base(current, row)
        || current == row.original
        || known_plan_base.is_some_and(|base| current == base)
}

pub(crate) fn mutate_setting(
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
    if previous.as_ref().is_some_and(|row| row.suppressed) && !autonomous_epp && !released_to_base {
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
                format!(
                    "AI_POWER_ROLLBACK_FAILED key={key} deník={}",
                    match &journal {
                        Ok(()) => "zapsan".to_string(),
                        Err(journal_error) => format!("nezapsan: {journal_error}"),
                    }
                ),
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
