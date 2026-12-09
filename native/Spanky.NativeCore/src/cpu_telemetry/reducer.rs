//! The reducer state and the rules that decide which of the raw readings wins.

use crate::net_semantics::{copy_units, ordinal_contains_units};

use super::{
    FLAG_BOARD, FLAG_CPU, FLAG_GPU, FLAG_STRICT, KIND_CLOCK, KIND_LOAD, KIND_POWER,
    KIND_TEMPERATURE,
};

fn contains_any(value: &[u16], needles: &[&str]) -> bool {
    needles
        .iter()
        .any(|needle| ordinal_contains_units(value, needle))
}

pub(super) struct Reading {
    pub(super) hardware: Vec<u16>,
    pub(super) sensor: Vec<u16>,
    pub(super) value: f32,
}

impl Reading {
    pub(super) fn new(hardware: &[u16], sensor: &[u16], value: f32) -> Option<Self> {
        Some(Self {
            hardware: copy_units(hardware)?,
            sensor: copy_units(sensor)?,
            value,
        })
    }
}

pub struct CpuTelemetryReducer {
    pub(super) temp: Option<Reading>,
    pub(super) board: Option<Reading>,
    pub(super) load: Option<Reading>,
    pub(super) power: Option<Reading>,
    pub(super) temp_rank: i32,
    pub(super) board_rank: i32,
    pub(super) load_rank: i32,
    pub(super) power_rank: i32,
    pub(super) first_raw_load_hardware: Option<Vec<u16>>,
    pub(super) first_raw_clock_hardware: Option<Vec<u16>>,
    pub(super) clock_sum: f64,
    pub(super) clock_count: usize,
    pub(super) valid: bool,
}

impl CpuTelemetryReducer {
    pub(super) fn new() -> Self {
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

    pub(super) fn add(
        &mut self,
        hardware: &[u16],
        sensor: &[u16],
        kind: u32,
        value: f32,
        flags: u32,
    ) -> bool {
        if !self.remember_raw_hardware(kind, hardware) {
            return false;
        }
        if kind == KIND_TEMPERATURE {
            return self.add_temperature(hardware, sensor, value, flags);
        }
        if flags & FLAG_GPU != 0 {
            return true;
        }
        match kind {
            KIND_LOAD => self.add_load(hardware, sensor, value),
            KIND_CLOCK => {
                self.add_clock(sensor, value);
                true
            }
            KIND_POWER => self.add_power(hardware, sensor, value),
            _ => true,
        }
    }

    /// Keeps the first raw load and clock hardware label for the name fallback.
    fn remember_raw_hardware(&mut self, kind: u32, hardware: &[u16]) -> bool {
        let slot = match kind {
            KIND_LOAD => &mut self.first_raw_load_hardware,
            KIND_CLOCK => &mut self.first_raw_clock_hardware,
            _ => return true,
        };
        if slot.is_some() {
            return true;
        }
        let Some(copy) = copy_units(hardware) else {
            return false;
        };
        *slot = Some(copy);
        true
    }

    fn add_temperature(
        &mut self,
        hardware: &[u16],
        sensor: &[u16],
        value: f32,
        flags: u32,
    ) -> bool {
        if !self.consider_board(hardware, sensor, value, flags) {
            return false;
        }
        if flags & FLAG_GPU != 0
            || !(value > 5.0 && value < 150.0)
            || (flags & FLAG_STRICT != 0 && flags & FLAG_CPU == 0)
        {
            return true;
        }
        let priority = cpu_temperature_priority(hardware, sensor);
        let replace = {
            let current = self.temp.as_ref().map(|reading| (reading, self.temp_rank));
            outranks(priority, value, current, TEMPERATURE_TIE_BREAK_RANK)
        };
        if !replace {
            return true;
        }
        install_reading(
            &mut self.temp,
            &mut self.temp_rank,
            hardware,
            sensor,
            value,
            priority,
        )
    }

    /// A board sensor is kept only from the two tiers that name a board at all.
    fn consider_board(&mut self, hardware: &[u16], sensor: &[u16], value: f32, flags: u32) -> bool {
        if flags & FLAG_BOARD == 0 || !(value > 5.0 && value < 125.0) {
            return true;
        }
        let rank = rank_by_needles(sensor, BOARD_SENSOR_TIERS);
        if rank >= BOARD_SENSOR_TIERS.len() as i32 {
            return true;
        }
        let replace = {
            let current = self
                .board
                .as_ref()
                .map(|reading| (reading, self.board_rank));
            outranks(rank, value, current, TIE_BREAK_NONE)
        };
        if !replace {
            return true;
        }
        install_reading(
            &mut self.board,
            &mut self.board_rank,
            hardware,
            sensor,
            value,
            rank,
        )
    }

    fn add_load(&mut self, hardware: &[u16], sensor: &[u16], value: f32) -> bool {
        if !(0.0..=100.0).contains(&value) {
            return true;
        }
        let priority = rank_by_needles(sensor, LOAD_SENSOR_TIERS);
        let replace = {
            let current = self.load.as_ref().map(|reading| (reading, self.load_rank));
            outranks(priority, value, current, TIE_BREAK_NONE)
        };
        if !replace {
            return true;
        }
        install_reading(
            &mut self.load,
            &mut self.load_rank,
            hardware,
            sensor,
            value,
            priority,
        )
    }

    fn add_clock(&mut self, sensor: &[u16], value: f32) {
        if value <= 100.0 || value >= 10_000.0 {
            return;
        }
        if !contains_any(sensor, CLOCK_SENSOR_NEEDLES) {
            return;
        }
        self.clock_sum += f64::from(value);
        self.clock_count += 1;
    }

    fn add_power(&mut self, hardware: &[u16], sensor: &[u16], value: f32) -> bool {
        if value <= 0.0 || value >= 1000.0 {
            return true;
        }
        let priority = rank_by_needles(sensor, POWER_SENSOR_TIERS);
        let replace = {
            let current = self
                .power
                .as_ref()
                .map(|reading| (reading, self.power_rank));
            outranks(priority, value, current, POWER_TIE_BREAK_RANK)
        };
        if !replace {
            return true;
        }
        install_reading(
            &mut self.power,
            &mut self.power_rank,
            hardware,
            sensor,
            value,
            priority,
        )
    }
}

pub(super) const TEMPERATURE_TIE_BREAK_RANK: i32 = 3;
pub(super) const POWER_TIE_BREAK_RANK: i32 = 2;
pub(super) const TIE_BREAK_NONE: i32 = -1;

pub(super) const BOARD_SENSOR_TIERS: &[&[&str]] = &[
    &["System", "Motherboard", "Ambient", "T_Sensor"],
    &["Chipset", "PCH", "VRM"],
];
pub(super) const TEMPERATURE_SENSOR_TIERS: &[&[&str]] = &[
    &["Tctl/Tdie", "Tdie", "CPU Package", "Package"],
    &["CPU", "Core", "CCD"],
];
pub(super) const TEMPERATURE_HARDWARE_NEEDLES: &[&str] = &["CPU", "Ryzen"];
pub(super) const LOAD_SENSOR_TIERS: &[&[&str]] = &[&["CPU Total", "Total"], &["CPU", "Package"]];
pub(super) const POWER_SENSOR_TIERS: &[&[&str]] =
    &[&["Package", "CPU Package"], &["PPT", "CPU", "Cores"]];
pub(super) const CLOCK_SENSOR_NEEDLES: &[&str] = &["Effective", "Core", "CPU"];

/// Ranks a label by the first tier it matches; unmatched text ranks last.
pub(super) fn rank_by_needles(value: &[u16], tiers: &[&[&str]]) -> i32 {
    tiers
        .iter()
        .position(|needles| contains_any(value, needles))
        .map_or(tiers.len() as i32, |rank| rank as i32)
}

/// The CPU temperature priority: two sensor tiers, then the hardware label,
/// then anything else.
pub(super) fn cpu_temperature_priority(hardware: &[u16], sensor: &[u16]) -> i32 {
    let rank = rank_by_needles(sensor, TEMPERATURE_SENSOR_TIERS);
    if rank < TEMPERATURE_SENSOR_TIERS.len() as i32 {
        return rank;
    }
    if contains_any(hardware, TEMPERATURE_HARDWARE_NEEDLES) {
        return 2;
    }
    3
}

/// Whether a candidate replaces the current reading: a better rank always does,
/// and at `tie_break_at` the larger raw value does. `TIE_BREAK_NONE` leaves the
/// rank alone as the only criterion.
pub(super) fn outranks(
    priority: i32,
    value: f32,
    current: Option<(&Reading, i32)>,
    tie_break_at: i32,
) -> bool {
    let Some((reading, rank)) = current else {
        return true;
    };
    if priority < rank {
        return true;
    }
    priority == tie_break_at && rank == tie_break_at && value > reading.value
}

/// Stores a candidate and its rank; `false` only when its text cannot be copied.
pub(super) fn install_reading(
    slot: &mut Option<Reading>,
    slot_rank: &mut i32,
    hardware: &[u16],
    sensor: &[u16],
    value: f32,
    priority: i32,
) -> bool {
    let Some(reading) = Reading::new(hardware, sensor, value) else {
        return false;
    };
    *slot = Some(reading);
    *slot_rank = priority;
    true
}
