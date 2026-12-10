use super::*;
use super::part1::*;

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
