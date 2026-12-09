use std::ffi::c_void;
use std::ptr::null_mut;

use windows::core::PCWSTR;
use windows::Win32::System::ProcessStatus::ENUM_PAGE_FILE_INFORMATION;
use windows::Win32::System::Registry::HKEY;

use super::events::spanky_wmi_events_start;
use super::files::{spanky_get_file_metadata, spanky_read_journal_tail, spanky_read_log_tail};
use super::machine::{
    spanky_get_system_identity_utf8, spanky_native_version,
    spanky_runtime_host_should_run_in_session,
    spanky_try_read_last_input_tick, spanky_try_read_local_printer_usage,
    spanky_try_read_system_power_status, spanky_try_read_system_times,
};
use super::memory::{
    pagefile_usage_callback, spanky_try_read_automatic_managed_pagefile,
    spanky_try_read_last_access_mode, spanky_try_read_memory_state,
    spanky_try_read_memory_status, spanky_try_read_ntfs_trim_state,
    spanky_try_read_pagefile_usage, spanky_try_read_physical_memory, PagefileUsageBuffer,
};
use super::process::{
    spanky_try_read_current_process_cpu_ticks, spanky_try_read_current_process_handle_count,
    spanky_try_read_current_process_working_set, spanky_try_read_foreground_window_identity,
};
use super::sensors::{
    spanky_lianli_read_fan_rpms, spanky_read_nvml_temperature, spanky_read_nvml_utilization,
};
use super::signing::{
    spanky_authenticode_signer_utf8, spanky_authenticode_verify, spanky_probe_file_signed,
};
use super::{read_registry_dword, read_registry_string};

use crate::{authenticode, file_meta, wmi_events};

/// The managed host pins the same handshake value in
/// `RustNativeCore.UpdateRules.cs`, so a wave that moves one side alone fails
/// here instead of at the first refused probe.
const PINNED_ABI: u32 = 0x000D_9300;

const PAGE_BYTES: u64 = 4096;

fn units(value: &str) -> Vec<u16> {
    value.encode_utf16().chain(std::iter::once(0)).collect()
}

fn page_file() -> PagefileUsageBuffer {
    PagefileUsageBuffer {
        entries: Vec::new(),
        page_size: PAGE_BYTES,
    }
}

/// Feeds one `EnumPageFilesW` record to the callback the way `EnumPageFilesW`
/// does, so the rendered text is the one the caller receives.
fn push_page_file(
    buffer: &mut PagefileUsageBuffer,
    name: &[u16],
    total_pages: usize,
    used_pages: usize,
) -> bool {
    let info = ENUM_PAGE_FILE_INFORMATION {
        TotalSize: total_pages,
        TotalInUse: used_pages,
        ..Default::default()
    };
    let answer = unsafe {
        pagefile_usage_callback(
            (buffer as *mut PagefileUsageBuffer).cast::<c_void>(),
            (&info as *const ENUM_PAGE_FILE_INFORMATION).cast_mut(),
            PCWSTR(name.as_ptr()),
        )
    };
    answer.as_bool()
}

#[test]
fn version_reports_the_abi_the_managed_host_pins() {
    assert_eq!(spanky_native_version(), PINNED_ABI);
}

#[test]
fn session_policy_runs_only_where_the_managed_host_runs() {
    assert_eq!(spanky_runtime_host_should_run_in_session(0, 0, 0, 0), 0);
    assert_eq!(spanky_runtime_host_should_run_in_session(1, 0, 0, 0), 1);
    // The two watchdog flags are advisory; only the session and the hardware
    // bridge decide whether this host belongs in the session at all.
    assert_eq!(spanky_runtime_host_should_run_in_session(1, 1, 1, 0), 1);
    assert_eq!(spanky_runtime_host_should_run_in_session(0, 1, 1, 0), 0);
    assert_eq!(spanky_runtime_host_should_run_in_session(0, 0, 0, 1), 1);
}

#[test]
fn pagefile_entries_report_used_and_total_megabytes() {
    let mut buffer = page_file();
    assert!(push_page_file(
        &mut buffer,
        &units(r"C:\pagefile.sys"),
        512,
        256
    ));
    // Pages are converted with the page size the probe read, and 1025 pages of
    // 4 KiB truncate to 4 MiB rather than rounding up to 5.
    assert!(push_page_file(
        &mut buffer,
        &units(r"D:\pagefile.sys"),
        1025,
        1025
    ));
    assert_eq!(
        buffer.entries,
        vec![
            r"C:\pagefile.sys: 1/2 MB".to_string(),
            r"D:\pagefile.sys: 4/4 MB".to_string(),
        ]
    );
}

#[test]
fn pagefile_entry_refuses_an_unusable_record() {
    let mut buffer = page_file();
    let name = units(r"C:\pagefile.sys");
    let info = ENUM_PAGE_FILE_INFORMATION::default();
    let context = (&mut buffer as *mut PagefileUsageBuffer).cast::<c_void>();
    let record = (&info as *const ENUM_PAGE_FILE_INFORMATION).cast_mut();
    unsafe {
        assert!(
            !pagefile_usage_callback(std::ptr::null_mut(), record, PCWSTR(name.as_ptr())).as_bool()
        );
        assert!(
            !pagefile_usage_callback(context, std::ptr::null_mut(), PCWSTR(name.as_ptr()))
                .as_bool()
        );
        assert!(!pagefile_usage_callback(context, record, PCWSTR::null()).as_bool());
    }
    // A name that never terminates inside the probe's 32 KiB window is refused
    // instead of being read past its own end.
    assert!(!push_page_file(
        &mut buffer,
        &vec![u16::from(b'A'); 32_769],
        512,
        256
    ));
    assert!(buffer.entries.is_empty());
}

#[test]
fn registry_readers_refuse_a_key_that_could_not_be_opened() {
    let name = units("NtfsDisableDeleteNotify");
    let mut value = 7;
    let dword = unsafe { read_registry_dword(HKEY::default(), PCWSTR(name.as_ptr()), &mut value) };
    assert!(!dword);
    assert_eq!(value, 7, "a refused read must keep the caller's value");
    let text = unsafe { read_registry_string(HKEY::default(), PCWSTR(name.as_ptr()), true) };
    assert!(text.is_none());
}

#[test]
fn probe_exports_answer_no_verdict_for_a_missing_path() {
    unsafe {
        assert_eq!(
            spanky_read_log_tail(std::ptr::null(), 4096, 32, std::ptr::null(), null_mut(), 0),
            -1
        );
        assert_eq!(
            spanky_read_journal_tail(std::ptr::null(), 32, 4096, std::ptr::null(), null_mut(), 0),
            -1
        );
        assert_eq!(
            spanky_authenticode_verify(std::ptr::null(), null_mut(), 0, null_mut()),
            authenticode::REFUSED_ARGS
        );
        assert_eq!(
            spanky_probe_file_signed(std::ptr::null()),
            authenticode::PROBE_BAD_ARGS
        );
        assert_eq!(
            spanky_authenticode_signer_utf8(std::ptr::null(), null_mut(), 0, null_mut()),
            authenticode::METADATA_BAD_ARGS
        );
        assert_eq!(
            spanky_get_file_metadata(
                std::ptr::null(),
                null_mut(),
                null_mut(),
                null_mut(),
                null_mut(),
                null_mut()
            ),
            file_meta::INDETERMINATE
        );
        assert_eq!(
            spanky_wmi_events_start(std::ptr::null(), std::ptr::null(), None),
            wmi_events::REFUSED_COM
        );
    }
}

#[test]
fn probe_exports_refuse_missing_arguments_or_output_storage() {
    let mut rpms = [0u32; 4];
    let mut detail_a = 0u32;
    let mut detail_b = 0u32;
    unsafe {
        assert_eq!(
            spanky_lianli_read_fan_rpms(0, rpms.as_mut_ptr(), &mut detail_a, &mut detail_b),
            -1
        );
        assert_eq!(
            spanky_lianli_read_fan_rpms(-1, rpms.as_mut_ptr(), &mut detail_a, &mut detail_b),
            -1
        );
        assert_eq!(
            spanky_lianli_read_fan_rpms(1, null_mut(), &mut detail_a, &mut detail_b),
            -1
        );
        assert_eq!(spanky_read_nvml_utilization(null_mut()), -1);
        assert_eq!(spanky_read_nvml_temperature(null_mut()), -1);
        assert_eq!(
            spanky_try_read_memory_status(null_mut(), null_mut(), null_mut()),
            0
        );
        assert_eq!(spanky_try_read_ntfs_trim_state(null_mut()), 0);
        assert_eq!(spanky_try_read_last_access_mode(null_mut()), 0);
        assert_eq!(
            spanky_try_read_memory_state(
                null_mut(),
                null_mut(),
                null_mut(),
                null_mut(),
                null_mut(),
                null_mut()
            ),
            0
        );
        assert_eq!(spanky_try_read_automatic_managed_pagefile(null_mut()), 0);
        assert_eq!(spanky_try_read_last_input_tick(null_mut()), 0);
        assert_eq!(spanky_try_read_current_process_cpu_ticks(null_mut()), 0);
        assert_eq!(spanky_try_read_current_process_handle_count(null_mut()), 0);
        assert_eq!(spanky_try_read_current_process_working_set(null_mut()), 0);
        assert_eq!(spanky_try_read_system_power_status(null_mut()), 0);
        assert_eq!(spanky_try_read_physical_memory(null_mut(), null_mut()), 0);
        assert_eq!(
            spanky_try_read_system_times(null_mut(), null_mut(), null_mut()),
            0
        );
        assert_eq!(
            spanky_try_read_foreground_window_identity(null_mut(), null_mut()),
            0
        );
        assert_eq!(
            spanky_try_read_local_printer_usage(null_mut(), null_mut()),
            0
        );
    }
}

#[test]
fn text_probes_refuse_a_buffer_without_room() {
    let mut identity = [0u8; 8];
    let mut pagefile = [0u16; 8];
    let mut length = 99u32;
    unsafe {
        // A zero capacity is answered before the registry or the spooler is
        // touched, so nothing is written and nothing is measured.
        assert_eq!(spanky_get_system_identity_utf8(identity.as_mut_ptr(), 0), 0);
        assert_eq!(
            spanky_try_read_pagefile_usage(pagefile.as_mut_ptr(), 0, &mut length),
            0
        );
    }
    assert_eq!(length, 99, "a refused read must keep the caller's length");
}
