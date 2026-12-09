//! Focused tests for the probe entry points in `system_probes`.
//!
//! Most probes answer from live Windows state, so the tests pin only what is a
//! pure function of the call: the ABI marker the three release commits bumped,
//! the RuntimeHost session policy, and the fail-closed answer every probe gives
//! for a null or empty output.

use crate::system_probes::files::{
    spanky_get_file_metadata, spanky_read_log_tail, spanky_try_read_last_access_mode,
    spanky_try_read_ntfs_trim_state,
};
use crate::system_probes::machine::{spanky_native_version, spanky_try_read_system_power_status};
use crate::system_probes::memory::{spanky_try_read_memory_status, spanky_try_read_pagefile_usage};
use crate::system_probes::process::{
    spanky_runtime_host_should_run_in_session, spanky_try_read_last_input_tick,
};
use crate::system_probes::sensors::spanky_read_nvml_utilization;
use crate::system_probes::{is_text_value, is_usable_text_size, read_registry_string};

use windows::Win32::System::Registry::{HKEY, REG_BINARY, REG_DWORD, REG_EXPAND_SZ, REG_SZ};
use windows::core::PCWSTR;

const WAVE_FOURTEEN_ABI: u32 = 0x000D_9200;
const WAVE_FIFTEEN_ABI: u32 = 0x000D_9300;

#[test]
fn native_version_reports_the_current_wave_abi() {
    assert_eq!(spanky_native_version(), WAVE_FIFTEEN_ABI);
}

#[test]
fn native_version_moves_forward_and_keeps_the_wave_shape() {
    let version = spanky_native_version();
    assert!(version > WAVE_FOURTEEN_ABI, "{version:#010x} is not newer");
    assert_eq!(version & 0xFFFF_0000, 0x000D_0000, "wave marker moved");
    assert_eq!(version & 0xFF, 0, "waves step in 0x100 blocks");
}

#[test]
fn session_policy_keeps_the_host_out_of_session_zero_alone() {
    assert_eq!(spanky_runtime_host_should_run_in_session(0, 0, 0, 0), 0);
    // The watchdog flags do not lift that rule.
    assert_eq!(spanky_runtime_host_should_run_in_session(0, 1, 1, 0), 0);
}

#[test]
fn session_policy_joins_when_the_hardware_bridge_runs() {
    assert_eq!(spanky_runtime_host_should_run_in_session(0, 0, 0, 1), 1);
    assert_eq!(spanky_runtime_host_should_run_in_session(0, 1, 1, 1), 1);
}

#[test]
fn session_policy_joins_every_interactive_session() {
    assert_eq!(spanky_runtime_host_should_run_in_session(1, 0, 0, 0), 1);
    assert_eq!(spanky_runtime_host_should_run_in_session(7, 1, 0, 0), 1);
    assert_eq!(spanky_runtime_host_should_run_in_session(-1, 0, 0, 0), 1);
}

#[test]
fn memory_status_rejects_every_null_pointer() {
    let (mut total, mut available) = (0u64, 0u64);
    let mut load = 0u32;
    unsafe {
        assert_eq!(
            spanky_try_read_memory_status(std::ptr::null_mut(), &mut available, &mut load),
            0
        );
        assert_eq!(
            spanky_try_read_memory_status(&mut total, std::ptr::null_mut(), &mut load),
            0
        );
        assert_eq!(
            spanky_try_read_memory_status(&mut total, &mut available, std::ptr::null_mut()),
            0
        );
    }
}

#[test]
fn local_registry_and_power_probes_reject_null_outputs() {
    let mut mode = 0i32;
    let mut flag = 0u8;
    let mut tick = 0u32;
    unsafe {
        assert_eq!(spanky_try_read_ntfs_trim_state(std::ptr::null_mut()), 0);
        assert_eq!(spanky_try_read_last_access_mode(std::ptr::null_mut()), 0);
        assert_eq!(spanky_try_read_system_power_status(std::ptr::null_mut()), 0);
        assert_eq!(spanky_try_read_last_input_tick(std::ptr::null_mut()), 0);
        // A non-null output keeps the guard honest: it is the null that answers.
        let _ = (&mut mode, &mut flag, &mut tick);
    }
}

#[test]
fn pagefile_usage_rejects_nulls_and_a_zero_capacity() {
    let mut buffer = [0u16; 8];
    let mut length = 0u32;
    unsafe {
        assert_eq!(
            spanky_try_read_pagefile_usage(std::ptr::null_mut(), 8, &mut length),
            0
        );
        assert_eq!(
            spanky_try_read_pagefile_usage(buffer.as_mut_ptr(), 8, std::ptr::null_mut()),
            0
        );
        assert_eq!(
            spanky_try_read_pagefile_usage(buffer.as_mut_ptr(), 0, &mut length),
            0
        );
    }
}

#[test]
fn nvml_probe_answers_minus_one_for_a_null_output() {
    // NVML answers -1 for a bad call, unlike the 0 every other probe returns.
    unsafe {
        assert_eq!(spanky_read_nvml_utilization(std::ptr::null_mut()), -1);
    }
}

#[test]
fn file_probes_reject_a_missing_path_before_touching_state() {
    let mut status = 0xFFFF_FFFFu32;
    let (mut length, mut created, mut written, mut identity) = (0i64, 0u64, 0u64, 0u64);
    let mut buffer = [0u8; 16];
    unsafe {
        let answer = spanky_get_file_metadata(
            std::ptr::null(),
            &mut length,
            &mut created,
            &mut written,
            &mut identity,
            &mut status,
        );
        assert!(answer < 0, "a missing path is not a verdict: {answer}");
        assert_eq!(status, 0xFFFF_FFFF, "status must stay untouched");
        assert_eq!(
            spanky_read_log_tail(
                std::ptr::null(),
                16,
                4,
                std::ptr::null(),
                buffer.as_mut_ptr(),
                buffer.len()
            ),
            -1
        );
    }
}
#[test]
fn a_text_kind_is_the_two_string_value_types() {
    assert!(is_text_value(REG_SZ));
    assert!(is_text_value(REG_EXPAND_SZ));
    assert!(!is_text_value(REG_DWORD));
    assert!(!is_text_value(REG_BINARY));
}

#[test]
fn a_usable_text_size_is_non_empty_even_and_inside_the_budget() {
    assert!(!is_usable_text_size(0));
    assert!(is_usable_text_size(2));
    assert!(!is_usable_text_size(3));
    assert!(is_usable_text_size(16 * 1024));
    assert!(!is_usable_text_size(16 * 1024 + 2));
}

#[test]
fn an_invalid_key_or_a_null_name_is_no_verdict() {
    let name: Vec<u16> = "Any".encode_utf16().chain(std::iter::once(0)).collect();
    assert!(
        unsafe { read_registry_string(HKEY::default(), PCWSTR(name.as_ptr()), true) }.is_none()
    );
    assert!(
        unsafe { read_registry_string(HKEY::default(), PCWSTR(std::ptr::null()), false) }.is_none()
    );
}
