#![allow(non_snake_case)]

mod adaptive_power_runtime_rules;
mod adaptive_process_load;
mod adaptive_process_sample_metric_window;
mod ai_adaptive_process_scan;
mod ai_automatic_workload_safety;
mod ai_candidates;
mod ai_cpu;
mod ai_cpu_denied;
mod ai_decision;
mod ai_driver_automation;
mod ai_evidence;
mod ai_experiment_lease;
mod ai_fan;
mod ai_gates;
mod ai_journal;
mod ai_journal_read_policy;
mod ai_known_game;
mod ai_maintenance;
mod ai_maintenance_boundary;
mod ai_maintenance_cpu_admission;
mod ai_maintenance_scheduling;
mod ai_maintenance_telemetry;
mod ai_performance;
mod ai_power;
mod ai_process_cpu;
mod ai_reason_text;
mod ai_resource_ops_rules;
mod ai_resource_rules;
mod ai_scheduler_evidence;
mod ai_security_health;
mod ai_smart_runtime;
mod ai_smoothness;
mod ai_tweak_runtime;
mod ai_workload_forecast;
mod ai_workload_stabilizer;
mod appx_inventory;
mod archive_tree;
mod atomic_file;
mod audio_endpoints;
mod audio_enhancements_ownership;
mod audio_tweak_rules;
mod authenticode;
mod background_activity_rules;
mod bcd_store;
mod changelog;
mod cim_read;
mod clixml;
mod context_actions;
mod context_menu_probe;
mod cpu_telemetry;
mod cpu_topology;
mod crash_loop_guard;
mod critical_service;
mod cursor_theme;
mod default_guard;
mod dir_walk;
mod disk_probe;
mod dism_features;
mod dns_udp;
mod dns_upstream;
mod entry_guard;
mod event_log;
mod fan_ai_tick_evidence;
mod fan_curve;
mod fan_profile_rules;
mod fan_watchdog_service_start;
mod firewall;
mod gpu_telemetry;
mod grouping;
mod hid_probe;
mod icmp_echo;
mod interrupt_latency;
mod process_cpu_history;
mod scm_status;
mod smbios_memory;

/// Native path separator, spelled numerically so the source has no escaped literal.
pub(crate) const SEPARATOR: char = 0x5C as char;
mod file_meta;
mod labels;
mod launcher_names;
mod lianli_hid;
mod log_tail;
mod memory_pressure;
mod memory_purge;
mod memory_state;
mod modernizer_services;
mod name_rules;
mod native_titlebar;
mod net_semantics;
mod net_tables;
mod network_diagnostics_rules;
mod network_latency;
mod nic_ab;
mod nic_tuning_rules;
mod ntfs_compression;
mod nvml;
mod observation_policies;
mod pdh_counters;
mod power_alias;
mod power_guard;
mod power_plan_guard_rules;
mod power_scheme;
mod powershell_center_rules;
mod powershell_modules;
mod privileged_gate;
mod process_runner_rules;
mod protected_names;
mod ps_syntax_rules;
mod recommended;
mod reg_batch_restore;
mod reg_values;
mod release_guard;
mod safety_tiers;
mod sensor_sanity_rules;
mod service_catalog;
mod shell_handlers;
mod shell_health;
mod shell_text;
mod spicetify_rules;
mod startup_command;
mod startup_manager_rules;
mod task_command;
mod tasks;
mod telemetry_bridge_rules;
mod temp_sweep;
mod third_party_idle_rules;
mod tool_output;
mod tray_icons;
mod tweak_dependency_rules;
mod tweak_engine_core_rules;
mod tweak_engine_rules;
mod tweak_history_rules;
mod tweak_policy;
mod tweak_preflight;
mod unelevated_launch;
mod upgrade_table;
mod usb_power;
mod user_feature_profile;
mod ver_info;
mod wmi_events;
mod word_class;
mod word_class_table;
mod worker_actions;
mod worker_ipc_security;
mod upstream_rules;
mod repair_diag_rules;
mod update_rules;
mod ffi_rules;
mod ffi_windows_bridges;
mod net_adapters;
mod pnp_devices;
mod process_snapshot;
mod scm_query;
mod storage_volumes;
mod system_probes;

#[repr(C)]
#[derive(Clone, Copy)]
pub struct Guid {
    pub data1: u32,
    pub data2: u16,
    pub data3: u16,
    pub data4: [u8; 8],
}

pub(crate) const TOOL_OUTPUT_LIMIT: usize = 1_048_575;

#[cfg(test)]
pub(crate) use ffi_rules::{
    spanky_gpu_version_newer, spanky_make_absolute_guru3d_utf8, spanky_normalize_nvidia_version_utf8,
};
pub(crate) use process_snapshot::{write_process_snapshot, AdaptiveProcessSnapshotPolicy};
pub(crate) use system_probes::read_registry_string;

pub(crate) fn clean_field(value: String) -> String {
    value.replace(['\t', '\r', '\n'], " ")
}

/// Copies at most `limit` UTF-16 code units of a NUL-terminated string.
/// A missing terminator inside the limit is rejected instead of truncated.
pub(crate) unsafe fn read_bounded_utf16(value: *const u16, limit: usize) -> Option<String> {
    if value.is_null() {
        return None;
    }
    let mut length = 0usize;
    while length <= limit && *value.add(length) != 0 {
        length += 1;
    }
    if length == 0 || length > limit {
        return None;
    }
    Some(String::from_utf16_lossy(std::slice::from_raw_parts(
        value, length,
    )))
}

/// Copies at most `limit` UTF-16 code units and hands back the units
/// themselves. A reader that counts offsets the way a managed string does has
/// to keep them: re-encoding first would move every index after a non-ASCII
/// character. An empty string is a reading; a missing terminator is not.
pub(crate) unsafe fn read_bounded_utf16_units(value: *const u16, limit: usize) -> Option<Vec<u16>> {
    if value.is_null() {
        return None;
    }
    let mut length = 0usize;
    while length <= limit && *value.add(length) != 0 {
        length += 1;
    }
    if length > limit {
        return None;
    }
    Some(std::slice::from_raw_parts(value, length).to_vec())
}

/// Reads a string the way a caller that substitutes an empty text for a null
/// one would pass it: `Some("")` for a null pointer, `None` only when no
/// terminator appears inside the limit.
pub(crate) unsafe fn bounded_utf16_or_empty(value: *const u16, limit: usize) -> Option<String> {
    if value.is_null() {
        return Some(String::new());
    }
    let units = read_bounded_utf16_units(value, limit)?;
    Some(String::from_utf16_lossy(&units))
}

/// Two-step UTF-8 ABI: a null buffer with zero capacity reports the negative
/// required length, anything else copies when the caller supplied room.
pub(crate) unsafe fn emit_cim_rows(output: String, buffer: *mut u8, capacity: usize) -> isize {
    if buffer.is_null() {
        return if capacity == 0 {
            -(output.len() as isize)
        } else {
            -1
        };
    }
    if capacity < output.len() {
        return -(output.len() as isize);
    }
    std::ptr::copy_nonoverlapping(output.as_ptr(), buffer, output.len());
    output.len() as isize
}

/// Writes NUL-terminated UTF-8 with the two-step negative-capacity convention.
/// A short or null buffer returns at most -2, reserving -1 for errors.
/// A successful write returns the byte count excluding the terminator.
///
/// # Safety
/// A non-null `out_buf` must be valid for writes of `out_cap` bytes and must
/// not overlap `text` when a write occurs.
pub(crate) unsafe fn write_utf8_buffer(text: &str, out_buf: *mut u8, out_cap: usize) -> isize {
    let bytes = text.as_bytes();
    let required = bytes.len().saturating_add(1);
    if out_buf.is_null() || out_cap < required {
        return -(required.max(2) as isize);
    }
    if !bytes.is_empty() {
        std::ptr::copy_nonoverlapping(bytes.as_ptr(), out_buf, bytes.len());
    }
    *out_buf.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Writes NUL-terminated UTF-8 into the caller's buffer the way the text
/// exports of this batch do: a too-small or null buffer answers the exact
/// negative capacity, a completed write answers the byte count it placed.
/// An empty answer is a verdict of its own, distinct from the `-1` no verdict,
/// and only reachable when the caller brought room for the terminator.
pub(crate) unsafe fn write_text(text: &str, buffer: *mut u8, capacity: usize) -> isize {
    let bytes = text.as_bytes();
    let required = bytes.len().saturating_add(1);
    if buffer.is_null() || capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Writes NUL-terminated UTF-8 into the caller's buffer with a size query: a
/// null buffer or zero capacity answers the positive count the caller has to
/// bring, a short buffer answers its negative, and a completed write answers the
/// bytes it placed before the terminator.
pub(crate) unsafe fn write_text_query(text: &str, buffer: *mut u8, capacity: usize) -> isize {
    let bytes = text.as_bytes();
    let required = bytes.len().saturating_add(1);
    if required > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity == 0 {
        return required as isize;
    }
    if capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}


/// Turns a yes/no rule into the verdict the ABI answers with, keeping the
/// absence of a verdict distinct from a `0`.
pub(crate) fn verdict(answer: Option<bool>) -> i32 {
    match answer {
        Some(true) => 1,
        Some(false) => 0,
        None => -1,
    }
}

#[cfg(test)]
mod text_argument_tests {
    use super::bounded_utf16_or_empty;
    use crate::process_snapshot::push_utf16_lossy;
    use crate::pdh_counters::is_valid_logical_cpu_name;

    /// A managed caller that writes `device.Class ?? string.Empty` hands over a
    /// null pointer, and the rule it calls must see the empty text it would
    /// have compared itself - not an absent answer.
    #[test]
    fn a_missing_text_reads_as_empty_and_a_present_one_as_itself() {
        let missing = unsafe { bounded_utf16_or_empty(std::ptr::null(), 255) };
        assert_eq!(missing.as_deref(), Some(""));
        let text: Vec<u16> = "Display".encode_utf16().chain(std::iter::once(0)).collect();
        let present = unsafe { bounded_utf16_or_empty(text.as_ptr(), 255) };
        assert_eq!(present.as_deref(), Some("Display"));
    }

    #[test]
    fn logical_cpu_name_validation_matches_pdh_group_and_index_rules() {
        let to_u16 = |s: &str| -> Vec<u16> { s.encode_utf16().collect() };
        assert!(is_valid_logical_cpu_name(&to_u16("0")));
        assert!(is_valid_logical_cpu_name(&to_u16("0,15")));
        assert!(is_valid_logical_cpu_name(&to_u16("1,31")));
        assert!(!is_valid_logical_cpu_name(&to_u16("")));
        assert!(!is_valid_logical_cpu_name(&to_u16("_Total")));
        assert!(!is_valid_logical_cpu_name(&to_u16("0,_Total")));
        assert!(!is_valid_logical_cpu_name(&to_u16(",0")));
        assert!(!is_valid_logical_cpu_name(&to_u16("0,")));
        assert!(!is_valid_logical_cpu_name(&to_u16("-1")));
        assert!(!is_valid_logical_cpu_name(&to_u16("999999999999")));
    }

    #[test]
    fn push_utf16_lossy_handles_ascii_unicode_and_unpaired_surrogates() {
        let mut out = String::new();
        let ascii: Vec<u16> = "svchost".encode_utf16().collect();
        push_utf16_lossy(&mut out, &ascii);
        assert_eq!(out, "svchost");

        out.clear();
        let unicode: Vec<u16> = "Přehled".encode_utf16().collect();
        push_utf16_lossy(&mut out, &unicode);
        assert_eq!(out, "Přehled");

        out.clear();
        push_utf16_lossy(&mut out, &[b'A' as u16, 0xD800, b'B' as u16]);
        assert_eq!(out, "A\u{FFFD}B");
    }
}
