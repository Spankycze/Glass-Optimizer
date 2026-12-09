//! Foreground window, input idle, battery and CPU architecture readers.

use std::io;

use crate::adaptive_power_types::ForegroundIdentity;
use crate::native::{read_utf8_snapshot, verdict, NativeCore};

impl NativeCore {
    pub(crate) fn read_foreground_identity(&self) -> io::Result<Option<ForegroundIdentity>> {
        let mut window = 0_isize;
        let mut process_id = 0_u32;
        // SAFETY: Oba výstupní ukazatele směřují na platné místní hodnoty.
        let result = unsafe { (self.power.read_foreground)(&mut window, &mut process_id) };
        if result == 0 {
            return Ok(None);
        }
        let pid = i32::try_from(process_id)
            .map_err(|_| io::Error::other("Přetékající foreground PID"))?;
        Ok(Some(ForegroundIdentity {
            window: window as i64,
            process_id: pid,
        }))
    }

    pub(crate) fn read_last_input_tick(&self) -> io::Result<Option<u32>> {
        let mut tick = 0_u32;
        // SAFETY: Výstupní ukazatel směřuje na platnou místní hodnotu.
        let result = unsafe { (self.power.last_input_tick)(&mut tick) };
        match result {
            0 => Ok(None),
            1 => Ok((tick != 0).then_some(tick)),
            _ => Err(io::Error::other("NativeCore nevrátil platný input tick")),
        }
    }

    pub(crate) fn input_idle_confirmed(
        &self,
        now: u32,
        last_input: u32,
        threshold_ms: f64,
    ) -> io::Result<bool> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        verdict(unsafe { (self.power.input_idle_confirmed)(now, last_input, threshold_ms) })
    }

    pub(crate) fn has_system_battery(&self) -> io::Result<bool> {
        let mut flag = 0_u8;
        // SAFETY: Export zapisuje jediný bajt do platné místní proměnné.
        let readable = unsafe { (self.power.system_power_status)(&mut flag) };
        battery_presence(readable, flag)
    }

    pub(crate) fn cpu_architecture(&self, cpu: &str, vendor: &str) -> io::Result<Option<String>> {
        let cpu = cpu.encode_utf16().chain(Some(0)).collect::<Vec<_>>();
        let vendor = vendor.encode_utf16().chain(Some(0)).collect::<Vec<_>>();
        if cpu.len().saturating_sub(1) > 4_095 || vendor.len().saturating_sub(1) > 255 {
            return Ok(None);
        }
        // SAFETY: Oba vstupy jsou NUL-terminované UTF-16; export validuje délku i kapacitu.
        let result = unsafe {
            (self.power.cpu_architecture)(cpu.as_ptr(), vendor.as_ptr(), std::ptr::null_mut(), 0)
        };
        if result == -1 {
            return Ok(None);
        }
        let snapshot = read_utf8_snapshot(|buffer, capacity| unsafe {
            (self.power.cpu_architecture)(cpu.as_ptr(), vendor.as_ptr(), buffer, capacity)
        });
        match snapshot {
            Ok(value) => Ok(Some(value)),
            Err(error) if error.kind() == io::ErrorKind::NotFound => Ok(None),
            Err(error) => Err(error),
        }
    }
}

/// A refused status read or the unknown `BatteryFlag` 255 says nothing about
/// the chassis: both used to answer "desktop" and pick the wrong profile.
pub(super) fn battery_presence(readable: i32, flag: u8) -> io::Result<bool> {
    match readable {
        0 => Err(io::Error::other(
            "NativeCore nečetl stav napájení; nelze rozlišit notebook od desktopu",
        )),
        1 if flag == 255 => Err(io::Error::other(
            "GetSystemPowerStatus vrací BatteryFlag 255, tedy neznámý stav",
        )),
        1 => Ok(flag != 128),
        _ => Err(io::Error::other("NativeCore nevrátil platný stav baterie")),
    }
}
