//! Power plan, EPP/Boost ownership and AC value exports.

use std::io;

use crate::adaptive_power_types::{PowerGuid, PowerModeInput, PowerModeState};
use crate::native::{read_utf8_snapshot, NativeCore};

impl NativeCore {
    pub(crate) fn choose_power_mode(
        &self,
        input: &PowerModeInput,
        state: &mut PowerModeState,
    ) -> io::Result<i32> {
        let mut next = *state;
        // SAFETY: Obě repr(C) struktury mají ověřenou velikost a žijí po celé volání.
        let mode = unsafe { (self.power.choose_mode)(input, &mut next) };
        if !(1..=3).contains(&mode) {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "NativeCore vrátil neplatný power režim",
            ));
        }
        *state = next;
        Ok(mode)
    }

    pub(crate) fn power_mode_values(&self, mode: i32) -> io::Result<(i32, i32)> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        let values = unsafe { (self.power.mode_values)(mode) };
        if values < 0 {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "Neplatné EPP/Boost hodnoty",
            ));
        }
        Ok((values & 255, values >> 8))
    }

    pub(crate) fn power_ownership_original(
        &self,
        managed: bool,
        applied: i32,
        original: i32,
        current: i32,
        autonomous_epp: bool,
    ) -> io::Result<i32> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        Ok(unsafe {
            (self.power.ownership_original)(
                u8::from(managed),
                applied,
                original,
                current,
                u8::from(autonomous_epp),
            )
        })
    }

    pub(crate) fn get_active_power_scheme(&self) -> io::Result<Option<PowerGuid>> {
        let mut value = PowerGuid {
            data1: 0,
            data2: 0,
            data3: 0,
            data4: [0; 8],
        };
        // SAFETY: Výstupní GUID má přesnou C ABI velikost a žije po celé volání.
        let result = unsafe { (self.power.get_active_scheme)(&mut value) };
        active_scheme_value(result, value)
    }

    pub(crate) fn get_active_power_scheme_name(&self) -> io::Result<Option<String>> {
        let text = read_utf8_snapshot(|buffer, capacity| unsafe {
            (self.power.get_active_scheme_name)(buffer, capacity)
        })?;
        Ok((!text.trim().is_empty()).then_some(text))
    }

    pub(crate) fn set_active_power_scheme(&self, guid: &PowerGuid) -> io::Result<i32> {
        // SAFETY: GUID je platná repr(C) struktura po celé volání.
        //
        // `PowerSetActiveScheme` answers with an HRESULT, so the raw code is
        // returned for the caller to test against zero - the same contract as
        // `write_ac_power_value` and the managed reader. Reading it through
        // `verdict()` would report a successful activation as a refusal.
        Ok(unsafe { (self.power.set_active_scheme)(guid) })
    }

    /// Whether Windows still knows this scheme. It is the same enumeration
    /// `powercfg /list` reads, so a plan the user deleted is refused before the
    /// guard writes anything, instead of recreating values in an orphan key.
    pub(crate) fn has_power_scheme(&self, scheme: &PowerGuid) -> io::Result<bool> {
        let text = read_utf8_snapshot(|buffer, capacity| unsafe {
            (self.power.scheme_snapshot)(buffer, capacity)
        })?;
        scheme_list_contains(&text, scheme)
    }

    pub(crate) fn read_ac_power_value(
        &self,
        scheme: &PowerGuid,
        subgroup: &PowerGuid,
        setting: &PowerGuid,
    ) -> io::Result<Option<u32>> {
        let mut value = 0;
        // SAFETY: Vstupní GUIDy a výstupní u32 žijí po celé volání.
        let result = unsafe { (self.power.read_ac_value)(scheme, subgroup, setting, &mut value) };
        ac_read_outcome(result, value)
    }

    pub(crate) fn write_ac_power_value(
        &self,
        scheme: &PowerGuid,
        subgroup: &PowerGuid,
        setting: &PowerGuid,
        value: u32,
    ) -> io::Result<i32> {
        // SAFETY: Vstupní GUIDy mají přesné C ABI rozložení.
        Ok(unsafe { (self.power.write_ac_value)(scheme, subgroup, setting, value) })
    }
}

/// `PowerGetActiveScheme` answers with an HRESULT: zero means the GUID was
/// written, anything else means it was not. Windows always has an active
/// scheme, so a success has no "absent" reading; the managed reader tests the
/// same `== 0`.
pub(super) fn active_scheme_value(result: i32, value: PowerGuid) -> io::Result<Option<PowerGuid>> {
    if result == 0 {
        Ok(Some(value))
    } else {
        Err(io::Error::other(format!(
            "NativeCore vrátil aktivní power plán jako kód {result}"
        )))
    }
}

/// Windows nikdy nevypíše prázdný seznam: vlastní schémata existují vždy.
/// Prázdný výčet tedy znamená, že `PowerEnumerate` odmítl odpovědět už na první
/// položce, a „neznámý výčet" nesmí znamenat „plán byl smazán" – strážce by pak
/// zapsal `reason=plan-missing` pro plán, který je na místě.
pub(super) fn scheme_list_contains(text: &str, scheme: &PowerGuid) -> io::Result<bool> {
    if text.trim().is_empty() {
        return Err(io::Error::other(
            "NativeCore nevrátil žádný power plán; výčet selhal",
        ));
    }
    Ok(text.lines().any(|row| {
        row.split('\t')
            .next()
            .and_then(|guid| PowerGuid::parse(guid).ok())
            .is_some_and(|found| &found == scheme)
    }))
}

/// The same HRESULT contract as the active-scheme reader: zero means `value`
/// holds the effective AC index. Only the two "no such value" codes are
/// absence - windows-rs folds them into 0x8007xxxx rather than the bare Win32
/// numbers - and every other failure stays an error, so a denied read can never
/// be mistaken for an absent setting.
pub(super) fn ac_read_outcome(result: i32, value: u32) -> io::Result<Option<u32>> {
    const FILE_NOT_FOUND: i32 = 0x8007_0002_u32 as i32;
    const NOT_FOUND: i32 = 0x8007_0490_u32 as i32;
    match result {
        0 => Ok(Some(value)),
        FILE_NOT_FOUND | NOT_FOUND => Ok(None),
        _ => Err(io::Error::other(format!(
            "NativeCore vrátil AC power čtení jako kód {result}"
        ))),
    }
}
