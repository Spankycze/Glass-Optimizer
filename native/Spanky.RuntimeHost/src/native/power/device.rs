use std::io;

use super::super::policy::verdict;
use super::super::snapshot::read_utf8_snapshot;
use super::super::*;
use super::stabilizer::WorkloadStabilizer;

impl NativeCore {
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

    pub(crate) fn create_workload_stabilizer(&self) -> io::Result<WorkloadStabilizer> {
        // SAFETY: Export vytváří a vrací vlastněný native handle.
        let handle = unsafe { (self.power.stabilizer_create)() };
        if handle <= 0 {
            return Err(io::Error::other(
                "NativeCore nevytvořil workload stabilizer",
            ));
        }
        Ok(WorkloadStabilizer {
            handle,
            destroy: self.power.stabilizer_destroy,
            update_distinct: self.power.stabilizer_update_distinct,
            reset: self.power.stabilizer_reset,
        })
    }
}
