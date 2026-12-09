//! Workload classification, CPU load selection and smoothing.

use std::io;

use crate::native::{verdict, NativeCore};

use super::types::{source_code, AiCpuLoadSource, AiWorkloadClass};

impl NativeCore {
    pub(crate) fn classify_workload(
        &self,
        game_active: bool,
        real_idle: bool,
        foreground: Option<&str>,
        top_cpu_process: Option<&str>,
        top_cpu_percent: f64,
        total_load_percent: f64,
    ) -> io::Result<AiWorkloadClass> {
        let foreground = foreground
            .map(str::encode_utf16)
            .map(|text| text.chain(Some(0)).collect::<Vec<_>>());
        let top = top_cpu_process
            .map(str::encode_utf16)
            .map(|text| text.chain(Some(0)).collect::<Vec<_>>());
        // SAFETY: Oba UTF-16 buffery žijí po celé volání; null znamená absent value.
        let value = unsafe {
            (self.power.classify_workload)(
                u8::from(game_active),
                u8::from(real_idle),
                foreground.as_ref().map_or(std::ptr::null(), Vec::as_ptr),
                top.as_ref().map_or(std::ptr::null(), Vec::as_ptr),
                top_cpu_percent,
                total_load_percent,
            )
        };
        match value {
            0 => Ok(AiWorkloadClass::Unknown),
            1 => Ok(AiWorkloadClass::Idle),
            2 => Ok(AiWorkloadClass::Background),
            3 => Ok(AiWorkloadClass::Interactive),
            4 => Ok(AiWorkloadClass::Game),
            _ => Err(io::Error::other(
                "NativeCore vrátil neplatnou třídu workload",
            )),
        }
    }

    pub(crate) fn select_cpu_load(
        &self,
        hardware_percent: Option<f64>,
        process_percent: f64,
        representative_coverage: bool,
    ) -> io::Result<Option<(f64, AiCpuLoadSource)>> {
        let mut selected = 0.0;
        let mut source = 0_u8;
        // SAFETY: Oba výstupní ukazatele směřují na platné místní hodnoty.
        let result = unsafe {
            (self.power.cpu_load_select)(
                hardware_percent.unwrap_or(f64::NAN),
                process_percent,
                u8::from(representative_coverage),
                &mut selected,
                &mut source,
            )
        };
        if result == 0 {
            return Ok(None);
        }
        if result != 1 || !selected.is_finite() {
            return Err(io::Error::other("NativeCore vrátil neplatný CPU load"));
        }
        let source = match source {
            0 => AiCpuLoadSource::Unknown,
            1 => AiCpuLoadSource::Hardware,
            2 => AiCpuLoadSource::NativeProcesses,
            _ => {
                return Err(io::Error::other(
                    "NativeCore vrátil neplatný zdroj CPU load",
                ))
            }
        };
        Ok(Some((selected, source)))
    }

    pub(crate) fn smooth_cpu_load(
        &self,
        previous: f64,
        raw: f64,
        initialized: bool,
        previous_source: AiCpuLoadSource,
        current_source: AiCpuLoadSource,
    ) -> io::Result<f64> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        let value = unsafe {
            (self.power.cpu_load_smooth)(
                previous,
                raw,
                u8::from(initialized),
                source_code(previous_source),
                source_code(current_source),
            )
        };
        if !self.cpu_load_valid(value)? {
            return Err(io::Error::other(
                "NativeCore vrátil neplatné vyhlazení CPU load",
            ));
        }
        Ok(value)
    }

    pub(crate) fn cpu_load_valid(&self, value: f64) -> io::Result<bool> {
        // SAFETY: Čistá politika nepřebírá ukazatele.
        verdict(unsafe { (self.power.cpu_load_valid)(value) })
    }

    pub(crate) fn is_known_game(&self, name: Option<&str>) -> io::Result<bool> {
        let Some(name) = name else { return Ok(false) };
        let name = Some(str::encode_utf16(name).chain(Some(0)).collect::<Vec<_>>());
        let length = name
            .as_ref()
            .map_or(0, |value| value.len().saturating_sub(1));
        if length > 32_768 {
            return Ok(false);
        }
        // SAFETY: Buffer je UTF-16 s terminátorem; délka neobsahuje terminátor.
        verdict(unsafe {
            (self.power.known_game)(
                name.as_ref().map_or(std::ptr::null(), Vec::as_ptr),
                length as u32,
            )
        })
    }
}
