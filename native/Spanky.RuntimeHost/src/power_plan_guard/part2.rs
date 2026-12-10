use super::*;
use super::part1::*;

/// Asks Windows to switch plans. The core forwards the HRESULT of
/// `PowerSetActiveScheme`: zero is acceptance. A refusal does not end the run,
/// because only the read-back says whether the plan is really active - and a
/// plan that already is active has nothing to refuse.
pub(super) fn request_activation(native: &NativeCore, scheme: &PowerGuid) {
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
pub(super) fn retry_allowed(cancellation: &CancellationToken, attempt: u32) -> bool {
    if attempt >= ACTIVATION_ATTEMPTS {
        return true;
    }
    cancellation.sleep(ACTIVATION_RETRY_DELAY) != WaitOutcome::Cancelled
}

/// Activates the plan and reads it back until it agrees, or until the attempts
/// run out. The record of a `FAIL` is left to the caller that owns the reason.
pub(super) fn activate_scheme(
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

pub(super) fn ensure_setting(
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
pub(super) fn explicit_ac_value(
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

pub(super) fn cancelled() -> io::Error {
    io::Error::new(io::ErrorKind::Interrupted, "Power plan guard zrušen")
}
