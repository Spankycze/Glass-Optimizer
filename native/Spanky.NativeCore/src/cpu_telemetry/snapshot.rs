//! The snapshot the owner builds after the last reading of a cycle.

use std::mem::size_of;
use std::ptr::null;

use crate::net_semantics::round_digits;

use super::reducer::CpuTelemetryReducer;
use super::{CPU, CPU_SENSOR_MISSING};

impl CpuTelemetryReducer {
    pub(super) fn snapshot(&self) -> CpuTelemetrySnapshot {
        let temperature_sensor = self
            .temp
            .as_ref()
            .map(|reading| reading.sensor.as_slice())
            .unwrap_or(CPU_SENSOR_MISSING);
        let cpu_name = self
            .temp
            .as_ref()
            .map(|reading| reading.hardware.as_slice())
            .or(self.first_raw_load_hardware.as_deref())
            .or(self.first_raw_clock_hardware.as_deref())
            .unwrap_or(CPU);
        let motherboard_sensor = self.board.as_ref().map(|reading| reading.sensor.as_slice());
        CpuTelemetrySnapshot {
            celsius: self.temp.as_ref().map_or(f64::NAN, |reading| {
                round_digits(f64::from(reading.value), 1)
            }),
            load_percent: self.load.as_ref().map_or(f64::NAN, |reading| {
                round_digits(f64::from(reading.value), 1)
            }),
            effective_clock_mhz: if self.clock_count == 0 {
                f64::NAN
            } else {
                round_digits(self.clock_sum / self.clock_count as f64, 0)
            },
            package_power_w: self.power.as_ref().map_or(f64::NAN, |reading| {
                round_digits(f64::from(reading.value), 1)
            }),
            motherboard_temp_c: self.board.as_ref().map_or(f64::NAN, |reading| {
                round_digits(f64::from(reading.value), 1)
            }),
            has_temperature: u32::from(self.temp.is_some()),
            has_load: u32::from(self.load.is_some()),
            has_power: u32::from(self.power.is_some()),
            has_board: u32::from(self.board.is_some()),
            temperature_sensor: temperature_sensor.as_ptr(),
            temperature_sensor_len: temperature_sensor.len() as u32,
            cpu_name: cpu_name.as_ptr(),
            cpu_name_len: cpu_name.len() as u32,
            motherboard_sensor: motherboard_sensor.map_or(null(), <[u16]>::as_ptr),
            motherboard_sensor_len: motherboard_sensor.map_or(0, |text| text.len() as u32),
        }
    }
}

#[repr(C)]
pub struct CpuTelemetrySnapshot {
    pub celsius: f64,
    pub load_percent: f64,
    pub effective_clock_mhz: f64,
    pub package_power_w: f64,
    pub motherboard_temp_c: f64,
    pub has_temperature: u32,
    pub has_load: u32,
    pub has_power: u32,
    pub has_board: u32,
    pub temperature_sensor: *const u16,
    pub temperature_sensor_len: u32,
    pub cpu_name: *const u16,
    pub cpu_name_len: u32,
    pub motherboard_sensor: *const u16,
    pub motherboard_sensor_len: u32,
}

const _: () = assert!(size_of::<CpuTelemetrySnapshot>() == 104);
