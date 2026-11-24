use std::mem::size_of;
use std::ptr::null;

use crate::net_semantics::{fold_unit, round_digits};

const KIND_TEMPERATURE: u32 = 0;
const KIND_LOAD: u32 = 1;
const MAX_TEXT: usize = 32_768;
const GPU_SENSOR_MISSING: &[u16] = &[
    b'G' as u16,
    b'P' as u16,
    b'U' as u16,
    b' ' as u16,
    b's' as u16,
    b'e' as u16,
    b'n' as u16,
    b'z' as u16,
    b'o' as u16,
    b'r' as u16,
    b' ' as u16,
    b'n' as u16,
    b'e' as u16,
    b'd' as u16,
    b'o' as u16,
    b's' as u16,
    b't' as u16,
    b'u' as u16,
    b'p' as u16,
    b'n' as u16,
    0x00fd,
];
const GPU: &[u16] = &[b'G' as u16, b'P' as u16, b'U' as u16];

fn folded(unit: u16) -> u16 {
    match unit {
        0x0061..=0x007a => unit - 0x0020,
        _ => fold_unit(unit),
    }
}

fn ordinal_contains_units(value: &[u16], needle: &str) -> bool {
    let length: usize = needle.chars().map(char::len_utf16).sum();
    if length == 0 {
        return true;
    }
    value.windows(length).any(|window| {
        window
            .iter()
            .copied()
            .map(folded)
            .eq(needle.encode_utf16().map(folded))
    })
}

fn contains_any(value: &[u16], needles: &[&str]) -> bool {
    needles
        .iter()
        .any(|needle| ordinal_contains_units(value, needle))
}

fn copy_units(value: &[u16]) -> Option<Vec<u16>> {
    let mut result = Vec::new();
    result.try_reserve_exact(value.len()).ok()?;
    result.extend_from_slice(value);
    Some(result)
}

struct Reading {
    hardware: Vec<u16>,
    sensor: Vec<u16>,
    value: f32,
}

impl Reading {
    fn new(hardware: &[u16], sensor: &[u16], value: f32) -> Option<Self> {
        Some(Self {
            hardware: copy_units(hardware)?,
            sensor: copy_units(sensor)?,
            value,
        })
    }
}

pub struct GpuTelemetryReducer {
    core_temp: Option<Reading>,
    hot_temp: Option<Reading>,
    hottest_temp: Option<Reading>,
    core_load: Option<Reading>,
    highest_load: Option<Reading>,
    first_gpu_name: Option<Vec<u16>>,
    valid: bool,
}

impl GpuTelemetryReducer {
    fn new() -> Self {
        Self {
            core_temp: None,
            hot_temp: None,
            hottest_temp: None,
            core_load: None,
            highest_load: None,
            first_gpu_name: None,
            valid: true,
        }
    }

    fn add(&mut self, hardware: &[u16], sensor: &[u16], kind: u32, value: f32) -> bool {
        if kind == KIND_TEMPERATURE && value > 5.0 && value < 150.0 {
            if self
                .hottest_temp
                .as_ref()
                .is_none_or(|current| value > current.value)
            {
                let Some(reading) = Reading::new(hardware, sensor, value) else {
                    return false;
                };
                self.hottest_temp = Some(reading);
            }
            if self.core_temp.is_none() && contains_any(sensor, &["GPU Core", "Core"]) {
                let Some(reading) = Reading::new(hardware, sensor, value) else {
                    return false;
                };
                self.core_temp = Some(reading);
            }
            if self.hot_temp.is_none() && contains_any(sensor, &["Hot Spot", "Hotspot"]) {
                let Some(reading) = Reading::new(hardware, sensor, value) else {
                    return false;
                };
                self.hot_temp = Some(reading);
            }
        } else if kind == KIND_LOAD && (0.0..=100.0).contains(&value) {
            if self
                .highest_load
                .as_ref()
                .is_none_or(|current| value > current.value)
            {
                let Some(reading) = Reading::new(hardware, sensor, value) else {
                    return false;
                };
                self.highest_load = Some(reading);
            }
            if self.core_load.is_none() && contains_any(sensor, &["GPU Core", "Core", "D3D 3D"]) {
                let Some(reading) = Reading::new(hardware, sensor, value) else {
                    return false;
                };
                self.core_load = Some(reading);
            }
        }
        true
    }

    fn snapshot(&self) -> GpuTelemetrySnapshot {
        let temperature = self
            .core_temp
            .as_ref()
            .or(self.hot_temp.as_ref())
            .or(self.hottest_temp.as_ref());
        let load = self.core_load.as_ref().or(self.highest_load.as_ref());
        let temperature_sensor = temperature
            .map(|reading| reading.sensor.as_slice())
            .unwrap_or(GPU_SENSOR_MISSING);
        let gpu_name = temperature
            .map(|reading| reading.hardware.as_slice())
            .or(load.map(|reading| reading.hardware.as_slice()))
            .or(self.first_gpu_name.as_deref())
            .unwrap_or(GPU);
        GpuTelemetrySnapshot {
            celsius: temperature.map_or(f64::NAN, |reading| {
                round_digits(f64::from(reading.value), 1)
            }),
            load_percent: load.map_or(f64::NAN, |reading| {
                round_digits(f64::from(reading.value), 1)
            }),
            has_temperature: u32::from(temperature.is_some()),
            has_load: u32::from(load.is_some()),
            temperature_sensor: temperature_sensor.as_ptr(),
            temperature_sensor_len: temperature_sensor.len() as u32,
            gpu_name: gpu_name.as_ptr(),
            gpu_name_len: gpu_name.len() as u32,
        }
    }
}

#[repr(C)]
pub struct GpuTelemetrySnapshot {
    pub celsius: f64,
    pub load_percent: f64,
    pub has_temperature: u32,
    pub has_load: u32,
    pub temperature_sensor: *const u16,
    pub temperature_sensor_len: u32,
    pub gpu_name: *const u16,
    pub gpu_name_len: u32,
}

const _: () = assert!(size_of::<GpuTelemetrySnapshot>() == 56);

unsafe fn state<'a>(handle: *mut GpuTelemetryReducer) -> Option<&'a mut GpuTelemetryReducer> {
    if handle.is_null() || !handle.is_aligned() {
        None
    } else {
        Some(&mut *handle)
    }
}

unsafe fn text<'a>(pointer: *const u16, length: u32) -> Option<&'a [u16]> {
    let length = length as usize;
    if length > MAX_TEXT {
        return None;
    }
    if length == 0 {
        return Some(&[]);
    }
    if pointer.is_null() || !pointer.is_aligned() {
        return None;
    }
    Some(std::slice::from_raw_parts(pointer, length))
}

// Snapshot text borrows reducer-owned storage until the next add/build/destroy; calls are serialized by the owner.
#[no_mangle]
pub extern "C" fn spanky_gpu_telemetry_create() -> *mut GpuTelemetryReducer {
    Box::into_raw(Box::new(GpuTelemetryReducer::new()))
}

/// # Safety
/// `handle` must be null or a live pointer returned by create, with no concurrent calls.
#[no_mangle]
pub unsafe extern "C" fn spanky_gpu_telemetry_destroy(handle: *mut GpuTelemetryReducer) {
    // SAFETY: the caller guarantees this is the unique live create handle.
    if !handle.is_null() && handle.is_aligned() {
        drop(Box::from_raw(handle));
    }
}

/// # Safety
/// Handle and text pointers must be live and valid for their lengths; text must not alias the handle.
#[no_mangle]
pub unsafe extern "C" fn spanky_gpu_telemetry_add(
    handle: *mut GpuTelemetryReducer,
    kind: u32,
    value: f32,
    hardware: *const u16,
    hardware_len: u32,
    sensor: *const u16,
    sensor_len: u32,
) -> i32 {
    let Some(state) = state(handle) else {
        return 0;
    };
    if !state.valid || kind > KIND_LOAD {
        return 0;
    }
    // SAFETY: the caller guarantees both pointers remain valid for this call.
    let (Some(hardware), Some(sensor)) = (text(hardware, hardware_len), text(sensor, sensor_len))
    else {
        state.valid = false;
        return 0;
    };
    state.valid = state.add(hardware, sensor, kind, value);
    i32::from(state.valid)
}

/// # Safety
/// Handle must be live; output must be writable, aligned snapshot storage that aliases neither the handle nor its owned text.
#[no_mangle]
pub unsafe extern "C" fn spanky_gpu_telemetry_build(
    handle: *mut GpuTelemetryReducer,
    output: *mut GpuTelemetrySnapshot,
    first_gpu_name: *const u16,
    first_gpu_name_len: u32,
    has_first_gpu_name: u8,
) -> i32 {
    if output.is_null() || !output.is_aligned() {
        return 0;
    }
    // SAFETY: output is checked for null/alignment and the caller owns this storage.
    *output = GpuTelemetrySnapshot {
        celsius: f64::NAN,
        load_percent: f64::NAN,
        has_temperature: 0,
        has_load: 0,
        temperature_sensor: null(),
        temperature_sensor_len: 0,
        gpu_name: null(),
        gpu_name_len: 0,
    };
    let Some(state) = state(handle) else {
        return 0;
    };
    if !state.valid || has_first_gpu_name > 1 {
        return 0;
    }
    if has_first_gpu_name == 0 {
        state.first_gpu_name = None;
    } else {
        // SAFETY: the caller guarantees the pointer remains valid for this call.
        let Some(first_gpu_name) = text(first_gpu_name, first_gpu_name_len) else {
            state.valid = false;
            return 0;
        };
        let Some(copy) = copy_units(first_gpu_name) else {
            state.valid = false;
            return 0;
        };
        state.first_gpu_name = Some(copy);
    }
    // SAFETY: output storage remains valid and no alias is used after the state borrow ends.
    *output = state.snapshot();
    1
}
