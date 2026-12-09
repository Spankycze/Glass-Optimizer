use std::io;
use std::sync::atomic::{AtomicBool, Ordering};

use super::CPU_SUBGROUP;
use crate::adaptive_power_types::{OwnershipRecord, PowerGuid};
use crate::logging;
use crate::native::NativeCore;

/// Hodnota mimo rozsah `i32` se navenek tváří jako absence, ale důsledek je
/// jiný: páku nikdo neovládl a v deníku se nikdy neobjeví. Značka je jen na
/// hraně přechodu, aby trvale neošetřitelná položka neopakovala text každý
/// druhý tick.
static OUT_OF_RANGE_REPORTED: AtomicBool = AtomicBool::new(false);

pub(in crate::adaptive_power) fn read_ac_setting(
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

pub(in crate::adaptive_power) fn active_spanky_scheme(
    native: &NativeCore,
) -> io::Result<Option<PowerGuid>> {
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

pub(super) fn set_verified_power(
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

pub(super) fn activate_scheme(native: &NativeCore, scheme: &PowerGuid) -> io::Result<()> {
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
pub(super) fn back_on_plan_base(current: i32, row: &OwnershipRecord) -> bool {
    current == row.original && current != row.applied
}

/// Ruční zásah je hodnota, kterou AI nezapsala a kterou nevrátil ani základ
/// plánu. Automatická EPP páka se posuzuje zvlášť: tu režim přepíná průběžně
/// a cizí hodnota na ní znamená jen to, že ji někdo jiný drží.
pub(super) fn is_manual_override(current: i32, row: &OwnershipRecord, autonomous_epp: bool) -> bool {
    !autonomous_epp && current != row.applied && !back_on_plan_base(current, row)
}

pub(super) fn is_manual_override_with_base(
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

pub(super) fn is_suppressed_released(
    current: i32,
    row: &OwnershipRecord,
    known_plan_base: Option<i32>,
) -> bool {
    back_on_plan_base(current, row)
        || current == row.original
        || known_plan_base.is_some_and(|base| current == base)
}
