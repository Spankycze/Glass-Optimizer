use std::io;
use std::sync::atomic::{AtomicBool, Ordering};

use crate::adaptive_power_types::PowerGuid;
use crate::logging;
use crate::native::NativeCore;

use super::*;

/// Hodnota mimo rozsah `i32` se navenek tváří jako absence, ale důsledek je
/// jiný: páku nikdo neovládl a v deníku se nikdy neobjeví. Značka je jen na
/// hraně přechodu, aby trvale neošetřitelná položka neopakovala text každý
/// druhý tick.
static OUT_OF_RANGE_REPORTED: AtomicBool = AtomicBool::new(false);

pub(crate) fn read_ac_setting(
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
                    format!(
                        "AI_POWER_SETTING_OUT_OF_RANGE setting={setting} hodnota=0x{value:08X}"
                    ),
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

pub(crate) fn report_active_scheme_fault(stage: &str, error: &io::Error) {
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

pub(crate) fn active_spanky_scheme(native: &NativeCore) -> io::Result<Option<PowerGuid>> {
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
