use super::*;

pub(super) fn parse_flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

pub(super) fn contains_any_gpu_keyword(hardware_name: &[u16]) -> bool {
    const GPU_KEYWORDS: &[&str] = &["GPU", "RTX", "GeForce", "Radeon"];
    GPU_KEYWORDS
        .iter()
        .any(|needle| ordinal_contains_units(hardware_name, needle))
}

pub(super) fn classify_hardware_units(
    is_gpu_type: bool,
    is_motherboard_type: bool,
    hardware_type_name: &[u16],
    hardware_name: &[u16],
) -> i32 {
    let mut flags = 0i32;
    if is_gpu_type || contains_any_gpu_keyword(hardware_name) {
        flags |= SENSOR_HW_FLAG_GPU;
    }
    if is_motherboard_type || ordinal_eq_units_str(hardware_type_name, "SuperIO") {
        flags |= SENSOR_HW_FLAG_BOARD;
    }
    flags
}

pub(super) fn eval_missing_temp_transition(
    has_cpu_temp: bool,
    was_missing: bool,
    now_utc_ticks: i64,
    last_log_utc_ticks: i64,
) -> (i32, bool, i64) {
    if !has_cpu_temp {
        let should_log = last_log_utc_ticks == 0
            || now_utc_ticks.saturating_sub(last_log_utc_ticks)
                >= MISSING_SENSOR_LOG_INTERVAL_TICKS;
        if should_log {
            (SENSOR_TEMP_ACTION_LOG_MISSING, true, now_utc_ticks)
        } else {
            (SENSOR_TEMP_ACTION_NONE, true, last_log_utc_ticks)
        }
    } else if was_missing {
        (SENSOR_TEMP_ACTION_LOG_RECOVERED, false, 0)
    } else {
        (SENSOR_TEMP_ACTION_NONE, false, last_log_utc_ticks)
    }
}

pub(super) fn nvapi_may_probe(probed: bool, now_ticks: i64, last_probe_ticks: i64, frequency: i64) -> Option<bool> {
    if frequency <= 0 {
        return None;
    }
    if !probed || last_probe_ticks <= 0 || now_ticks < last_probe_ticks {
        return Some(true);
    }
    let elapsed = i128::from(now_ticks) - i128::from(last_probe_ticks);
    let cooldown = i128::from(frequency) * NVAPI_PROBE_COOLDOWN_SECONDS;
    Some(elapsed >= cooldown)
}

pub(super) fn read_le_i32(bytes: &[u8], offset: usize) -> Option<i32> {
    let slice = bytes.get(offset..offset.checked_add(4)?)?;
    let array: [u8; 4] = slice.try_into().ok()?;
    Some(i32::from_le_bytes(array))
}

pub(super) fn parse_nvapi_pstates_utilization(nvapi_status: i32, buffer: &[u8]) -> Option<i32> {
    if nvapi_status != 0 || buffer.len() < NVAPI_DYNAMIC_PSTATES_BYTES {
        return None;
    }
    let present = read_le_i32(buffer, 8)?;
    if (present & 1) == 0 {
        return None;
    }
    let percent = read_le_i32(buffer, 12)?;
    if (0..=100).contains(&percent) {
        Some(percent)
    } else {
        None
    }
}

pub(super) fn parse_nvapi_thermal_temperature(nvapi_status: i32, buffer: &[u8]) -> Option<i32> {
    if nvapi_status != 0 || buffer.len() < NVAPI_THERMAL_SETTINGS_BYTES {
        return None;
    }
    let sensor_count = read_le_i32(buffer, 4)?;
    if !(1..=3).contains(&sensor_count) {
        return None;
    }
    // Target bit 0 selects GPU core sensor, filtering out VRAM/PSU thermal domains.
    let target_mask = read_le_i32(buffer, 24)?;
    if (target_mask & 1) == 0 {
        return None;
    }
    let temperature = read_le_i32(buffer, 20)?;
    if (6..=149).contains(&temperature) {
        Some(temperature)
    } else {
        None
    }
}

pub(super) fn nvapi_record_failure(current_failures: i32) -> Option<(bool, i32)> {
    if current_failures < 0 {
        return None;
    }
    let next = current_failures.saturating_add(1);
    if next >= NVAPI_FAILURE_RETIRE_THRESHOLD {
        Some((true, 0))
    } else {
        Some((false, next))
    }
}

pub(super) fn nvapi_validate_abi_policy(
    buffer_bytes: i32,
    pstates_bytes: i32,
    pstates_version: i32,
    thermal_bytes: i32,
    thermal_version: i32,
) -> bool {
    (pstates_bytes | pstates_version) == NVAPI_EXPECTED_PSTATES_HEADER
        && (thermal_bytes | thermal_version) == NVAPI_EXPECTED_THERMAL_HEADER
        && buffer_bytes >= pstates_bytes.max(thermal_bytes)
}

/// Classifies a LibreHardwareMonitor hardware node into GPU/Board flags.
///
/// Returns bitmask (`bit 0` = GPU, `bit 1` = Motherboard/SuperIO), or `-1` on invalid input.
///
/// # Safety
/// `hardware_type_name` and `hardware_name` must each be null or a valid NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_sensor_classify_hardware(
    is_gpu_type: u8,
    is_motherboard_type: u8,
    hardware_type_name: *const u16,
    hardware_name: *const u16,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let Some(is_gpu_type) = parse_flag(is_gpu_type) else {
            return -1;
        };
        let Some(is_motherboard_type) = parse_flag(is_motherboard_type) else {
            return -1;
        };
        let type_units = if hardware_type_name.is_null() {
            Vec::new()
        } else {
            let Some(units) = read_bounded_utf16_units(hardware_type_name, MAX_NAME_UNITS) else {
                return -1;
            };
            units
        };
        let name_units = if hardware_name.is_null() {
            Vec::new()
        } else {
            let Some(units) = read_bounded_utf16_units(hardware_name, MAX_NAME_UNITS) else {
                return -1;
            };
            units
        };
        classify_hardware_units(is_gpu_type, is_motherboard_type, &type_units, &name_units)
    }))
    .unwrap_or(-1)
}
