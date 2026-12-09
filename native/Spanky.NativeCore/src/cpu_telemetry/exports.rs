//! The C ABI the managed telemetry reader calls.

use std::ptr::null;

use super::reducer::CpuTelemetryReducer;
use super::snapshot::CpuTelemetrySnapshot;
use super::{KIND_POWER, MAX_TEXT};
use crate::net_semantics::borrow_utf16_units;

unsafe fn state<'a>(handle: *mut CpuTelemetryReducer) -> Option<&'a mut CpuTelemetryReducer> {
    if handle.is_null() || !handle.is_aligned() {
        None
    } else {
        Some(&mut *handle)
    }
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
    let (Some(hardware), Some(sensor)) = (
        borrow_utf16_units(hardware, hardware_len, MAX_TEXT),
        borrow_utf16_units(sensor, sensor_len, MAX_TEXT),
    ) else {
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
