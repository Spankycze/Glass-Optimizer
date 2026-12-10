use super::part1::*;
use super::part2::*;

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
        unsafe { spanky_nvapi_parse_pstates_utilization(-1, buf.as_ptr(), buf.len(), &mut pct) },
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
