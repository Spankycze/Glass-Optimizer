use std::mem::{align_of, size_of};
use std::panic::catch_unwind;

const SECOND_TICKS: i64 = 10_000_000;
const MAX_DATE_TICKS: i64 = 3_155_378_975_999_999_999;

fn working_set_should_refresh(last: i64, now: i64) -> bool {
    last == 0 || now < last || now as i128 - last as i128 >= 8 * SECOND_TICKS as i128
}

fn working_set_sample_fresh(measured: i64, snapshot: i64) -> bool {
    measured != 0
        && measured <= snapshot
        && snapshot as i128 - measured as i128 <= 20 * SECOND_TICKS as i128
}

fn cache_stamp_fresh(captured: i64, now: i64, lifetime: i64) -> bool {
    captured != 0 && now >= captured && (now as i128 - captured as i128) < lifetime as i128
}

fn smoothness_fresh(updated: i64, updated_kind: u8, now: i64, now_kind: u8, limit: i64) -> bool {
    updated_kind == 1
        && now_kind == 1
        && updated != 0
        && limit >= 0
        && now >= updated
        && now as i128 - updated as i128 <= limit as i128
}

fn temperature_reading_fresh(updated: i64, now: i64, max_age: i64) -> Option<bool> {
    if now > MAX_DATE_TICKS - 2 * SECOND_TICKS {
        return None;
    }
    let age = now as i128 - updated as i128;
    Some(
        updated as i128 <= now as i128 + 2 * SECOND_TICKS as i128
            && age >= -2 * SECOND_TICKS as i128
            && age <= max_age as i128,
    )
}

fn themes_cache_can_expire(
    callback_epoch: i32,
    current_epoch: i32,
    window_closing: u8,
) -> Option<bool> {
    match window_closing {
        0 => Some(callback_epoch == current_epoch),
        1 => Some(false),
        _ => None,
    }
}

fn overview_temperature_should_read(active_tick: i32) -> bool {
    active_tick >= 0
        && (active_tick == 0 || active_tick == 2 || active_tick == 4 || active_tick % 8 == 0)
}

fn valid_temperature(present: u8, value: f64) -> Option<Option<f64>> {
    match present {
        0 => Some(None),
        1 => Some((value.is_finite() && value > 5.0 && value < 125.0).then_some(value)),
        _ => None,
    }
}

fn select_cpu(bridge_present: u8, bridge: f64, fan_present: u8, fan: f64) -> Option<Option<f64>> {
    let bridge = valid_temperature(bridge_present, bridge)?;
    if bridge.is_some() {
        return Some(bridge);
    }
    valid_temperature(fan_present, fan)
}

fn sensor_count(
    cpu_present: u8,
    cpu: f64,
    gpu_present: u8,
    gpu: f64,
    board_present: u8,
    board: f64,
) -> Option<i32> {
    Some(
        i32::from(valid_temperature(cpu_present, cpu)?.is_some())
            + i32::from(valid_temperature(gpu_present, gpu)?.is_some())
            + i32::from(valid_temperature(board_present, board)?.is_some()),
    )
}

fn average_active_fan_rpm(values: &[i32]) -> Option<i32> {
    let mut sum = 0i64;
    let mut active = 0i64;
    for &rpm in values {
        if rpm > 0 && rpm <= 6000 {
            sum += i64::from(rpm);
            active += 1;
        }
    }
    (active != 0).then(|| ((sum as f64 / active as f64).round_ties_even()) as i32)
}

unsafe fn store_f64(output: *mut f64, value: f64) -> i32 {
    if output.is_null() || !(output as usize).is_multiple_of(align_of::<f64>()) {
        return -1;
    }
    // SAFETY: the caller guarantees that output points to live writable storage.
    unsafe { *output = value };
    1
}

#[no_mangle]
pub extern "C" fn spanky_working_set_should_refresh(last: i64, now: i64) -> i32 {
    catch_unwind(|| i32::from(working_set_should_refresh(last, now))).unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_working_set_sample_fresh(measured: i64, snapshot: i64) -> i32 {
    catch_unwind(|| i32::from(working_set_sample_fresh(measured, snapshot))).unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_cache_stamp_fresh(captured: i64, now: i64, lifetime: i64) -> i32 {
    catch_unwind(|| i32::from(cache_stamp_fresh(captured, now, lifetime))).unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_smoothness_fresh(
    updated: i64,
    updated_kind: u8,
    now: i64,
    now_kind: u8,
    limit: i64,
) -> i32 {
    catch_unwind(|| {
        i32::from(smoothness_fresh(
            updated,
            updated_kind,
            now,
            now_kind,
            limit,
        ))
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_temperature_reading_fresh(updated: i64, now: i64, max_age: i64) -> i32 {
    catch_unwind(|| temperature_reading_fresh(updated, now, max_age).map_or(-1, i32::from))
        .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_themes_cache_can_expire(
    callback_epoch: i32,
    current_epoch: i32,
    window_closing: u8,
) -> i32 {
    catch_unwind(|| {
        themes_cache_can_expire(callback_epoch, current_epoch, window_closing).map_or(-1, i32::from)
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_overview_temperature_should_read(active_tick: i32) -> i32 {
    catch_unwind(|| i32::from(overview_temperature_should_read(active_tick))).unwrap_or(-1)
}

/// Returns 1 with a valid temperature, 0 without one, or -1 for invalid input.
///
/// # Safety
/// `output` must be aligned and point to writable storage for one `f64`.
#[no_mangle]
pub unsafe extern "C" fn spanky_overview_temperature_valid(
    present: u8,
    value: f64,
    output: *mut f64,
) -> i32 {
    catch_unwind(|| {
        if output.is_null() || !(output as usize).is_multiple_of(align_of::<f64>()) {
            return -1;
        }
        let Some(valid) = valid_temperature(present, value) else {
            return -1;
        };
        if let Some(valid) = valid {
            return unsafe { store_f64(output, valid) };
        }
        // SAFETY: the caller guarantees that output points to live writable storage.
        unsafe { *output = 0.0 };
        0
    })
    .unwrap_or(-1)
}

/// Returns 1 with the selected CPU temperature, 0 without one, or -1 for invalid input.
///
/// # Safety
/// `output` must be aligned and point to writable storage for one `f64`.
#[no_mangle]
pub unsafe extern "C" fn spanky_overview_temperature_select_cpu(
    bridge_present: u8,
    bridge: f64,
    fan_present: u8,
    fan: f64,
    output: *mut f64,
) -> i32 {
    catch_unwind(|| {
        if output.is_null() || !(output as usize).is_multiple_of(align_of::<f64>()) {
            return -1;
        }
        let Some(selected) = select_cpu(bridge_present, bridge, fan_present, fan) else {
            return -1;
        };
        if let Some(selected) = selected {
            return unsafe { store_f64(output, selected) };
        }
        // SAFETY: the caller guarantees that output points to live writable storage.
        unsafe { *output = 0.0 };
        0
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_overview_temperature_sensor_count(
    cpu_present: u8,
    cpu: f64,
    gpu_present: u8,
    gpu: f64,
    board_present: u8,
    board: f64,
) -> i32 {
    catch_unwind(|| {
        sensor_count(cpu_present, cpu, gpu_present, gpu, board_present, board).unwrap_or(-1)
    })
    .unwrap_or(-1)
}

/// Returns 1 with an average, 0 without active fans, or -1 for invalid buffers.
///
/// # Safety
/// `rpms` must be null only when `length` is zero; otherwise it must be aligned
/// and readable for `length` entries. `output` must be aligned and writable for
/// one `i32`. The input and output buffers must not overlap.
#[no_mangle]
pub unsafe extern "C" fn spanky_overview_average_active_fan_rpm(
    rpms: *const i32,
    length: usize,
    output: *mut i32,
) -> i32 {
    catch_unwind(|| {
        if output.is_null()
            || !(output as usize).is_multiple_of(align_of::<i32>())
            || length > isize::MAX as usize / size_of::<i32>()
            || (length != 0
                && (rpms.is_null() || !(rpms as usize).is_multiple_of(align_of::<i32>())))
        {
            return -1;
        }
        if length != 0 {
            let input_start = rpms as usize;
            let input_end = input_start + length * size_of::<i32>();
            let output_start = output as usize;
            if output_start < input_end && input_start < output_start + size_of::<i32>() {
                return -1;
            }
        }
        // SAFETY: the caller guarantees a live, aligned input buffer for the checked length.
        let values = if length == 0 {
            &[]
        } else {
            unsafe { std::slice::from_raw_parts(rpms, length) }
        };
        let Some(average) = average_active_fan_rpm(values) else {
            // SAFETY: the caller guarantees that output points to live writable storage.
            unsafe { *output = 0 };
            return 0;
        };
        // SAFETY: the caller guarantees that output points to live writable storage.
        unsafe { *output = average };
        1
    })
    .unwrap_or(-1)
}
