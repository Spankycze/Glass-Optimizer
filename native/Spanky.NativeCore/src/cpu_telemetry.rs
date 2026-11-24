use std::mem::size_of;
use std::ptr::null;

use crate::net_semantics::{fold_unit, round_digits};

const KIND_TEMPERATURE: u32 = 0;
const KIND_LOAD: u32 = 1;
const KIND_CLOCK: u32 = 2;
const KIND_POWER: u32 = 3;
const FLAG_GPU: u32 = 1;
const FLAG_CPU: u32 = 2;
const FLAG_BOARD: u32 = 4;
const FLAG_STRICT: u32 = 8;
const MAX_TEXT: usize = 32_768;
const CPU: &[u16] = &[b'C' as u16, b'P' as u16, b'U' as u16];
const CPU_SENSOR_MISSING: &[u16] = &[
    b'C' as u16,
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

pub struct CpuTelemetryReducer {
    temp: Option<Reading>,
    board: Option<Reading>,
    load: Option<Reading>,
    power: Option<Reading>,
    temp_rank: i32,
    board_rank: i32,
    load_rank: i32,
    power_rank: i32,
    first_raw_load_hardware: Option<Vec<u16>>,
    first_raw_clock_hardware: Option<Vec<u16>>,
    clock_sum: f64,
    clock_count: usize,
    valid: bool,
}

impl CpuTelemetryReducer {
    fn new() -> Self {
        Self {
            temp: None,
            board: None,
            load: None,
            power: None,
            temp_rank: 0,
            board_rank: 0,
            load_rank: 0,
            power_rank: 0,
            first_raw_load_hardware: None,
            first_raw_clock_hardware: None,
            clock_sum: 0.0,
            clock_count: 0,
            valid: true,
        }
    }

    fn add(&mut self, hardware: &[u16], sensor: &[u16], kind: u32, value: f32, flags: u32) -> bool {
        if kind == KIND_LOAD && self.first_raw_load_hardware.is_none() {
            let Some(copy) = copy_units(hardware) else {
                return false;
            };
            self.first_raw_load_hardware = Some(copy);
        }
        if kind == KIND_CLOCK && self.first_raw_clock_hardware.is_none() {
            let Some(copy) = copy_units(hardware) else {
                return false;
            };
            self.first_raw_clock_hardware = Some(copy);
        }

        if kind == KIND_TEMPERATURE {
            if flags & FLAG_BOARD != 0 && value > 5.0 && value < 125.0 {
                let rank =
                    if contains_any(sensor, &["System", "Motherboard", "Ambient", "T_Sensor"]) {
                        0
                    } else if contains_any(sensor, &["Chipset", "PCH", "VRM"]) {
                        1
                    } else {
                        2
                    };
                if rank < 2 && (self.board.is_none() || rank < self.board_rank) {
                    let Some(reading) = Reading::new(hardware, sensor, value) else {
                        return false;
                    };
                    self.board = Some(reading);
                    self.board_rank = rank;
                }
            }

            if flags & FLAG_GPU != 0
                || !(value > 5.0 && value < 150.0)
                || (flags & FLAG_STRICT != 0 && flags & FLAG_CPU == 0)
            {
                return true;
            }

            let priority = if contains_any(sensor, &["Tctl/Tdie", "Tdie", "CPU Package", "Package"])
            {
                0
            } else if contains_any(sensor, &["CPU", "Core", "CCD"]) {
                1
            } else if contains_any(hardware, &["CPU", "Ryzen"]) {
                2
            } else {
                3
            };
            let replace = match &self.temp {
                None => true,
                Some(current) => {
                    priority < self.temp_rank
                        || (priority == 3 && self.temp_rank == 3 && value > current.value)
                }
            };
            if replace {
                let Some(reading) = Reading::new(hardware, sensor, value) else {
                    return false;
                };
                self.temp = Some(reading);
                self.temp_rank = priority;
            }
            return true;
        }

        if flags & FLAG_GPU != 0 {
            return true;
        }
        match kind {
            KIND_LOAD if (0.0..=100.0).contains(&value) => {
                let priority = if contains_any(sensor, &["CPU Total", "Total"]) {
                    0
                } else if contains_any(sensor, &["CPU", "Package"]) {
                    1
                } else {
                    2
                };
                if self.load.is_none() || priority < self.load_rank {
                    let Some(reading) = Reading::new(hardware, sensor, value) else {
                        return false;
                    };
                    self.load = Some(reading);
                    self.load_rank = priority;
                }
            }
            KIND_CLOCK if value > 100.0 && value < 10000.0 => {
                if contains_any(sensor, &["Effective", "Core", "CPU"]) {
                    self.clock_sum += f64::from(value);
                    self.clock_count += 1;
                }
            }
            KIND_POWER if value > 0.0 && value < 1000.0 => {
                let priority = if contains_any(sensor, &["Package", "CPU Package"]) {
                    0
                } else if contains_any(sensor, &["PPT", "CPU", "Cores"]) {
                    1
                } else {
                    2
                };
                let replace = match &self.power {
                    None => true,
                    Some(current) => {
                        priority < self.power_rank
                            || (priority == 2 && self.power_rank == 2 && value > current.value)
                    }
                };
                if replace {
                    let Some(reading) = Reading::new(hardware, sensor, value) else {
                        return false;
                    };
                    self.power = Some(reading);
                    self.power_rank = priority;
                }
            }
            _ => {}
        }
        true
    }

    fn snapshot(&self) -> CpuTelemetrySnapshot {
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

unsafe fn state<'a>(handle: *mut CpuTelemetryReducer) -> Option<&'a mut CpuTelemetryReducer> {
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

// Snapshot text borrows reducer-owned storage until the next add/destroy; calls are serialized by the owner.
#[no_mangle]
pub extern "C" fn spanky_cpu_telemetry_create() -> *mut CpuTelemetryReducer {
    Box::into_raw(Box::new(CpuTelemetryReducer::new()))
}

/// # Safety: `handle` must be null or a live pointer returned by create, with no concurrent calls.
#[no_mangle]
pub unsafe extern "C" fn spanky_cpu_telemetry_destroy(handle: *mut CpuTelemetryReducer) {
    // SAFETY: the caller guarantees this is the unique live create handle.
    if !handle.is_null() && handle.is_aligned() {
        drop(Box::from_raw(handle));
    }
}

/// # Safety: handle and text pointers must be live and valid for their lengths; text must not alias the handle.
#[no_mangle]
pub unsafe extern "C" fn spanky_cpu_telemetry_add(
    handle: *mut CpuTelemetryReducer,
    kind: u32,
    value: f32,
    flags: u32,
    hardware: *const u16,
    hardware_len: u32,
    sensor: *const u16,
    sensor_len: u32,
) -> i32 {
    let Some(state) = state(handle) else {
        return 0;
    };
    if !state.valid || kind > KIND_POWER || flags > 15 {
        return 0;
    }
    // SAFETY: the caller guarantees both pointers remain valid for this call.
    let (Some(hardware), Some(sensor)) = (text(hardware, hardware_len), text(sensor, sensor_len))
    else {
        state.valid = false;
        return 0;
    };
    state.valid = state.add(hardware, sensor, kind, value, flags);
    i32::from(state.valid)
}

/// # Safety: handle must be live; output must be writable, aligned snapshot storage that aliases neither the handle nor its owned text.
#[no_mangle]
pub unsafe extern "C" fn spanky_cpu_telemetry_build(
    handle: *mut CpuTelemetryReducer,
    output: *mut CpuTelemetrySnapshot,
) -> i32 {
    if output.is_null() || !output.is_aligned() {
        return 0;
    }
    // SAFETY: output is checked for null/alignment and the caller owns this storage.
    *output = CpuTelemetrySnapshot {
        celsius: f64::NAN,
        load_percent: f64::NAN,
        effective_clock_mhz: f64::NAN,
        package_power_w: f64::NAN,
        motherboard_temp_c: f64::NAN,
        has_temperature: 0,
        has_load: 0,
        has_power: 0,
        has_board: 0,
        temperature_sensor: null(),
        temperature_sensor_len: 0,
        cpu_name: null(),
        cpu_name_len: 0,
        motherboard_sensor: null(),
        motherboard_sensor_len: 0,
    };
    let Some(state) = state(handle) else {
        return 0;
    };
    if !state.valid {
        return 0;
    }
    // SAFETY: output storage remains valid and no alias is used after the state borrow ends.
    *output = state.snapshot();
    1
}
