//! Pure sensor classification, missing-sensor log transition, and NVAPI buffer
//! plausibility/cooldown/retirement rules for `CpuTemperatureService` and
//! `GpuNvapiUsageService`.
//!
//! Deliberately does not duplicate the streaming telemetry reducers in
//! `cpu_telemetry.rs` or `gpu_telemetry.rs`.

use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::net_semantics::{ordinal_contains_units, ordinal_eq_units_str};
use crate::read_bounded_utf16_units;

const MAX_NAME_UNITS: usize = 4_096;

/// `HardwareTelemetryLogPolicy.MissingSensorLogInterval` = 5 minutes in .NET ticks (100 ns).
const MISSING_SENSOR_LOG_INTERVAL_TICKS: i64 = 5 * 60 * 10_000_000;

/// Hardware classification bitmask flags returned by `spanky_sensor_classify_hardware`.
pub(crate) const SENSOR_HW_FLAG_GPU: i32 = 1 << 0;
pub(crate) const SENSOR_HW_FLAG_BOARD: i32 = 1 << 1;

/// Action codes returned by `spanky_sensor_eval_missing_temp_transition`.
pub(crate) const SENSOR_TEMP_ACTION_NONE: i32 = 0;
pub(crate) const SENSOR_TEMP_ACTION_LOG_MISSING: i32 = 1;
pub(crate) const SENSOR_TEMP_ACTION_LOG_RECOVERED: i32 = 2;

/// NVAPI ABI layout constants (from NVIDIA public SDK, matching `GpuNvapiUsageService`).
const NVAPI_DYNAMIC_PSTATES_BYTES: usize = 72; // 2x u32 + 8x {u32 present, u32 percent}
const NVAPI_THERMAL_SETTINGS_BYTES: usize = 68; // 2x u32 + 3x {5x i32}
const NVAPI_EXPECTED_PSTATES_HEADER: i32 = 0x10048;
const NVAPI_EXPECTED_THERMAL_HEADER: i32 = 0x20044;
const NVAPI_PROBE_COOLDOWN_SECONDS: i128 = 60;
const NVAPI_FAILURE_RETIRE_THRESHOLD: i32 = 3;

fn parse_flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

fn contains_any_gpu_keyword(hardware_name: &[u16]) -> bool {
    const GPU_KEYWORDS: &[&str] = &["GPU", "RTX", "GeForce", "Radeon"];
    GPU_KEYWORDS
        .iter()
        .any(|needle| ordinal_contains_units(hardware_name, needle))
}

fn classify_hardware_units(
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

fn eval_missing_temp_transition(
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

fn nvapi_may_probe(
    probed: bool,
    now_ticks: i64,
    last_probe_ticks: i64,
    frequency: i64,
) -> Option<bool> {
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

fn read_le_i32(bytes: &[u8], offset: usize) -> Option<i32> {
    let slice = bytes.get(offset..offset.checked_add(4)?)?;
    let array: [u8; 4] = slice.try_into().ok()?;
    Some(i32::from_le_bytes(array))
}

fn parse_nvapi_pstates_utilization(nvapi_status: i32, buffer: &[u8]) -> Option<i32> {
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

fn parse_nvapi_thermal_temperature(nvapi_status: i32, buffer: &[u8]) -> Option<i32> {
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

fn nvapi_record_failure(current_failures: i32) -> Option<(bool, i32)> {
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

fn nvapi_validate_abi_policy(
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

/// Evaluates the CPU missing-temperature / recovery logging state transition.
///
/// Returns `0` (no log), `1` (log missing sensor), `2` (log recovery), or `-1` on invalid input.
///
/// # Safety
/// `out_next_missing` and `out_next_last_log_ticks` must be non-null, aligned writable pointers.
#[no_mangle]
pub unsafe extern "C" fn spanky_sensor_eval_missing_temp_transition(
    has_cpu_temp: u8,
    was_missing: u8,
    now_utc_ticks: i64,
    last_log_utc_ticks: i64,
    out_next_missing: *mut u8,
    out_next_last_log_ticks: *mut i64,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if out_next_missing.is_null()
            || !out_next_missing.is_aligned()
            || out_next_last_log_ticks.is_null()
            || !out_next_last_log_ticks.is_aligned()
        {
            return -1;
        }
        let Some(has_cpu_temp) = parse_flag(has_cpu_temp) else {
            return -1;
        };
        let Some(was_missing) = parse_flag(was_missing) else {
            return -1;
        };
        let (action, next_missing, next_last_log) = eval_missing_temp_transition(
            has_cpu_temp,
            was_missing,
            now_utc_ticks,
            last_log_utc_ticks,
        );
        *out_next_missing = u8::from(next_missing);
        *out_next_last_log_ticks = next_last_log;
        action
    }))
    .unwrap_or(-1)
}

/// Evaluates the monotonic 60-second NVAPI re-probe cooldown rule.
///
/// Returns `1` (may probe), `0` (in cooldown), or `-1` on invalid input.
#[no_mangle]
pub extern "C" fn spanky_nvapi_may_probe(
    probed: u8,
    now_ticks: i64,
    last_probe_ticks: i64,
    frequency: i64,
) -> i32 {
    catch_unwind(|| {
        let Some(probed) = parse_flag(probed) else {
            return -1;
        };
        match nvapi_may_probe(probed, now_ticks, last_probe_ticks, frequency) {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        }
    })
    .unwrap_or(-1)
}

/// Parses and validates GPU utilization percentage from an NVAPI Dynamic P-States v1 buffer.
///
/// Returns `1` (valid utilization written to `out_percent`), `0` (invalid/implausible reading),
/// or `-1` on invalid FFI arguments.
///
/// # Safety
/// `out_percent` must be non-null and aligned. When `buffer` is non-null, it must be readable
/// for `buffer_len` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_nvapi_parse_pstates_utilization(
    nvapi_status: i32,
    buffer: *const u8,
    buffer_len: usize,
    out_percent: *mut i32,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if out_percent.is_null() || !out_percent.is_aligned() {
            return -1;
        }
        *out_percent = 0;
        if nvapi_status != 0 {
            return 0;
        }
        if buffer.is_null() || !(NVAPI_DYNAMIC_PSTATES_BYTES..=4_096).contains(&buffer_len) {
            return -1;
        }
        let slice = std::slice::from_raw_parts(buffer, buffer_len);
        match parse_nvapi_pstates_utilization(nvapi_status, slice) {
            Some(percent) => {
                *out_percent = percent;
                1
            }
            None => 0,
        }
    }))
    .unwrap_or(-1)
}

/// Parses and validates GPU core temperature from an NVAPI Thermal Settings v2 buffer.
///
/// Returns `1` (valid temperature in Celsius written to `out_celsius`), `0` (invalid/implausible),
/// or `-1` on invalid FFI arguments.
///
/// # Safety
/// `out_celsius` must be non-null and aligned. When `buffer` is non-null, it must be readable
/// for `buffer_len` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_nvapi_parse_thermal_temperature(
    nvapi_status: i32,
    buffer: *const u8,
    buffer_len: usize,
    out_celsius: *mut i32,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if out_celsius.is_null() || !out_celsius.is_aligned() {
            return -1;
        }
        *out_celsius = 0;
        if nvapi_status != 0 {
            return 0;
        }
        if buffer.is_null() || !(NVAPI_THERMAL_SETTINGS_BYTES..=4_096).contains(&buffer_len) {
            return -1;
        }
        let slice = std::slice::from_raw_parts(buffer, buffer_len);
        match parse_nvapi_thermal_temperature(nvapi_status, slice) {
            Some(temp) => {
                *out_celsius = temp;
                1
            }
            None => 0,
        }
    }))
    .unwrap_or(-1)
}

/// Advances the consecutive NVAPI failure counter and reports whether the handle should retire.
///
/// Returns `1` (retire handle; `out_next_failures` reset to `0`), `0` (keep handle),
/// or `-1` on invalid arguments.
///
/// # Safety
/// `out_next_failures` must be non-null and aligned.
#[no_mangle]
pub unsafe extern "C" fn spanky_nvapi_record_failure(
    current_failures: i32,
    out_next_failures: *mut i32,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if out_next_failures.is_null() || !out_next_failures.is_aligned() {
            return -1;
        }
        match nvapi_record_failure(current_failures) {
            Some((retire, next)) => {
                *out_next_failures = next;
                i32::from(retire)
            }
            None => -1,
        }
    }))
    .unwrap_or(-1)
}

/// Validates NVAPI struct layout sizes and ABI version headers.
///
/// Returns `1` (valid), `0` (invalid), or `-1` on panic.
#[no_mangle]
pub extern "C" fn spanky_nvapi_validate_abi_policy(
    buffer_bytes: i32,
    pstates_bytes: i32,
    pstates_version: i32,
    thermal_bytes: i32,
    thermal_version: i32,
) -> i32 {
    catch_unwind(|| {
        i32::from(nvapi_validate_abi_policy(
            buffer_bytes,
            pstates_bytes,
            pstates_version,
            thermal_bytes,
            thermal_version,
        ))
    })
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn utf16z(s: &str) -> Vec<u16> {
        s.encode_utf16().chain(std::iter::once(0)).collect()
    }

    #[test]
    fn classify_hardware_detects_gpu_and_board_case_insensitively() {
        let cpu_type = utf16z("Cpu");
        let ryzen_name = utf16z("AMD Ryzen 7 9800X3D");
        assert_eq!(
            unsafe {
                spanky_sensor_classify_hardware(0, 0, cpu_type.as_ptr(), ryzen_name.as_ptr())
            },
            0
        );

        let rtx_name = utf16z("NVIDIA GeForce rtx 4090");
        assert_eq!(
            unsafe { spanky_sensor_classify_hardware(0, 0, cpu_type.as_ptr(), rtx_name.as_ptr()) },
            SENSOR_HW_FLAG_GPU
        );

        let superio_type = utf16z("superio");
        let board_name = utf16z("Nuvoton NCT6798D");
        assert_eq!(
            unsafe {
                spanky_sensor_classify_hardware(0, 0, superio_type.as_ptr(), board_name.as_ptr())
            },
            SENSOR_HW_FLAG_BOARD
        );

        let radeon_name = utf16z("AMD Radeon RX 7900 XTX");
        assert_eq!(
            unsafe {
                spanky_sensor_classify_hardware(0, 1, cpu_type.as_ptr(), radeon_name.as_ptr())
            },
            SENSOR_HW_FLAG_GPU | SENSOR_HW_FLAG_BOARD
        );

        // Invalid flags rejected.
        assert_eq!(
            unsafe { spanky_sensor_classify_hardware(2, 0, cpu_type.as_ptr(), rtx_name.as_ptr()) },
            -1
        );
    }

    #[test]
    fn missing_temp_transition_respects_five_minute_interval_and_recovery() {
        let mut next_missing = 0u8;
        let mut next_last_log = 0i64;
        let t0 = 1_000_000_000_000i64;

        // First missing reading logs immediately when last_log == 0.
        let action = unsafe {
            spanky_sensor_eval_missing_temp_transition(
                0,
                0,
                t0,
                0,
                &mut next_missing,
                &mut next_last_log,
            )
        };
        assert_eq!(action, SENSOR_TEMP_ACTION_LOG_MISSING);
        assert_eq!(next_missing, 1);
        assert_eq!(next_last_log, t0);

        // 4 minutes later: suppressed.
        let t1 = t0 + 4 * 60 * 10_000_000;
        let action = unsafe {
            spanky_sensor_eval_missing_temp_transition(
                0,
                1,
                t1,
                t0,
                &mut next_missing,
                &mut next_last_log,
            )
        };
        assert_eq!(action, SENSOR_TEMP_ACTION_NONE);
        assert_eq!(next_missing, 1);
        assert_eq!(next_last_log, t0);

        // Exactly 5 minutes later: logs again.
        let t2 = t0 + 5 * 60 * 10_000_000;
        let action = unsafe {
            spanky_sensor_eval_missing_temp_transition(
                0,
                1,
                t2,
                t0,
                &mut next_missing,
                &mut next_last_log,
            )
        };
        assert_eq!(action, SENSOR_TEMP_ACTION_LOG_MISSING);
        assert_eq!(next_missing, 1);
        assert_eq!(next_last_log, t2);

        // Recovery clears missing flag and resets last_log to 0.
        let action = unsafe {
            spanky_sensor_eval_missing_temp_transition(
                1,
                1,
                t2 + 10_000_000,
                t2,
                &mut next_missing,
                &mut next_last_log,
            )
        };
        assert_eq!(action, SENSOR_TEMP_ACTION_LOG_RECOVERED);
        assert_eq!(next_missing, 0);
        assert_eq!(next_last_log, 0);

        // Steady healthy reading produces no log.
        let action = unsafe {
            spanky_sensor_eval_missing_temp_transition(
                1,
                0,
                t2 + 20_000_000,
                0,
                &mut next_missing,
                &mut next_last_log,
            )
        };
        assert_eq!(action, SENSOR_TEMP_ACTION_NONE);
        assert_eq!(next_missing, 0);
        assert_eq!(next_last_log, 0);
    }

    #[test]
    fn nvapi_may_probe_enforces_monotonic_60s_cooldown() {
        let freq = 10_000_000i64;
        assert_eq!(spanky_nvapi_may_probe(0, 100, 100, freq), 1);
        assert_eq!(spanky_nvapi_may_probe(1, 100, 0, freq), 1);
        assert_eq!(spanky_nvapi_may_probe(1, 50, 100, freq), 1); // clock wrap/rewind
        assert_eq!(spanky_nvapi_may_probe(1, 100 + 59 * freq, 100, freq), 0);
        assert_eq!(spanky_nvapi_may_probe(1, 100 + 60 * freq, 100, freq), 1);
        assert_eq!(spanky_nvapi_may_probe(1, 100, 100, 0), -1);
        assert_eq!(spanky_nvapi_may_probe(2, 100, 100, freq), -1);
    }

    #[test]
    fn nvapi_pstates_utilization_validates_present_flag_and_bounds() {
        let mut buf = [0u8; 256];
        buf[8..12].copy_from_slice(&1i32.to_le_bytes());
        buf[12..16].copy_from_slice(&73i32.to_le_bytes());

        let mut pct = -1;
        assert_eq!(
            unsafe { spanky_nvapi_parse_pstates_utilization(0, buf.as_ptr(), buf.len(), &mut pct) },
            1
        );
        assert_eq!(pct, 73);

        // Out of range (101) rejected.
        buf[12..16].copy_from_slice(&101i32.to_le_bytes());
        assert_eq!(
            unsafe { spanky_nvapi_parse_pstates_utilization(0, buf.as_ptr(), buf.len(), &mut pct) },
            0
        );

        // Present bit cleared rejected.
        buf[8..12].copy_from_slice(&0i32.to_le_bytes());
        buf[12..16].copy_from_slice(&42i32.to_le_bytes());
        assert_eq!(
            unsafe { spanky_nvapi_parse_pstates_utilization(0, buf.as_ptr(), buf.len(), &mut pct) },
            0
        );

        // Non-zero NVAPI status rejected.
        buf[8..12].copy_from_slice(&1i32.to_le_bytes());
        assert_eq!(
            unsafe {
                spanky_nvapi_parse_pstates_utilization(-1, buf.as_ptr(), buf.len(), &mut pct)
            },
            0
        );
    }

    #[test]
    fn nvapi_thermal_temperature_validates_target_count_and_range() {
        let mut buf = [0u8; 256];
        buf[4..8].copy_from_slice(&1i32.to_le_bytes()); // count = 1
        buf[20..24].copy_from_slice(&64i32.to_le_bytes()); // 64 C
        buf[24..28].copy_from_slice(&1i32.to_le_bytes()); // target = GPU

        let mut temp = -1;
        assert_eq!(
            unsafe {
                spanky_nvapi_parse_thermal_temperature(0, buf.as_ptr(), buf.len(), &mut temp)
            },
            1
        );
        assert_eq!(temp, 64);

        // Non-GPU target (bit 0 clear) rejected.
        buf[24..28].copy_from_slice(&2i32.to_le_bytes());
        assert_eq!(
            unsafe {
                spanky_nvapi_parse_thermal_temperature(0, buf.as_ptr(), buf.len(), &mut temp)
            },
            0
        );

        // Implausible temperatures (<= 5 or >= 150) rejected.
        buf[24..28].copy_from_slice(&1i32.to_le_bytes());
        buf[20..24].copy_from_slice(&5i32.to_le_bytes());
        assert_eq!(
            unsafe {
                spanky_nvapi_parse_thermal_temperature(0, buf.as_ptr(), buf.len(), &mut temp)
            },
            0
        );
        buf[20..24].copy_from_slice(&150i32.to_le_bytes());
        assert_eq!(
            unsafe {
                spanky_nvapi_parse_thermal_temperature(0, buf.as_ptr(), buf.len(), &mut temp)
            },
            0
        );

        // Invalid sensor count (0 or 4) rejected.
        buf[20..24].copy_from_slice(&55i32.to_le_bytes());
        buf[4..8].copy_from_slice(&0i32.to_le_bytes());
        assert_eq!(
            unsafe {
                spanky_nvapi_parse_thermal_temperature(0, buf.as_ptr(), buf.len(), &mut temp)
            },
            0
        );
        buf[4..8].copy_from_slice(&4i32.to_le_bytes());
        assert_eq!(
            unsafe {
                spanky_nvapi_parse_thermal_temperature(0, buf.as_ptr(), buf.len(), &mut temp)
            },
            0
        );
    }

    #[test]
    fn nvapi_failure_retirement_and_abi_policy_checks() {
        let mut next = -1;
        assert_eq!(unsafe { spanky_nvapi_record_failure(0, &mut next) }, 0);
        assert_eq!(next, 1);
        assert_eq!(unsafe { spanky_nvapi_record_failure(1, &mut next) }, 0);
        assert_eq!(next, 2);
        assert_eq!(unsafe { spanky_nvapi_record_failure(2, &mut next) }, 1);
        assert_eq!(next, 0);
        assert_eq!(unsafe { spanky_nvapi_record_failure(-1, &mut next) }, -1);

        assert_eq!(
            spanky_nvapi_validate_abi_policy(256, 72, 0x10000, 68, 0x20000),
            1
        );
        assert_eq!(
            spanky_nvapi_validate_abi_policy(64, 72, 0x10000, 68, 0x20000),
            0
        );
        assert_eq!(
            spanky_nvapi_validate_abi_policy(256, 76, 0x10000, 68, 0x20000),
            0
        );
    }
}
