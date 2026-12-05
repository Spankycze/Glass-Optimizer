#![allow(non_snake_case)]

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
mod ai_scheduler_evidence;
mod ai_smart_runtime;
mod ai_smoothness;
mod ai_workload_forecast;
mod ai_workload_stabilizer;
mod appx_inventory;
mod archive_tree;
mod audio_endpoints;
mod audio_enhancements_ownership;
mod authenticode;
mod bcd_store;
mod changelog;
mod cim_read;
mod clixml;
mod cpu_telemetry;
mod critical_service;
mod default_guard;
mod dir_walk;
mod dism_features;
mod dns_udp;
mod dns_upstream;
mod entry_guard;
mod event_log;
mod fan_ai_tick_evidence;
mod fan_curve;
mod fan_watchdog_service_start;
mod firewall;
mod gpu_telemetry;
mod grouping;
mod icmp_echo;
mod process_cpu_history;

/// Native path separator, spelled numerically so the source has no escaped literal.
const SEPARATOR: char = 0x5C as char;
mod file_meta;
mod labels;
mod launcher_names;
mod log_tail;
mod modernizer_services;
mod name_rules;
mod net_semantics;
mod net_tables;
mod network_latency;
mod nic_ab;
mod ntfs_compression;
mod nvml;
mod observation_policies;
mod power_alias;
mod power_guard;
mod powershell_modules;
mod privileged_gate;
mod protected_names;
mod recommended;
mod reg_values;
mod release_guard;
mod safety_tiers;
mod service_catalog;
mod shell_handlers;
mod shell_text;
mod startup_command;
mod task_command;
mod tasks;
mod temp_sweep;
mod tool_output;
mod tray_icons;
mod tweak_dependency_rules;
mod upgrade_table;
mod usb_power;
mod ver_info;
mod wmi_events;
mod word_class;
mod word_class_table;
mod worker_actions;

/// Tool output is a few kilobytes; this bound only stops a runaway pointer.
const TOOL_OUTPUT_LIMIT: usize = 1_048_575;

use std::collections::HashSet;
use std::ffi::c_void;
use std::ptr::null_mut;
use windows::core::PCWSTR;
use windows::Win32::Devices::DeviceAndDriverInstallation::{
    CM_Disable_DevNode, CM_Enable_DevNode, CM_Get_DevNode_Status, CM_Locate_DevNodeW,
    CM_Uninstall_DevNode, SetupDiClassGuidsFromNameW, SetupDiDestroyDeviceInfoList,
    SetupDiEnumDeviceInfo, SetupDiEnumDeviceInterfaces, SetupDiGetClassDevsW,
    SetupDiGetDeviceInstanceIdW, SetupDiGetDeviceInterfaceDetailW,
    SetupDiGetDeviceRegistryPropertyW, SetupDiOpenDevRegKey, CM_DEVNODE_STATUS_FLAGS,
    CM_LOCATE_DEVNODE_NORMAL, CM_LOCATE_DEVNODE_PHANTOM, CM_PROB, DIGCF_ALLCLASSES,
    DIGCF_DEVICEINTERFACE, DIGCF_PRESENT, DN_DEVICE_DISCONNECTED, HDEVINFO,
    SETUP_DI_GET_CLASS_DEVS_FLAGS, SETUP_DI_REGISTRY_PROPERTY, SPDRP_CLASS, SPDRP_DEVICEDESC,
    SPDRP_FRIENDLYNAME, SPDRP_MFG, SP_DEVICE_INTERFACE_DATA, SP_DEVICE_INTERFACE_DETAIL_DATA_W,
    SP_DEVINFO_DATA,
};
use windows::Win32::Devices::HumanInterfaceDevice::{
    HidD_FreePreparsedData, HidD_GetAttributes, HidD_GetHidGuid, HidD_GetInputReport,
    HidD_GetPreparsedData, HidD_SetFeature, HidP_GetCaps, HIDD_ATTRIBUTES, HIDP_CAPS,
    PHIDP_PREPARSED_DATA,
};
use windows::Win32::Foundation::{
    CloseHandle, GetLastError, LocalFree, ERROR_NO_MORE_ITEMS, ERROR_SUCCESS, HANDLE, HLOCAL,
};
use windows::Win32::Graphics::Printing::{EnumPrintersW, PRINTER_ENUM_LOCAL, PRINTER_INFO_2W};
use windows::Win32::NetworkManagement::IpHelper::{
    GetAdaptersAddresses, GetIpInterfaceEntry, SetIpInterfaceEntry, GAA_FLAG_INCLUDE_GATEWAYS,
    GAA_FLAG_SKIP_ANYCAST, GAA_FLAG_SKIP_DNS_SERVER, GAA_FLAG_SKIP_MULTICAST,
    GAA_FLAG_SKIP_UNICAST, IP_ADAPTER_ADDRESSES_LH, IP_ADAPTER_UNICAST_ADDRESS_LH,
    MIB_IPINTERFACE_ROW,
};
use windows::Win32::Storage::FileSystem::{
    CreateFileW, GetDiskFreeSpaceExW, GetDriveTypeW, GetLogicalDrives, GetVolumeInformationW,
    FILE_ATTRIBUTE_NORMAL, FILE_SHARE_READ, FILE_SHARE_WRITE, OPEN_EXISTING,
};
use windows::Win32::System::Diagnostics::ToolHelp::{
    CreateToolhelp32Snapshot, Process32FirstW, Process32NextW, Thread32First, Thread32Next,
    PROCESSENTRY32W, TH32CS_SNAPPROCESS, TH32CS_SNAPTHREAD, THREADENTRY32,
};
use windows::Win32::System::Ioctl::{
    PropertyStandardQuery, StorageDeviceProperty, StorageDeviceTemperatureProperty,
    GET_LENGTH_INFORMATION, GUID_DEVINTERFACE_DISK, IOCTL_DISK_GET_LENGTH_INFO,
    IOCTL_STORAGE_GET_DEVICE_NUMBER, IOCTL_STORAGE_QUERY_PROPERTY, STORAGE_DEVICE_NUMBER,
    STORAGE_PROPERTY_QUERY, STORAGE_TEMPERATURE_DATA_DESCRIPTOR, STORAGE_TEMPERATURE_INFO,
};
use windows::Win32::System::Performance::{
    PdhAddEnglishCounterW, PdhCloseQuery, PdhCollectQueryData, PdhGetFormattedCounterArrayW,
    PdhGetFormattedCounterValue, PdhOpenQueryW, PDH_FMT_COUNTERVALUE, PDH_FMT_COUNTERVALUE_ITEM_W,
    PDH_FMT_DOUBLE, PDH_HCOUNTER, PDH_HQUERY,
};
use windows::Win32::System::ProcessStatus::{
    EnumPageFilesW, GetProcessMemoryInfo, ENUM_PAGE_FILE_INFORMATION, PROCESS_MEMORY_COUNTERS,
};
use windows::Win32::System::Registry::{
    RegCloseKey, RegQueryValueExW, HKEY, KEY_READ, REG_BINARY, REG_DWORD, REG_EXPAND_SZ, REG_SZ,
    REG_VALUE_TYPE,
};
use windows::Win32::System::SystemInformation::{
    GetPhysicallyInstalledSystemMemory, GetSystemFirmwareTable, GetSystemInfo,
    FIRMWARE_TABLE_PROVIDER, SYSTEM_INFO,
};
use windows::Win32::System::SystemInformation::{GlobalMemoryStatusEx, MEMORYSTATUSEX};
use windows::Win32::System::Threading::{
    GetProcessTimes, OpenProcess, PROCESS_QUERY_LIMITED_INFORMATION,
};
use windows::Win32::System::WindowsProgramming::SYSTEM_PROCESS_INFORMATION;
use windows::Win32::System::IO::DeviceIoControl;
use windows::Win32::UI::Input::KeyboardAndMouse::{GetLastInputInfo, LASTINPUTINFO};

#[repr(C)]
#[derive(Clone, Copy)]
pub struct Guid {
    pub data1: u32,
    pub data2: u16,
    pub data3: u16,
    pub data4: [u8; 8],
}

unsafe fn disk_string(bytes: &[u8], offset: u32) -> String {
    let start = offset as usize;
    if start == 0 || start >= bytes.len() {
        return String::new();
    }
    let end = bytes[start..]
        .iter()
        .position(|x| *x == 0)
        .map(|x| start + x)
        .unwrap_or(bytes.len());
    clean_field(
        String::from_utf8_lossy(&bytes[start..end])
            .trim()
            .to_string(),
    )
}

fn disk_bus_name(bus: u32) -> &'static str {
    match bus {
        1 => "SCSI",
        2 => "ATAPI",
        3 => "ATA",
        4 => "IEEE1394",
        5 => "SSA",
        6 => "FibreChannel",
        7 => "USB",
        8 => "RAID",
        9 => "iSCSI",
        10 => "SAS",
        11 => "SATA",
        12 => "SD",
        13 => "MMC",
        14 => "Virtual",
        15 => "FileBackedVirtual",
        16 => "Spaces",
        17 => "NVMe",
        18 => "SCM",
        19 => "UFS",
        _ => "Unknown",
    }
}

fn interface_detail_path(detail: &[u8]) -> Option<String> {
    // SetupAPI writes the path either directly after cbSize or after the union alignment.
    for offset in [4usize, 8usize] {
        if offset + 2 > detail.len() {
            continue;
        }
        let mut units = Vec::with_capacity((detail.len() - offset) / 2);
        let mut cursor = offset;
        while cursor + 1 < detail.len() {
            let unit = u16::from_le_bytes([detail[cursor], detail[cursor + 1]]);
            if unit == 0 {
                break;
            }
            units.push(unit);
            cursor += 2;
        }
        let candidate = String::from_utf16_lossy(&units);
        if candidate.starts_with("\\\\?\\") || candidate.starts_with("\\??\\") {
            return Some(candidate);
        }
    }
    None
}

fn disk_instance_id(path: &str) -> String {
    let trimmed = path
        .trim_start_matches("\\\\?\\")
        .trim_start_matches("\\??\\");
    let without_interface = trimmed
        .rsplit_once('#')
        .map(|(head, _)| head)
        .unwrap_or(trimmed);
    without_interface.to_uppercase().replace('#', "\\")
}

unsafe fn enumerate_physical_disks() -> String {
    use std::fmt::Write;

    let Ok(set) = SetupDiGetClassDevsW(
        Some(&GUID_DEVINTERFACE_DISK),
        PCWSTR::null(),
        None,
        DIGCF_PRESENT | DIGCF_DEVICEINTERFACE,
    ) else {
        return String::new();
    };
    let mut output = String::with_capacity(16 * 1024);
    let mut member = 0u32;
    loop {
        let mut interface = SP_DEVICE_INTERFACE_DATA {
            cbSize: std::mem::size_of::<SP_DEVICE_INTERFACE_DATA>() as u32,
            ..Default::default()
        };
        if SetupDiEnumDeviceInterfaces(set, None, &GUID_DEVINTERFACE_DISK, member, &mut interface)
            .is_err()
        {
            break;
        }
        member += 1;
        let mut required = 0u32;
        let _ =
            SetupDiGetDeviceInterfaceDetailW(set, &interface, None, 0, Some(&mut required), None);
        if !(8..=64 * 1024).contains(&required) {
            continue;
        }
        let words = (required as usize).div_ceil(4);
        let mut detail_words = vec![0u32; words];
        detail_words[0] = 8;
        // Windows 10.0.26300 answers ERROR_INVALID_USER_BUFFER when a devnode is
        // supplied here, so the devnode is located from the parsed instance id instead.
        if SetupDiGetDeviceInterfaceDetailW(
            set,
            &interface,
            Some(
                detail_words
                    .as_mut_ptr()
                    .cast::<SP_DEVICE_INTERFACE_DETAIL_DATA_W>(),
            ),
            required,
            Some(&mut required),
            None,
        )
        .is_err()
        {
            continue;
        }
        let detail = std::slice::from_raw_parts(
            detail_words.as_ptr().cast::<u8>(),
            (required as usize).min(detail_words.len() * 4),
        );
        let Some(path) = interface_detail_path(detail) else {
            continue;
        };
        let instance = disk_instance_id(&path);
        let wide_path: Vec<u16> = path.encode_utf16().chain(std::iter::once(0)).collect();
        // The disk number and length ioctls need read access, which a non-elevated
        // caller is denied; the attribute-only handle still yields the descriptor.
        let mut handle = None;
        for access in [0x8000_0000, 0] {
            if let Ok(opened) = CreateFileW(
                PCWSTR(wide_path.as_ptr()),
                access,
                FILE_SHARE_READ | FILE_SHARE_WRITE,
                None,
                OPEN_EXISTING,
                FILE_ATTRIBUTE_NORMAL,
                None,
            ) {
                handle = Some(opened);
                break;
            }
        }
        let Some(handle) = handle else {
            continue;
        };
        let mut number_bytes = [0u8; std::mem::size_of::<STORAGE_DEVICE_NUMBER>()];
        let mut descriptor = vec![0u8; 4096];
        let query = STORAGE_PROPERTY_QUERY {
            PropertyId: StorageDeviceProperty,
            QueryType: PropertyStandardQuery,
            ..Default::default()
        };
        let mut returned = 0u32;
        let number_ok = DeviceIoControl(
            handle,
            IOCTL_STORAGE_GET_DEVICE_NUMBER,
            None,
            0,
            Some(number_bytes.as_mut_ptr().cast()),
            number_bytes.len() as u32,
            Some(&mut returned),
            None,
        )
        .is_ok()
            && returned as usize >= number_bytes.len();
        returned = 0;
        let descriptor_ok = DeviceIoControl(
            handle,
            IOCTL_STORAGE_QUERY_PROPERTY,
            Some((&query as *const STORAGE_PROPERTY_QUERY).cast()),
            std::mem::size_of::<STORAGE_PROPERTY_QUERY>() as u32,
            Some(descriptor.as_mut_ptr().cast()),
            descriptor.len() as u32,
            Some(&mut returned),
            None,
        )
        .is_ok();
        let descriptor_length = returned as usize;
        returned = 0;
        let mut length = [0u8; std::mem::size_of::<GET_LENGTH_INFORMATION>()];
        let length_ok = DeviceIoControl(
            handle,
            IOCTL_DISK_GET_LENGTH_INFO,
            None,
            0,
            Some(length.as_mut_ptr().cast()),
            length.len() as u32,
            Some(&mut returned),
            None,
        )
        .is_ok()
            && returned as usize >= length.len();
        let temperature = read_disk_temperature(handle);
        let _ = CloseHandle(handle);
        if !descriptor_ok || descriptor_length < 36 {
            continue;
        }
        // The disk number and length ioctls need read access a non-elevated caller
        // does not get, so the enumeration position stands in for the disk number.
        let (device_number, partition_number) = if number_ok {
            let number = *(number_bytes.as_ptr().cast::<STORAGE_DEVICE_NUMBER>());
            (number.DeviceNumber, number.PartitionNumber)
        } else {
            (member - 1, 0u32)
        };
        let length_bytes = if length_ok {
            i64::from_ne_bytes(length[0..8].try_into().unwrap())
        } else {
            0
        };
        let descriptor_size = u32::from_ne_bytes(descriptor[4..8].try_into().unwrap()) as usize;
        if descriptor_size < 36 || descriptor_size > descriptor_length {
            continue;
        }
        let descriptor = &descriptor[..descriptor_size];
        let bus = disk_bus_name(u32::from_ne_bytes(descriptor[28..32].try_into().unwrap()));
        let model = disk_string(
            descriptor,
            u32::from_ne_bytes(descriptor[16..20].try_into().unwrap()),
        );
        let firmware = disk_string(
            descriptor,
            u32::from_ne_bytes(descriptor[20..24].try_into().unwrap()),
        );
        let pnp = instance;
        let wide_instance: Vec<u16> = pnp.encode_utf16().chain(std::iter::once(0)).collect();
        let mut dev_inst = 0u32;
        let located = CM_Locate_DevNodeW(
            &mut dev_inst,
            PCWSTR(wide_instance.as_ptr()),
            CM_LOCATE_DEVNODE_NORMAL,
        )
        .0 == 0;
        let mut dev_status = CM_DEVNODE_STATUS_FLAGS(0);
        let mut problem = CM_PROB(0);
        let status = if located
            && CM_Get_DevNode_Status(&mut dev_status, &mut problem, dev_inst, 0).0 == 0
        {
            if problem.0 == 0 {
                "OK"
            } else {
                "Error"
            }
        } else {
            "Unknown"
        };
        let _ = writeln!(
            output,
            "{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}",
            device_number,
            model,
            bus,
            status,
            length_bytes,
            firmware,
            pnp,
            partition_number,
            temperature
                .map(|value| value.to_string())
                .unwrap_or_default()
        );
    }
    let _ = SetupDiDestroyDeviceInfoList(set);
    output
}

unsafe fn read_disk_temperature(handle: windows::Win32::Foundation::HANDLE) -> Option<i16> {
    let query = STORAGE_PROPERTY_QUERY {
        PropertyId: StorageDeviceTemperatureProperty,
        QueryType: PropertyStandardQuery,
        ..Default::default()
    };
    let mut descriptor = vec![0u8; 16 * 1024];
    let mut returned = 0u32;
    if DeviceIoControl(
        handle,
        IOCTL_STORAGE_QUERY_PROPERTY,
        Some((&query as *const STORAGE_PROPERTY_QUERY).cast()),
        std::mem::size_of::<STORAGE_PROPERTY_QUERY>() as u32,
        Some(descriptor.as_mut_ptr().cast()),
        descriptor.len() as u32,
        Some(&mut returned),
        None,
    )
    .is_err()
        || (returned as usize) < std::mem::size_of::<STORAGE_TEMPERATURE_DATA_DESCRIPTOR>()
    {
        return None;
    }
    let version = u32::from_ne_bytes(descriptor[0..4].try_into().ok()?) as usize;
    let reported_size = u32::from_ne_bytes(descriptor[4..8].try_into().ok()?) as usize;
    let info_count = u16::from_ne_bytes(descriptor[12..14].try_into().ok()?) as usize;
    let info_offset = std::mem::offset_of!(STORAGE_TEMPERATURE_DATA_DESCRIPTOR, TemperatureInfo);
    let info_size = std::mem::size_of::<STORAGE_TEMPERATURE_INFO>();
    if version < info_offset
        || version > returned as usize
        || version > reported_size
        || reported_size > returned as usize
        || reported_size < info_offset
        || info_count > (reported_size - info_offset) / info_size
        || info_offset + info_count * info_size != reported_size
    {
        return None;
    }
    for index in 0..info_count {
        let offset = info_offset + index * info_size;
        let sensor_index = u16::from_ne_bytes(descriptor[offset..offset + 2].try_into().ok()?);
        if sensor_index != 0 {
            continue;
        }
        let temperature = i16::from_ne_bytes(descriptor[offset + 2..offset + 4].try_into().ok()?);
        return (temperature > 0 && temperature < 200).then_some(temperature);
    }
    None
}

fn clean_field(value: String) -> String {
    value.replace(['\t', '\r', '\n'], " ")
}

/// Reads one SetupAPI property into the caller's scratch buffer. An enumeration
/// asks for several properties per device, and a fresh buffer for each one made
/// allocation, not the syscalls, the dominant cost.
unsafe fn property_into(
    set: HDEVINFO,
    data: &SP_DEVINFO_DATA,
    property: SETUP_DI_REGISTRY_PROPERTY,
    buffer: &mut Vec<u16>,
) -> String {
    if buffer.is_empty() {
        buffer.resize(2048, 0);
    }
    // Keep the byte buffer aligned for UTF-16 returned by SetupAPI.
    let mut required = 0u32;
    let bytes = std::slice::from_raw_parts_mut(
        buffer.as_mut_ptr().cast::<u8>(),
        std::mem::size_of_val(buffer.as_slice()),
    );
    if SetupDiGetDeviceRegistryPropertyW(
        set,
        data,
        property,
        None,
        Some(bytes),
        Some(&mut required),
    )
    .is_err()
    {
        return String::new();
    }
    let units = (required as usize / 2).min(buffer.len());
    let slice = &buffer[..units];
    let end = slice.iter().position(|&x| x == 0).unwrap_or(slice.len());
    clean_field(String::from_utf16_lossy(&slice[..end]))
}

#[derive(Clone, Copy, PartialEq, Eq)]
enum PresentDeviceFilter {
    All,
    UsbHidCandidates,
}

// .NET OrdinalIgnoreCase has no non-ASCII-to-ASCII folds for these letters.
fn ascii_prefix_may_match(text: &str, prefix: &str) -> bool {
    text.get(..prefix.len())
        .is_some_and(|value| value.eq_ignore_ascii_case(prefix))
}

fn ascii_contains_may_match(text: &str, needle: &str) -> bool {
    text.as_bytes()
        .windows(needle.len())
        .any(|value| value.eq_ignore_ascii_case(needle.as_bytes()))
}

fn is_usb_hid_candidate(instance: &str, class: &str, name: &str) -> bool {
    ascii_prefix_may_match(instance, "USB\\")
        || ascii_prefix_may_match(instance, "HID\\")
        || class.eq_ignore_ascii_case("USB")
        || class.eq_ignore_ascii_case("HIDClass")
        || class.eq_ignore_ascii_case("Keyboard")
        || class.eq_ignore_ascii_case("Mouse")
        || ascii_contains_may_match(name, "USB")
        || ascii_contains_may_match(name, "HID")
}

unsafe fn enumerate_devices(filter: PresentDeviceFilter) -> Option<String> {
    use std::fmt::Write;
    let Ok(set) =
        SetupDiGetClassDevsW(None, PCWSTR::null(), None, DIGCF_PRESENT | DIGCF_ALLCLASSES)
    else {
        return None;
    };
    let mut output = String::with_capacity(32 * 1024);
    let mut id = vec![0u16; 1024];
    let mut scratch = Vec::new();
    let mut index = 0u32;
    loop {
        let mut data = SP_DEVINFO_DATA {
            cbSize: std::mem::size_of::<SP_DEVINFO_DATA>() as u32,
            ..Default::default()
        };
        if SetupDiEnumDeviceInfo(set, index, &mut data).is_err() {
            break;
        }
        if SetupDiGetDeviceInstanceIdW(set, &data, Some(&mut id), None).is_ok() {
            let end = id.iter().position(|&x| x == 0).unwrap_or(id.len());
            let instance = clean_field(String::from_utf16_lossy(&id[..end]));
            let class_name = property_into(set, &data, SPDRP_CLASS, &mut scratch);
            let mut friendly = property_into(set, &data, SPDRP_FRIENDLYNAME, &mut scratch);
            if friendly.is_empty() {
                friendly = property_into(set, &data, SPDRP_DEVICEDESC, &mut scratch);
            }
            if filter == PresentDeviceFilter::UsbHidCandidates
                && !is_usb_hid_candidate(&instance, &class_name, &friendly)
            {
                index += 1;
                continue;
            }
            let manufacturer = property_into(set, &data, SPDRP_MFG, &mut scratch);
            let mut native_status = CM_DEVNODE_STATUS_FLAGS(0);
            let mut native_problem = CM_PROB(0);
            let problem_code = if CM_Get_DevNode_Status(
                &mut native_status,
                &mut native_problem,
                data.DevInst,
                0,
            )
            .0 == 0
            {
                native_problem.0 as i32
            } else {
                -1
            };
            let _ = writeln!(
                output,
                "{instance}\t{class_name}\t{friendly}\t{}\t{problem_code}",
                if manufacturer.is_empty() {
                    "Unknown"
                } else {
                    &manufacturer
                }
            );
        }
        index += 1;
    }
    let _ = SetupDiDestroyDeviceInfoList(set);
    Some(output)
}

/// Reads one driver-key string. The values are short, so one call with the
/// caller's scratch buffer answers them; only an oversized value pays for the
/// sizing round trip.
unsafe fn driver_registry_string(key: HKEY, name: PCWSTR, scratch: &mut Vec<u8>) -> String {
    if scratch.is_empty() {
        scratch.resize(1024, 0);
    }
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = scratch.len() as u32;
    if RegQueryValueExW(
        key,
        name,
        None,
        Some(&mut kind),
        Some(scratch.as_mut_ptr()),
        Some(&mut bytes),
    ) != ERROR_SUCCESS
    {
        let mut needed = 0u32;
        if RegQueryValueExW(key, name, None, Some(&mut kind), None, Some(&mut needed))
            != ERROR_SUCCESS
            || !(2..=64 * 1024).contains(&needed)
            || !needed.is_multiple_of(2)
        {
            return String::new();
        }
        scratch.resize(needed as usize, 0);
        bytes = needed;
        if RegQueryValueExW(
            key,
            name,
            None,
            Some(&mut kind),
            Some(scratch.as_mut_ptr()),
            Some(&mut bytes),
        ) != ERROR_SUCCESS
        {
            return String::new();
        }
    }
    if kind != REG_SZ && kind != REG_EXPAND_SZ {
        return String::new();
    }
    // A value written by a provider without the terminating NUL stays readable;
    // an odd count would split a UTF-16 unit.
    let taken = (bytes as usize).min(scratch.len());
    if taken < 2 || !taken.is_multiple_of(2) {
        return String::new();
    }
    let units: Vec<u16> = scratch[..taken]
        .as_chunks::<2>()
        .0
        .iter()
        .map(|&pair| u16::from_le_bytes(pair))
        .take_while(|&unit| unit != 0)
        .collect();
    clean_field(String::from_utf16_lossy(&units))
}

unsafe fn driver_registry_filetime(key: HKEY) -> u64 {
    let name = windows::core::w!("DriverDateData");
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = 8u32;
    let mut data = [0u8; 8];
    if RegQueryValueExW(
        key,
        name,
        None,
        Some(&mut kind),
        Some(data.as_mut_ptr()),
        Some(&mut bytes),
    ) != ERROR_SUCCESS
        || kind != REG_BINARY
        || bytes != 8
    {
        return 0;
    }
    u64::from_le_bytes(data)
}

/// Resolves a SetupAPI class name such as `Display` to its class GUID.
unsafe fn class_guid(name: &str) -> Option<windows::core::GUID> {
    const NAME_LIMIT: usize = 64;
    let mut wide = [0u16; NAME_LIMIT];
    let mut end = 0usize;
    for (index, unit) in name.encode_utf16().take(NAME_LIMIT - 1).enumerate() {
        wide[index] = unit;
        end = index + 1;
    }
    if end == 0 {
        return None;
    }
    wide[end] = 0;
    let mut list = [windows::core::GUID::zeroed(); 1];
    let mut required = 0u32;
    if SetupDiClassGuidsFromNameW(PCWSTR(wide.as_ptr()), &mut list, &mut required).is_err() {
        return None;
    }
    // An unknown class name succeeds with no entries and leaves the zero GUID
    // behind; that is a bad class, not a class with no devices.
    if required == 0 || list[0] == windows::core::GUID::zeroed() {
        return None;
    }
    Some(list[0])
}

unsafe fn enumerate_driver_inventory(cancel: *const i32) -> Option<String> {
    driver_inventory(None, cancel)
}

/// Enumerates present PnP devices and their read-only SetupAPI driver-key
/// metadata. Records are: id, class, name, manufacturer, provider, version,
/// filetime, INF, signed flag, problem code and UI group. `Some(class)` restricts
/// the walk to that class, which is the difference between reading one GPU name
/// and rebuilding the whole inventory; an unresolvable class is no verdict rather
/// than an empty inventory.
///
/// `cancel` is checked once per device. A cancelled walk reports no verdict: a
/// prefix of the device list would otherwise reach the caller as the complete
/// inventory.
unsafe fn driver_inventory(class: Option<&str>, cancel: *const i32) -> Option<String> {
    use std::fmt::Write;
    let guid = match class {
        None => None,
        Some(name) => Some(class_guid(name)?),
    };
    let flags = if guid.is_none() {
        DIGCF_PRESENT | DIGCF_ALLCLASSES
    } else {
        DIGCF_PRESENT
    };
    let Ok(set) = SetupDiGetClassDevsW(
        guid.as_ref()
            .map(|value| value as *const windows::core::GUID),
        PCWSTR::null(),
        None,
        flags,
    ) else {
        return None;
    };
    let mut output = String::with_capacity(if guid.is_some() { 4 * 1024 } else { 128 * 1024 });
    let mut id = vec![0u16; 1024];
    let mut text_scratch = Vec::new();
    let mut value_scratch = Vec::new();
    let mut index = 0u32;
    loop {
        if !cancel.is_null() && unsafe { std::ptr::read_volatile(cancel) } != 0 {
            let _ = SetupDiDestroyDeviceInfoList(set);
            return None;
        }
        let mut data = SP_DEVINFO_DATA {
            cbSize: std::mem::size_of::<SP_DEVINFO_DATA>() as u32,
            ..Default::default()
        };
        if SetupDiEnumDeviceInfo(set, index, &mut data).is_err() {
            break;
        }
        if SetupDiGetDeviceInstanceIdW(set, &data, Some(&mut id), None).is_ok() {
            let end = id.iter().position(|x| *x == 0).unwrap_or(id.len());
            let id = clean_field(String::from_utf16_lossy(&id[..end]));
            let class_name = property_into(set, &data, SPDRP_CLASS, &mut text_scratch);
            let mut name = property_into(set, &data, SPDRP_FRIENDLYNAME, &mut text_scratch);
            if name.is_empty() {
                name = property_into(set, &data, SPDRP_DEVICEDESC, &mut text_scratch);
            }
            let manufacturer = property_into(set, &data, SPDRP_MFG, &mut text_scratch);
            let mut problem = CM_PROB(0);
            let mut status = CM_DEVNODE_STATUS_FLAGS(0);
            let error = if CM_Get_DevNode_Status(&mut status, &mut problem, data.DevInst, 0).0 == 0
            {
                problem.0 as i32
            } else {
                -1
            };
            let mut provider = String::new();
            let mut version = String::new();
            let mut inf = String::new();
            let mut date = 0u64;
            let mut signed = false;
            if let Ok(key) = SetupDiOpenDevRegKey(set, &data, 1, 0, 2, KEY_READ.0) {
                provider = driver_registry_string(
                    key,
                    windows::core::w!("ProviderName"),
                    &mut value_scratch,
                );
                version = driver_registry_string(
                    key,
                    windows::core::w!("DriverVersion"),
                    &mut value_scratch,
                );
                inf = driver_registry_string(key, windows::core::w!("InfPath"), &mut value_scratch);
                signed = !driver_registry_string(
                    key,
                    windows::core::w!("SignerName"),
                    &mut value_scratch,
                )
                .is_empty();
                date = driver_registry_filetime(key);
                let _ = RegCloseKey(key);
            }
            let _ = writeln!(
                output,
                "{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}",
                id,
                class_name,
                name,
                if manufacturer.is_empty() {
                    "Unknown"
                } else {
                    &manufacturer
                },
                provider,
                version,
                date,
                inf,
                if signed { 1 } else { 0 },
                error,
                grouping::driver_category(
                    &class_name,
                    if name.is_empty() {
                        id.as_str()
                    } else {
                        name.as_str()
                    },
                )
            );
        }
        index += 1;
    }
    let _ = SetupDiDestroyDeviceInfoList(set);
    Some(output)
}

/// Enumerates the complete SetupAPI PnP view, including disconnected device
/// nodes, and marks presence from a second DIGCF_PRESENT enumeration. This is
/// read-only coverage data; it is deliberately separate from device mutation.
unsafe fn enumerate_pnp_coverage() -> String {
    let Ok(present_set) =
        SetupDiGetClassDevsW(None, PCWSTR::null(), None, DIGCF_PRESENT | DIGCF_ALLCLASSES)
    else {
        return String::new();
    };
    let mut present_ids = HashSet::with_capacity(256);
    // SetupAPI NUL-terminates a successful instance path, so one buffer serves
    // every node instead of a fresh zeroed allocation per device.
    let mut id = vec![0u16; 1024];
    let mut index = 0u32;
    loop {
        let mut data = SP_DEVINFO_DATA {
            cbSize: std::mem::size_of::<SP_DEVINFO_DATA>() as u32,
            ..Default::default()
        };
        if SetupDiEnumDeviceInfo(present_set, index, &mut data).is_err() {
            break;
        }
        if SetupDiGetDeviceInstanceIdW(present_set, &data, Some(&mut id), None).is_ok() {
            let end = id.iter().position(|&x| x == 0).unwrap_or(id.len());
            present_ids.insert(String::from_utf16_lossy(&id[..end]));
        }
        index += 1;
    }
    let _ = SetupDiDestroyDeviceInfoList(present_set);

    let Ok(all_set) = SetupDiGetClassDevsW(None, PCWSTR::null(), None, DIGCF_ALLCLASSES) else {
        return String::new();
    };
    let mut output = String::with_capacity(64 * 1024);
    let mut all_index = 0u32;
    loop {
        let mut data = SP_DEVINFO_DATA {
            cbSize: std::mem::size_of::<SP_DEVINFO_DATA>() as u32,
            ..Default::default()
        };
        if SetupDiEnumDeviceInfo(all_set, all_index, &mut data).is_err() {
            break;
        }
        if SetupDiGetDeviceInstanceIdW(all_set, &data, Some(&mut id), None).is_ok() {
            let end = id.iter().position(|&x| x == 0).unwrap_or(id.len());
            let instance = clean_field(String::from_utf16_lossy(&id[..end]));
            let present = present_ids.contains(&instance);
            let mut status = CM_DEVNODE_STATUS_FLAGS(0);
            let mut problem = CM_PROB(0);
            let problem_code =
                if CM_Get_DevNode_Status(&mut status, &mut problem, data.DevInst, 0).0 == 0 {
                    problem.0 as i32
                } else {
                    -1
                };
            output.push_str(&instance);
            output.push('\t');
            output.push_str(if present { "1" } else { "0" });
            output.push('\t');
            output.push_str(&problem_code.to_string());
            output.push('\n');
        }
        all_index += 1;
    }
    let _ = SetupDiDestroyDeviceInfoList(all_set);
    output
}

unsafe fn read_pnp_health_counts() -> Option<(u32, u32, u32, u32, u32)> {
    let present_set =
        SetupDiGetClassDevsW(None, PCWSTR::null(), None, DIGCF_PRESENT | DIGCF_ALLCLASSES).ok()?;
    let present_ids = (|| {
        let mut ids = HashSet::with_capacity(256);
        let mut id = vec![0u16; 1024];
        let mut index = 0u32;
        loop {
            let mut data = SP_DEVINFO_DATA {
                cbSize: std::mem::size_of::<SP_DEVINFO_DATA>() as u32,
                ..Default::default()
            };
            match SetupDiEnumDeviceInfo(present_set, index, &mut data) {
                Ok(()) => {}
                Err(error) if error.code() == ERROR_NO_MORE_ITEMS.to_hresult() => break,
                Err(_) => return None,
            }
            if SetupDiGetDeviceInstanceIdW(present_set, &data, Some(&mut id), None).is_err() {
                return None;
            }
            let end = id.iter().position(|&x| x == 0)?;
            if end == 0 || end == id.len() {
                return None;
            }
            let instance = String::from_utf16_lossy(&id[..end]);
            if instance.contains(['\t', '\r', '\n']) || !ids.insert(instance) {
                return None;
            }
            index += 1;
        }
        Some(ids)
    })();
    let _ = SetupDiDestroyDeviceInfoList(present_set);
    let present_ids = present_ids?;

    let all_set = SetupDiGetClassDevsW(None, PCWSTR::null(), None, DIGCF_ALLCLASSES).ok()?;
    let counts = (|| {
        let mut observed = 0u32;
        let mut present = 0u32;
        let mut disabled = 0u32;
        let mut absent = 0u32;
        let mut problems = 0u32;
        let mut id = vec![0u16; 1024];
        let mut index = 0u32;
        loop {
            let mut data = SP_DEVINFO_DATA {
                cbSize: std::mem::size_of::<SP_DEVINFO_DATA>() as u32,
                ..Default::default()
            };
            match SetupDiEnumDeviceInfo(all_set, index, &mut data) {
                Ok(()) => {}
                Err(error) if error.code() == ERROR_NO_MORE_ITEMS.to_hresult() => break,
                Err(_) => return None,
            }
            if SetupDiGetDeviceInstanceIdW(all_set, &data, Some(&mut id), None).is_err() {
                return None;
            }
            let end = id.iter().position(|&x| x == 0)?;
            if end == 0 || end == id.len() {
                return None;
            }
            let instance = String::from_utf16_lossy(&id[..end]);
            if instance.contains(['\t', '\r', '\n']) {
                return None;
            }
            let is_present = present_ids.contains(&instance);
            let mut status = CM_DEVNODE_STATUS_FLAGS(0);
            let mut problem = CM_PROB(0);
            let problem_code =
                if CM_Get_DevNode_Status(&mut status, &mut problem, data.DevInst, 0).0 == 0 {
                    problem.0 as i32
                } else {
                    -1
                };
            observed = observed.checked_add(1)?;
            if is_present {
                present = present.checked_add(1)?;
                if problem_code != 0 && problem_code != 22 {
                    problems = problems.checked_add(1)?;
                }
            } else {
                absent = absent.checked_add(1)?;
            }
            if problem_code == 22 {
                disabled = disabled.checked_add(1)?;
            }
            index += 1;
        }
        Some((observed, present, disabled, absent, problems))
    })();
    let _ = SetupDiDestroyDeviceInfoList(all_set);
    counts
}

/// Enumerates disconnected USB/HID device instance IDs from SetupAPI.
/// This is read-only inventory data; device removal remains a separate path.
unsafe fn enumerate_disconnected_usb_hid() -> Option<String> {
    let Ok(present_set) =
        SetupDiGetClassDevsW(None, PCWSTR::null(), None, DIGCF_PRESENT | DIGCF_ALLCLASSES)
    else {
        return None;
    };
    let mut present_ids = HashSet::with_capacity(256);
    // SetupAPI NUL-terminates a successful instance path, so one buffer serves
    // every node instead of a fresh zeroed allocation per device.
    let mut id = vec![0u16; 1024];
    let mut index = 0u32;
    loop {
        let mut data = SP_DEVINFO_DATA {
            cbSize: std::mem::size_of::<SP_DEVINFO_DATA>() as u32,
            ..Default::default()
        };
        if SetupDiEnumDeviceInfo(present_set, index, &mut data).is_err() {
            break;
        }
        if SetupDiGetDeviceInstanceIdW(present_set, &data, Some(&mut id), None).is_ok() {
            let end = id.iter().position(|&x| x == 0).unwrap_or(id.len());
            present_ids.insert(clean_field(String::from_utf16_lossy(&id[..end])));
        }
        index += 1;
    }
    let _ = SetupDiDestroyDeviceInfoList(present_set);

    let Ok(all_set) = SetupDiGetClassDevsW(None, PCWSTR::null(), None, DIGCF_ALLCLASSES) else {
        return None;
    };
    let mut output = String::with_capacity(8 * 1024);
    let mut all_index = 0u32;
    loop {
        let mut data = SP_DEVINFO_DATA {
            cbSize: std::mem::size_of::<SP_DEVINFO_DATA>() as u32,
            ..Default::default()
        };
        if SetupDiEnumDeviceInfo(all_set, all_index, &mut data).is_err() {
            break;
        }
        if SetupDiGetDeviceInstanceIdW(all_set, &data, Some(&mut id), None).is_ok() {
            let end = id.iter().position(|&x| x == 0).unwrap_or(id.len());
            let instance = clean_field(String::from_utf16_lossy(&id[..end]));
            if (instance.starts_with("USB\\") || instance.starts_with("HID\\"))
                && !present_ids.contains(&instance)
            {
                output.push_str(&instance);
                output.push('\n');
            }
        }
        all_index += 1;
    }
    let _ = SetupDiDestroyDeviceInfoList(all_set);
    Some(output)
}

/// Collects the cleaned instance path of every device node in a SetupAPI set.
unsafe fn collect_instance_paths(set: HDEVINFO, ids: &mut HashSet<String>) {
    let mut buffer = vec![0u16; 1024];
    let mut index = 0u32;
    loop {
        let mut data = SP_DEVINFO_DATA {
            cbSize: std::mem::size_of::<SP_DEVINFO_DATA>() as u32,
            ..Default::default()
        };
        if SetupDiEnumDeviceInfo(set, index, &mut data).is_err() {
            break;
        }
        if SetupDiGetDeviceInstanceIdW(set, &data, Some(&mut buffer), None).is_ok() {
            let end = buffer.iter().position(|&x| x == 0).unwrap_or(buffer.len());
            ids.insert(clean_field(String::from_utf16_lossy(&buffer[..end])));
        }
        index += 1;
    }
}

/// Enumerates the PnP devices the devnode tree still remembers but does not
/// report as present, optionally limited to one SetupAPI class name. That is
/// the read `pnputil /enum-devices /disconnected [/class X]` performs, which
/// costs a process launch plus a second of text parsing on every call.
///
/// `None` means the walk could not be trusted. An empty list is a verdict only
/// when both enumerations completed, because a shorter ghost list would hide
/// devices the caller is about to remove.
unsafe fn disconnected_devices(class: Option<&str>) -> Option<String> {
    let guid = match class {
        Some(name) => Some(class_guid(name)?),
        None => None,
    };
    // A class GUID must not be combined with DIGCF_ALLCLASSES, and the walk
    // deliberately omits DIGCF_DEVICE_INTERFACE so it yields devnodes rather
    // than the interfaces of a devnode.
    let (class_ptr, present_flags, all_flags) = match &guid {
        Some(found) => (
            Some(found as *const windows::core::GUID),
            DIGCF_PRESENT,
            SETUP_DI_GET_CLASS_DEVS_FLAGS(0),
        ),
        None => (None, DIGCF_PRESENT | DIGCF_ALLCLASSES, DIGCF_ALLCLASSES),
    };
    let Ok(present_set) = SetupDiGetClassDevsW(class_ptr, PCWSTR::null(), None, present_flags)
    else {
        return None;
    };
    let mut present_ids = HashSet::with_capacity(256);
    collect_instance_paths(present_set, &mut present_ids);
    let _ = SetupDiDestroyDeviceInfoList(present_set);

    let Ok(all_set) = SetupDiGetClassDevsW(class_ptr, PCWSTR::null(), None, all_flags) else {
        return None;
    };
    let mut output = String::with_capacity(8 * 1024);
    let mut buffer = vec![0u16; 1024];
    let mut index = 0u32;
    loop {
        let mut data = SP_DEVINFO_DATA {
            cbSize: std::mem::size_of::<SP_DEVINFO_DATA>() as u32,
            ..Default::default()
        };
        if SetupDiEnumDeviceInfo(all_set, index, &mut data).is_err() {
            break;
        }
        if SetupDiGetDeviceInstanceIdW(all_set, &data, Some(&mut buffer), None).is_ok() {
            let end = buffer.iter().position(|&x| x == 0).unwrap_or(buffer.len());
            let instance = clean_field(String::from_utf16_lossy(&buffer[..end]));
            if !present_ids.contains(&instance) {
                output.push_str(&instance);
                output.push('\n');
            }
        }
        index += 1;
    }
    let _ = SetupDiDestroyDeviceInfoList(all_set);
    Some(output)
}

/// Discovery read for a HID interface class: enumerates the present device
/// interfaces, opens each with access 0 (metadata only, no report traffic) and
/// keeps the first path whose vendor/product pair and report sizes match.
/// `None` means the enumeration itself could not be trusted, while an empty
/// string means the scan finished and found nothing.
unsafe fn hid_controller_path(vendor_id: u16, product_id: u16) -> Option<String> {
    let class = HidD_GetHidGuid();
    let Ok(set) = SetupDiGetClassDevsW(
        Some(&class),
        PCWSTR::null(),
        None,
        DIGCF_PRESENT | DIGCF_DEVICEINTERFACE,
    ) else {
        return None;
    };
    let mut found = String::new();
    let mut member = 0u32;
    while member < 8192 && found.is_empty() {
        let mut interface = SP_DEVICE_INTERFACE_DATA {
            cbSize: std::mem::size_of::<SP_DEVICE_INTERFACE_DATA>() as u32,
            ..Default::default()
        };
        if let Err(error) = SetupDiEnumDeviceInterfaces(set, None, &class, member, &mut interface) {
            if error.code() == ERROR_NO_MORE_ITEMS.to_hresult() {
                break;
            }
            member += 1;
            continue;
        }
        member += 1;
        let mut required = 0u32;
        let _ =
            SetupDiGetDeviceInterfaceDetailW(set, &interface, None, 0, Some(&mut required), None);
        if !(8..=64 * 1024).contains(&required) {
            continue;
        }
        let words = (required as usize).div_ceil(4);
        let mut detail_words = vec![0u32; words];
        detail_words[0] = 8;
        if SetupDiGetDeviceInterfaceDetailW(
            set,
            &interface,
            Some(
                detail_words
                    .as_mut_ptr()
                    .cast::<SP_DEVICE_INTERFACE_DETAIL_DATA_W>(),
            ),
            required,
            Some(&mut required),
            None,
        )
        .is_err()
        {
            continue;
        }
        let detail = std::slice::from_raw_parts(
            detail_words.as_ptr().cast::<u8>(),
            (required as usize).min(detail_words.len() * 4),
        );
        let Some(path) = interface_detail_path(detail) else {
            continue;
        };
        let wide_path: Vec<u16> = path.encode_utf16().chain(std::iter::once(0)).collect();
        let Ok(handle) = CreateFileW(
            PCWSTR(wide_path.as_ptr()),
            0,
            FILE_SHARE_READ | FILE_SHARE_WRITE,
            None,
            OPEN_EXISTING,
            FILE_ATTRIBUTE_NORMAL,
            None,
        ) else {
            continue;
        };
        let matched = hid_interface_matches(handle, vendor_id, product_id);
        let _ = CloseHandle(handle);
        if matched {
            found = path;
        }
    }
    let _ = SetupDiDestroyDeviceInfoList(set);
    Some(found)
}

unsafe fn hid_interface_matches(handle: HANDLE, vendor_id: u16, product_id: u16) -> bool {
    let mut attributes = HIDD_ATTRIBUTES {
        Size: std::mem::size_of::<HIDD_ATTRIBUTES>() as u32,
        ..Default::default()
    };
    if !HidD_GetAttributes(handle, &mut attributes)
        || attributes.VendorID != vendor_id
        || attributes.ProductID != product_id
    {
        return false;
    }
    let mut preparsed = PHIDP_PREPARSED_DATA(null_mut::<c_void>() as isize);
    if !HidD_GetPreparsedData(handle, &mut preparsed) {
        return false;
    }
    let mut caps = HIDP_CAPS::default();
    let sized = HidP_GetCaps(preparsed, &mut caps).is_ok()
        && caps.FeatureReportByteLength > 0
        && caps.InputReportByteLength > 0
        && caps.OutputReportByteLength > 0;
    HidD_FreePreparsedData(preparsed);
    sized
}

/// Discovery read for one HID vendor/product pair as a UTF-8 device path.
/// `-1` means the enumeration could not be trusted, an empty answer means it
/// finished and found no matching interface.
///
/// # Safety
/// `buffer` must be null when `capacity` is zero, or point to writable storage
/// of at least `capacity` bytes for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_find_hid_controller_path_utf8(
    vendor_id: u16,
    product_id: u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    match hid_controller_path(vendor_id, product_id) {
        Some(path) => emit_cim_rows(path, buffer, capacity),
        None => -1,
    }
}

// Stages 2..=7 are the transaction's own refusal reasons, so the caller can
// pick the error text it would have produced itself. 1 is the only success.
const LIANLI_STAGE_NO_INPUT_REPORT: i32 = 2;
const LIANLI_STAGE_NO_FEATURE_REPORT: i32 = 3;
const LIANLI_STAGE_FEATURE_SEND_FAILED: i32 = 4;
const LIANLI_STAGE_INPUT_REPORT_FAILED: i32 = 5;
const LIANLI_STAGE_SHORT_REPORT: i32 = 6;
const LIANLI_STAGE_INVALID_VALUE: i32 = 7;

/// One SL-Infinity tachometer transaction on a handle the caller already owns:
/// the `E0 50` feature-report query, the driver's 20 ms window and the input
/// report carrying four big-endian RPM words. Nothing here changes fan speed,
/// colour or mode. `out_detail_a`/`out_detail_b` explain a refusal; `-1` only
/// reports unusable arguments, never a device answer, so the caller keeps its
/// own implementation for that case.
///
/// # Safety
/// `handle` must be a valid HID device handle kept open by the caller for the
/// duration of the call, and `out_rpms` must point to four writable `u32`s.
#[no_mangle]
pub unsafe extern "C" fn spanky_lianli_read_fan_rpms(
    handle: isize,
    out_rpms: *mut u32,
    out_detail_a: *mut u32,
    out_detail_b: *mut u32,
) -> i32 {
    if handle == 0
        || handle == -1
        || out_rpms.is_null()
        || out_detail_a.is_null()
        || out_detail_b.is_null()
    {
        return -1;
    }
    let handle = HANDLE(handle as *mut c_void);
    *out_detail_a = 0;
    *out_detail_b = 0;

    let mut preparsed = PHIDP_PREPARSED_DATA(null_mut::<c_void>() as isize);
    let caps = if HidD_GetPreparsedData(handle, &mut preparsed) {
        let mut value = HIDP_CAPS::default();
        let ok = HidP_GetCaps(preparsed, &mut value).is_ok();
        HidD_FreePreparsedData(preparsed);
        ok.then_some(value)
    } else {
        None
    };
    let Some(caps) = caps.filter(|c| c.InputReportByteLength > 0) else {
        return LIANLI_STAGE_NO_INPUT_REPORT;
    };
    if caps.FeatureReportByteLength == 0 {
        return LIANLI_STAGE_NO_FEATURE_REPORT;
    }

    // The query is padded or truncated to the transport size exactly like the
    // managed writer, so the driver sees an identical report length.
    let mut query = [0u8; 65];
    query[0] = 0xE0;
    query[1] = 0x50;
    let mut wire = vec![0u8; caps.FeatureReportByteLength as usize];
    let copied = wire.len().min(query.len());
    wire[..copied].copy_from_slice(&query[..copied]);
    if !HidD_SetFeature(handle, wire.as_ptr().cast(), wire.len() as u32) {
        *out_detail_a = GetLastError().0;
        *out_detail_b = wire.len() as u32;
        return LIANLI_STAGE_FEATURE_SEND_FAILED;
    }

    std::thread::sleep(std::time::Duration::from_millis(20));

    let mut input = vec![0u8; caps.InputReportByteLength as usize];
    input[0] = 0xE0;
    if !HidD_GetInputReport(handle, input.as_mut_ptr().cast(), input.len() as u32) {
        *out_detail_a = GetLastError().0;
        return LIANLI_STAGE_INPUT_REPORT_FAILED;
    }

    let payload_offset = usize::from(input.len() >= 9);
    if input.len() - payload_offset < 8 {
        *out_detail_a = input.len() as u32;
        return LIANLI_STAGE_SHORT_REPORT;
    }
    for channel in 0..4 {
        let offset = payload_offset + channel * 2;
        let value = (u32::from(input[offset]) << 8) | u32::from(input[offset + 1]);
        if value > 6000 {
            *out_detail_a = value;
            *out_detail_b = channel as u32 + 1;
            return LIANLI_STAGE_INVALID_VALUE;
        }
        *out_rpms.add(channel) = value;
    }
    1
}

/// GPU utilisation percentage from the optionally installed NVIDIA driver.
/// `1` carries a value in 0..=100, `0` honestly means "no reading" and the
/// caller keeps its PDH fallback; the probe cooldown and stale-handle recovery
/// are owned by `nvml`, not by the caller.
///
/// # Safety
/// `out_gpu` must be null or point to one writable `u32`.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_nvml_utilization(out_gpu: *mut u32) -> i32 {
    if out_gpu.is_null() {
        return -1;
    }
    match nvml::read_utilization() {
        Some(value) => {
            *out_gpu = value;
            1
        }
        None => 0,
    }
}

/// GPU core temperature in Celsius from the same optional provider. See
/// [`spanky_read_nvml_utilization`] for the return codes and safety contract.
///
/// # Safety
/// `out_celsius` must be null or point to one writable `u32`.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_nvml_temperature(out_celsius: *mut u32) -> i32 {
    if out_celsius.is_null() {
        return -1;
    }
    match nvml::read_temperature() {
        Some(value) => {
            *out_celsius = value;
            1
        }
        None => 0,
    }
}

/// Releases the optional NVIDIA provider on shutdown so the driver DLL is no
/// longer held by this process.
#[no_mangle]
pub extern "C" fn spanky_shutdown_nvml() {
    nvml::shutdown();
}

/// Subscribes to a CIM event `query` in `namespace` and calls `callback` for
/// every indication. `0` means the registration call was accepted and the sink
/// is live. `-1` means COM could not be initialized on this thread, `-2` the
/// namespace could not be reached, `-3` that WMI rejected the subscription call
/// (see `spanky_wmi_events_last_status` for the raw code) and `-4` that another
/// subscription is already running. Every non-zero value leaves nothing running,
/// so the caller must use its own watcher.
///
/// # Safety
/// `namespace` and `query` must be null or UTF-16 strings of at most 512 and
/// 2048 units. `callback`, when present, must remain callable until
/// `spanky_wmi_events_stop` returns, and it must not let an exception escape
/// back into the native call stack.
#[no_mangle]
pub unsafe extern "C" fn spanky_wmi_events_start(
    namespace: *const u16,
    query: *const u16,
    callback: Option<wmi_events::Indication>,
) -> i32 {
    let (Some(namespace), Some(query)) = (
        read_bounded_utf16(namespace, 512),
        read_bounded_utf16(query, 2048),
    ) else {
        return wmi_events::REFUSED_COM;
    };
    wmi_events::start(&namespace, &query, callback)
}

/// Stops the subscription. Stopping is idempotent, so this always answers `0`.
#[no_mangle]
pub extern "C" fn spanky_wmi_events_stop() -> i32 {
    wmi_events::stop();
    wmi_events::STARTED
}

/// Raw completion status of the last subscription attempt, so the caller can
/// write the `WBEM_*` code that explains a refusal into its own log.
#[no_mangle]
pub extern "C" fn spanky_wmi_events_last_status() -> i32 {
    wmi_events::last_status()
}

/// Verifies the Authenticode signature of `path`, writes the signer display name
/// as NUL-terminated UTF-8 into `signer` and reports the raw completion code in
/// `status`. `0` is a valid signature with a name; `-1`, `-2` and `-5` mean no
/// verdict was reached so the caller keeps its own implementation, while `-3`
/// and `-4` are the OS answer. The signer-fragment policy deliberately stays
/// with the caller.
///
/// # Safety
/// `path` must be a UTF-16 string of at most 32767 units, `signer` must point to
/// `signer_capacity` writable bytes and `status`, when present, to a writable
/// `u32`.
#[no_mangle]
pub unsafe extern "C" fn spanky_authenticode_verify(
    path: *const u16,
    signer: *mut u8,
    signer_capacity: usize,
    status: *mut u32,
) -> i32 {
    let Some(path) = read_bounded_utf16(path, 32767) else {
        return authenticode::REFUSED_ARGS;
    };
    authenticode::verify(&path, signer, signer_capacity, status)
}

/// Answers `1` for a valid signature, `0` for a refusal, `-1` for an unusable
/// path and `-2` when wintrust could not be bound, so a caller never mistakes a
/// missing entry point for an unsigned file.
///
/// # Safety
/// `path` must be a UTF-16 string of at most 32767 units.
#[no_mangle]
pub unsafe extern "C" fn spanky_probe_file_signed(path: *const u16) -> i32 {
    let Some(path) = read_bounded_utf16(path, 32767) else {
        return authenticode::PROBE_BAD_ARGS;
    };
    authenticode::is_signed(&path)
}

/// Reads only the embedded signer metadata and never evaluates certificate
/// trust. `0` carries a UTF-8 name, `1` means no readable signer, and negative
/// values leave the decision to the managed fallback.
///
/// # Safety
/// `path` must be a UTF-16 string of at most 32767 units, `signer` must point to
/// `signer_capacity` writable bytes and `status`, when present, to a writable
/// `u32` for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_authenticode_signer_utf8(
    path: *const u16,
    signer: *mut u8,
    signer_capacity: usize,
    status: *mut u32,
) -> i32 {
    let Some(path) = read_bounded_utf16(path, 32767) else {
        return authenticode::METADATA_BAD_ARGS;
    };
    authenticode::signer_metadata(&path, signer, signer_capacity, status)
}

#[no_mangle]
pub extern "C" fn spanky_native_version() -> u32 {
    0x000D8300
}

/// Reads a bounded log tail as LTL1 count/length records; `-1` means no verdict.
///
/// # Safety
/// `path` and `cancel` must be valid pointers and `buffer` must match `capacity`.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_log_tail(
    path: *const u16,
    max_bytes: i32,
    max_lines: i32,
    cancel: *const i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(path) = read_bounded_utf16(path, 32767) else {
        return -1;
    };
    let Some(payload) = log_tail::read_tail(&path, max_bytes, max_lines, cancel) else {
        return -1;
    };
    if payload.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity < payload.len() {
        return -(payload.len() as isize);
    }
    std::ptr::copy_nonoverlapping(payload.as_ptr(), buffer, payload.len());
    payload.len() as isize
}

/// Reads reverse-tail non-empty lines as LTL1 records; `-1` means no verdict.
///
/// # Safety
/// `path` and `cancel` must be valid pointers and `buffer` must match `capacity`.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_journal_tail(
    path: *const u16,
    max_lines: i32,
    max_bytes: i32,
    cancel: *const i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(path) = read_bounded_utf16(path, 32767) else {
        return -1;
    };
    let Some(payload) = log_tail::read_recent_lines(&path, max_lines, max_bytes, cancel) else {
        return -1;
    };
    if payload.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity < payload.len() {
        return -(payload.len() as isize);
    }
    std::ptr::copy_nonoverlapping(payload.as_ptr(), buffer, payload.len());
    payload.len() as isize
}

/// Reads size, both timestamps and the physical file identity of `path` through
/// one `CreateFileW`/`GetFileInformationByHandle`/`CloseHandle` sequence.
/// Returns `1` when all four fields were written, `0` when the file system says
/// the file is absent, and `-1` when a refused open proves nothing (a locked or
/// access-denied file, a directory), so the caller keeps its own verdict.
/// `status` receives the raw Win32 code of a failed open or query.
///
/// # Safety
/// `path` must be a UTF-16 string of at most 32767 units and every out pointer,
/// when present, must be writable for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_file_metadata(
    path: *const u16,
    length: *mut i64,
    creation_100ns: *mut u64,
    last_write_100ns: *mut u64,
    identity: *mut u64,
    status: *mut u32,
) -> i32 {
    let Some(path) = read_bounded_utf16(path, 32767) else {
        return file_meta::INDETERMINATE;
    };
    let (answer, meta, code) = file_meta::read(&path);
    if !status.is_null() {
        std::ptr::write_unaligned(status, code);
    }
    let Some(meta) = meta else {
        return answer;
    };
    if length.is_null()
        || creation_100ns.is_null()
        || last_write_100ns.is_null()
        || identity.is_null()
    {
        return file_meta::INDETERMINATE;
    }
    std::ptr::write_unaligned(length, meta.length);
    std::ptr::write_unaligned(creation_100ns, meta.creation_100ns);
    std::ptr::write_unaligned(last_write_100ns, meta.last_write_100ns);
    std::ptr::write_unaligned(identity, meta.identity);
    answer
}

fn smbios_string(table: &[u8], start: usize, index: u8) -> String {
    if index == 0 || start >= table.len() {
        return String::new();
    }
    let mut cursor = start;
    for _ in 1..index {
        let Some(end) = table[cursor..].iter().position(|&b| b == 0) else {
            return String::new();
        };
        cursor += end + 1;
        if cursor >= table.len() || table[cursor] == 0 {
            return String::new();
        }
    }
    let end = table[cursor..]
        .iter()
        .position(|&b| b == 0)
        .unwrap_or(table.len() - cursor);
    clean_field(String::from_utf8_lossy(&table[cursor..cursor + end]).into_owned())
}

fn smbios_record_strings(table: &[u8], formatted_end: usize) -> Option<(usize, usize)> {
    let mut end = formatted_end;
    if end + 1 < table.len() && table[end] == 0 && table[end + 1] == 0 {
        return Some((formatted_end, end));
    }
    while end + 1 < table.len() {
        if table[end] == 0 && table[end + 1] == 0 {
            return Some((formatted_end, end));
        }
        end += 1;
    }
    None
}

/// Raw SMBIOS structures without the firmware-table header, or None when the
/// provider is unavailable on this device.
fn raw_smbios_table() -> Option<Vec<u8>> {
    // The provider signature is a big-endian FOURCC: little-endian "RSMB" is a
    // different constant that the API rejects with a silent zero-length answer.
    const RSMB: u32 = u32::from_be_bytes(*b"RSMB");
    let required = unsafe { GetSystemFirmwareTable(FIRMWARE_TABLE_PROVIDER(RSMB), 0, None) };
    if required < 8 {
        return None;
    }
    let mut raw = vec![0u8; required as usize];
    if unsafe { GetSystemFirmwareTable(FIRMWARE_TABLE_PROVIDER(RSMB), 0, Some(&mut raw)) }
        != required
    {
        return None;
    }
    let table_len = u32::from_le_bytes([raw[4], raw[5], raw[6], raw[7]]) as usize;
    if raw.len() < 8 + table_len {
        return None;
    }
    Some(raw[8..8 + table_len].to_vec())
}

/// Reads one string from the kernel's SMBIOS registry mirror
/// (`HARDWARE\DESCRIPTION\System\BIOS`), which mirrors SMBIOS type-0/2 strings.
unsafe fn bios_registry_value(name: &str) -> Option<String> {
    use windows::Win32::System::Registry::{RegOpenKeyExW, HKEY_LOCAL_MACHINE};
    const BIOS_KEY: &str = "HARDWARE\\DESCRIPTION\\System\\BIOS";
    let path: Vec<u16> = BIOS_KEY.encode_utf16().chain(std::iter::once(0)).collect();
    let value: Vec<u16> = name.encode_utf16().chain(std::iter::once(0)).collect();
    let mut key = HKEY::default();
    if RegOpenKeyExW(
        HKEY_LOCAL_MACHINE,
        PCWSTR(path.as_ptr()),
        Some(0),
        KEY_READ,
        &mut key,
    ) != ERROR_SUCCESS
    {
        return None;
    }
    let text = read_registry_string(key, PCWSTR(value.as_ptr()), false);
    let _ = RegCloseKey(key);
    let text = text?.replace(['\t', '\r', '\n'], " ");
    let text = text.trim();
    (!text.is_empty()).then(|| text.to_string())
}

fn installed_memory_bytes() -> Option<u64> {
    let mut kilobytes = 0u64;
    unsafe { GetPhysicallyInstalledSystemMemory(&mut kilobytes) }.ok()?;
    (kilobytes > 0).then_some(kilobytes.checked_mul(1024)?)
}

fn smbios_memory_inventory(table: &[u8]) -> Option<String> {
    let mut output = String::new();
    let mut offset = 0usize;
    while offset + 4 <= table.len() {
        let record_type = table[offset];
        let length = table[offset + 1] as usize;
        if length < 4 || offset + length > table.len() {
            return None;
        }
        let record = &table[offset..offset + length];
        let (strings_start, strings_end) = smbios_record_strings(table, offset + length)?;
        let next = strings_end + 2;
        if record_type == 2 && length > 5 {
            output.push_str("B\t");
            output.push_str(&smbios_string(table, strings_start, record[4]));
            output.push('\t');
            output.push_str(&smbios_string(table, strings_start, record[5]));
            output.push('\n');
        } else if record_type == 17 && length >= 0x1b {
            let size = u16::from_le_bytes([record[0x0c], record[0x0d]]);
            let capacity = if size == 0x7fff && length >= 0x20 {
                u32::from_le_bytes([record[0x1c], record[0x1d], record[0x1e], record[0x1f]]) as u64
                    * 1_048_576
            } else if size & 0x8000 != 0 {
                (size & 0x7fff) as u64 * 1024 * 1024
            } else {
                size as u64 * 1_048_576
            };
            if capacity > 0 {
                let speed = if length >= 0x17 {
                    u16::from_le_bytes([record[0x15], record[0x16]]) as u32
                } else {
                    0
                };
                let configured = if length >= 0x22 {
                    u16::from_le_bytes([record[0x20], record[0x21]]) as u32
                } else {
                    0
                };
                let kind = if length > 0x12 { record[0x12] } else { 0 };
                let manufacturer = if length > 0x17 {
                    smbios_string(table, strings_start, record[0x17])
                } else {
                    String::new()
                };
                let part = if length > 0x1a {
                    smbios_string(table, strings_start, record[0x1a])
                } else {
                    String::new()
                };
                output.push_str(&format!(
                    "R\t{}\t{}\t{}\t{}\t{}\t{}\n",
                    capacity, speed, configured, kind, manufacturer, part
                ));
            }
        }
        if next >= table.len() {
            break;
        }
        offset = next;
        if record_type == 127 {
            break;
        }
    }
    Some(output)
}

/// Reads motherboard and installed DIMM identity from one raw SMBIOS snapshot.
/// Output is UTF-8 TSV: board rows `B\tmanufacturer\tproduct`, memory rows
/// `R\tcapacity\tspeed\tconfigured\ttype\tmanufacturer\tpart-number`.
///
/// # Safety
/// `buffer` must be null for a size query, or point to writable storage of `capacity` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_read_smbios_memory_inventory_utf8(
    buffer: *mut u8,
    capacity: u32,
) -> i32 {
    if !buffer.is_null() && capacity < 2 {
        return 0;
    }
    let mut text = raw_smbios_table()
        .and_then(|table| smbios_memory_inventory(&table))
        .unwrap_or_default();
    // Some devices expose no raw firmware-table provider at all (GetSystemFirmwareTable
    // fails with ERROR_INVALID_FUNCTION even elevated), while the kernel keeps the same
    // SMBIOS strings in a registry mirror that standard users can read.
    if !text.lines().any(|line| line.starts_with("B\t")) {
        if let (Some(maker), Some(model)) = (
            bios_registry_value("BaseBoardManufacturer"),
            bios_registry_value("BaseBoardProduct"),
        ) {
            text.push_str(&format!("B\t{maker}\t{model}\n"));
        }
    }
    if !text.lines().any(|line| line.starts_with("R\t")) {
        if let Some(total) = installed_memory_bytes() {
            text.push_str(&format!("T\t{total}\n"));
        }
    }
    if text.is_empty() {
        return 0;
    }
    let bytes = text.as_bytes();
    if buffer.is_null() && capacity == 0 {
        return -(bytes.len() as i32 + 1);
    }
    if buffer.is_null() {
        return 0;
    }
    // Too small reports the exact capacity instead of the zero that means "no
    // inventory", so a caller that guessed a size retries and keeps the answer.
    if bytes.len() + 1 > capacity as usize {
        return -(bytes.len() as i32 + 1);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as i32
}

/// Reads the current physical-memory totals and load percentage.
/// Returns 1 only when Windows supplies a valid total and all output pointers
/// are writable.
///
/// # Safety
/// `total`, `available` and `load_percent` must point to writable, aligned
/// storage for their respective output types.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_read_memory_status(
    total: *mut u64,
    available: *mut u64,
    load_percent: *mut u32,
) -> i32 {
    if total.is_null() || available.is_null() || load_percent.is_null() {
        return 0;
    }
    let mut status = MEMORYSTATUSEX {
        dwLength: std::mem::size_of::<MEMORYSTATUSEX>() as u32,
        ..Default::default()
    };
    if GlobalMemoryStatusEx(&mut status).is_err() || status.ullTotalPhys == 0 {
        return 0;
    }
    *total = status.ullTotalPhys;
    *available = status.ullAvailPhys.min(status.ullTotalPhys);
    *load_percent = status.dwMemoryLoad;
    1
}

/// Reads NTFS DeleteNotify state without changing the registry.
///
/// The value is an override, not the setting itself: Microsoft documents the
/// NTFS default as delete notifications enabled, and `fsutil behavior query
/// DisableDeleteNotify` reports `0` on a machine where the value does not exist.
/// Answering "no verdict" for an absent value therefore made a healthy default
/// machine look unmeasurable once its 24-hour cache expired. Only a key that
/// cannot be opened, a wrong value type or an out-of-range number stays
/// unanswered; a present value always wins over the default.
///
/// # Safety
/// `enabled` must point to writable storage for one `i32`.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_read_ntfs_trim_state(enabled: *mut i32) -> i32 {
    use windows::Win32::System::Registry::{RegOpenKeyExW, HKEY_LOCAL_MACHINE};
    if enabled.is_null() {
        return 0;
    }
    let path = windows::core::w!("SYSTEM\\CurrentControlSet\\Control\\FileSystem");
    let name = windows::core::w!("NtfsDisableDeleteNotify");
    let mut key = HKEY::default();
    if RegOpenKeyExW(HKEY_LOCAL_MACHINE, path, Some(0), KEY_READ, &mut key).is_err() {
        return 0;
    }
    let mut kind = REG_VALUE_TYPE::default();
    let mut value = 0i32;
    let mut size = std::mem::size_of::<i32>() as u32;
    let result = RegQueryValueExW(
        key,
        name,
        None,
        Some(&mut kind),
        Some((&mut value as *mut i32).cast()),
        Some(&mut size),
    );
    let _ = RegCloseKey(key);
    if result == windows::Win32::Foundation::ERROR_FILE_NOT_FOUND {
        *enabled = 1;
        return 1;
    }
    if result != ERROR_SUCCESS
        || kind != REG_DWORD
        || size != std::mem::size_of::<i32>() as u32
        || !(0..=1).contains(&value)
    {
        return 0;
    }
    *enabled = i32::from(value == 0);
    1
}

/// Reads the last-access update mode the way `fsutil behavior query
/// disablelastaccess` reports it. Bit 31 of the stored DWORD is the
/// user-managed marker and the tool prints only the low 31 bits, so the
/// marker is masked here instead of arriving as 2147483649. An absent value
/// yields no verdict: the fallback default cannot be observed on this
/// machine, and guessing it would report a policy Windows never stored.
///
/// # Safety
/// `mode` must be valid and writable for one `i32`.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_read_last_access_mode(mode: *mut i32) -> i32 {
    use windows::Win32::System::Registry::{RegOpenKeyExW, HKEY_LOCAL_MACHINE};
    if mode.is_null() {
        return 0;
    }
    let path = windows::core::w!("SYSTEM\\CurrentControlSet\\Control\\FileSystem");
    let name = windows::core::w!("NtfsDisableLastAccessUpdate");
    let mut key = HKEY::default();
    if RegOpenKeyExW(HKEY_LOCAL_MACHINE, path, Some(0), KEY_READ, &mut key).is_err() {
        return 0;
    }
    let mut kind = REG_VALUE_TYPE::default();
    let mut stored = 0u32;
    let mut size = std::mem::size_of::<u32>() as u32;
    let result = RegQueryValueExW(
        key,
        name,
        None,
        Some(&mut kind),
        Some((&mut stored as *mut u32).cast()),
        Some(&mut size),
    );
    let _ = RegCloseKey(key);
    if result != ERROR_SUCCESS || kind != REG_DWORD || size != std::mem::size_of::<u32>() as u32 {
        return 0;
    }
    let masked = (stored & 0x7fff_ffff) as i32;
    if !(0..=3).contains(&masked) {
        return 0;
    }
    *mode = masked;
    1
}

/// Reads the read-only memory registry values and physical memory status as one snapshot.
///
/// # Safety
/// Each output pointer must be valid and writable for one value of its declared type.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_read_memory_state(
    large_system_cache: *mut i32,
    priority_separation: *mut i32,
    automatic_pagefile: *mut i32,
    has_automatic_pagefile: *mut i32,
    total: *mut u64,
    available: *mut u64,
) -> i32 {
    if large_system_cache.is_null()
        || priority_separation.is_null()
        || automatic_pagefile.is_null()
        || has_automatic_pagefile.is_null()
        || total.is_null()
        || available.is_null()
    {
        return 0;
    }
    use windows::Win32::System::Registry::{RegOpenKeyExW, HKEY_LOCAL_MACHINE};
    let subkey: Vec<u16> =
        "SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Memory Management\0"
            .encode_utf16()
            .collect();
    let mut key = HKEY::default();
    if RegOpenKeyExW(
        HKEY_LOCAL_MACHINE,
        PCWSTR(subkey.as_ptr()),
        Some(0),
        KEY_READ,
        &mut key,
    ) != ERROR_SUCCESS
    {
        return 0;
    }
    let cache_name: Vec<u16> = "LargeSystemCache\0".encode_utf16().collect();
    let mut cache = 0;
    let cache_ok = read_registry_dword(key, PCWSTR(cache_name.as_ptr()), &mut cache);
    let automatic_name: Vec<u16> = "AutomaticManagedPagefile\0".encode_utf16().collect();
    let mut automatic = 0;
    let automatic_ok = read_registry_dword(key, PCWSTR(automatic_name.as_ptr()), &mut automatic);
    let _ = RegCloseKey(key);

    let priority_key_name: Vec<u16> = "SYSTEM\\CurrentControlSet\\Control\\PriorityControl\0"
        .encode_utf16()
        .collect();
    let mut priority_key = HKEY::default();
    if RegOpenKeyExW(
        HKEY_LOCAL_MACHINE,
        PCWSTR(priority_key_name.as_ptr()),
        Some(0),
        KEY_READ,
        &mut priority_key,
    ) != ERROR_SUCCESS
    {
        return 0;
    }
    let priority_name: Vec<u16> = "Win32PrioritySeparation\0".encode_utf16().collect();
    let mut priority = 0;
    let priority_ok =
        read_registry_dword(priority_key, PCWSTR(priority_name.as_ptr()), &mut priority);
    let _ = RegCloseKey(priority_key);

    let mut status = MEMORYSTATUSEX {
        dwLength: std::mem::size_of::<MEMORYSTATUSEX>() as u32,
        ..Default::default()
    };
    if !cache_ok
        || !priority_ok
        || GlobalMemoryStatusEx(&mut status).is_err()
        || status.ullTotalPhys == 0
        || status.ullAvailPhys > status.ullTotalPhys
    {
        return 0;
    }
    *large_system_cache = cache;
    *priority_separation = priority;
    *automatic_pagefile = automatic;
    *has_automatic_pagefile = i32::from(automatic_ok);
    *total = status.ullTotalPhys;
    *available = status.ullAvailPhys;
    1
}

/// Reads installed pagefile names and current/total usage using PSAPI.
/// The output is a UTF-16, NUL-terminated list formatted as `name: used/total MB`,
/// with entries separated by `\n`.
///
/// # Safety
/// `output` must point to a writable UTF-16 buffer of `capacity` elements and
/// `length` must point to writable storage for one `u32`.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_read_pagefile_usage(
    output: *mut u16,
    capacity: u32,
    length: *mut u32,
) -> i32 {
    if output.is_null() || length.is_null() || capacity < 1 {
        return 0;
    }
    *length = 0;
    let mut system_info = SYSTEM_INFO::default();
    GetSystemInfo(&mut system_info);
    let page_size = u64::from(system_info.dwPageSize).max(1);
    let mut values = PagefileUsageBuffer {
        entries: Vec::new(),
        page_size,
    };
    if EnumPageFilesW(
        Some(pagefile_usage_callback),
        (&mut values as *mut PagefileUsageBuffer).cast::<c_void>(),
    )
    .is_err()
    {
        return 0;
    }
    let text = values.entries.join("\n");
    let encoded: Vec<u16> = text.encode_utf16().collect();
    let copy_len = encoded.len().min(capacity as usize - 1);
    std::ptr::copy_nonoverlapping(encoded.as_ptr(), output, copy_len);
    *output.add(copy_len) = 0;
    *length = copy_len as u32;
    1
}

/// Reads the optional Windows-managed pagefile registry switch without WMI.
///
/// # Safety
/// `value` must point to writable storage for one `i32`.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_read_automatic_managed_pagefile(value: *mut i32) -> i32 {
    if value.is_null() {
        return 0;
    }
    let subkey: Vec<u16> =
        "SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Memory Management\0"
            .encode_utf16()
            .collect();
    let mut key = HKEY::default();
    use windows::Win32::System::Registry::{RegOpenKeyExW, HKEY_LOCAL_MACHINE};
    if RegOpenKeyExW(
        HKEY_LOCAL_MACHINE,
        PCWSTR(subkey.as_ptr()),
        Some(0),
        KEY_READ,
        &mut key,
    ) != ERROR_SUCCESS
    {
        return 0;
    }
    let name: Vec<u16> = "AutomaticManagedPagefile\0".encode_utf16().collect();
    let mut result = 0;
    let valid =
        read_registry_dword(key, PCWSTR(name.as_ptr()), &mut result) && matches!(result, 0 | 1);
    let _ = RegCloseKey(key);
    if !valid {
        return 0;
    }
    *value = result;
    1
}

/// Reads the read-only Windows and CPU identity values used by the overview.
/// The output is one UTF-8, tab-delimited line with five fields:
/// ProductName, CurrentBuildNumber, DisplayVersion, UBR and ProcessorNameString.
///
/// # Safety
/// `output` must point to a writable byte buffer of `capacity` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_system_identity_utf8(output: *mut u8, capacity: u32) -> i32 {
    if capacity == 0 && !output.is_null() {
        return 0;
    }
    use windows::Win32::System::Registry::{RegOpenKeyExW, HKEY_LOCAL_MACHINE};
    let read_string = |path: &str, name: &str| -> Option<String> {
        let allow_dword = name == "UBR";
        let path: Vec<u16> = path.encode_utf16().chain(std::iter::once(0)).collect();
        let name: Vec<u16> = name.encode_utf16().chain(std::iter::once(0)).collect();
        let mut key = HKEY::default();
        if RegOpenKeyExW(
            HKEY_LOCAL_MACHINE,
            PCWSTR(path.as_ptr()),
            Some(0),
            KEY_READ,
            &mut key,
        ) != ERROR_SUCCESS
        {
            return None;
        }
        let value = read_registry_string(key, PCWSTR(name.as_ptr()), allow_dword);
        let _ = RegCloseKey(key);
        value
    };
    let windows_path = "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion";
    let product = read_string(windows_path, "ProductName");
    let build = read_string(windows_path, "CurrentBuildNumber");
    let display = read_string(windows_path, "DisplayVersion");
    let ubr = read_string(windows_path, "UBR");
    let cpu = read_string(
        "HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0",
        "ProcessorNameString",
    );
    let fields = match (product, build, display, ubr, cpu) {
        (Some(product), Some(build), Some(display), Some(ubr), Some(cpu)) => {
            [product, build, display, ubr, cpu]
        }
        _ => return 0,
    };
    if fields.iter().any(|field| {
        field.is_empty() || field.contains(['\0', '\t', '\r', '\n']) || field.len() > 4096
    }) {
        return 0;
    }
    let text = fields.join("\t");
    let encoded = text.as_bytes();
    if output.is_null() || encoded.len() + 1 > capacity as usize {
        return -(encoded.len() as i32 + 1);
    }
    std::ptr::copy_nonoverlapping(encoded.as_ptr(), output, encoded.len());
    *output.add(encoded.len()) = 0;
    encoded.len() as i32
}

struct PagefileUsageBuffer {
    entries: Vec<String>,
    page_size: u64,
}

unsafe extern "system" fn pagefile_usage_callback(
    context: *mut c_void,
    info: *mut ENUM_PAGE_FILE_INFORMATION,
    filename: PCWSTR,
) -> windows::core::BOOL {
    if context.is_null() || info.is_null() || filename.0.is_null() {
        return false.into();
    }
    let values = &mut *context.cast::<PagefileUsageBuffer>();
    let mut length = 0usize;
    while *filename.0.add(length) != 0 {
        length += 1;
        if length > 32768 {
            return false.into();
        }
    }
    let name = String::from_utf16_lossy(std::slice::from_raw_parts(filename.0, length));
    let page_info = &*info;
    let to_mb = |pages: usize| (pages as u64 * values.page_size) / 1_048_576;
    values.entries.push(format!(
        "{}: {}/{} MB",
        name,
        to_mb(page_info.TotalInUse),
        to_mb(page_info.TotalSize)
    ));
    true.into()
}

unsafe fn read_registry_dword(key: HKEY, name: PCWSTR, value: *mut i32) -> bool {
    if key.is_invalid() || name.0.is_null() || value.is_null() {
        return false;
    }
    let mut kind = REG_VALUE_TYPE::default();
    let mut data = 0i32;
    let mut size = std::mem::size_of::<i32>() as u32;
    if RegQueryValueExW(
        key,
        name,
        None,
        Some(&mut kind),
        Some((&mut data as *mut i32).cast()),
        Some(&mut size),
    ) != ERROR_SUCCESS
        || kind != REG_DWORD
        || size != std::mem::size_of::<i32>() as u32
    {
        return false;
    }
    *value = data;
    true
}

unsafe fn read_registry_string(key: HKEY, name: PCWSTR, allow_dword: bool) -> Option<String> {
    if key.is_invalid() || name.0.is_null() {
        return None;
    }
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = 0u32;
    if RegQueryValueExW(key, name, None, Some(&mut kind), None, Some(&mut bytes)) != ERROR_SUCCESS {
        return None;
    }
    if kind == REG_DWORD && allow_dword {
        if bytes != std::mem::size_of::<u32>() as u32 {
            return None;
        }
        let mut value = 0u32;
        if RegQueryValueExW(
            key,
            name,
            None,
            Some(&mut kind),
            Some((&mut value as *mut u32).cast()),
            Some(&mut bytes),
        ) != ERROR_SUCCESS
            || kind != REG_DWORD
            || bytes != std::mem::size_of::<u32>() as u32
        {
            return None;
        }
        return Some(value.to_string());
    }
    if !matches!(kind, REG_SZ | REG_EXPAND_SZ)
        || bytes == 0
        || bytes > 16 * 1024
        || !bytes.is_multiple_of(2)
    {
        return None;
    }
    let mut data = vec![0u16; bytes as usize / 2];
    if RegQueryValueExW(
        key,
        name,
        None,
        Some(&mut kind),
        Some(data.as_mut_ptr().cast()),
        Some(&mut bytes),
    ) != ERROR_SUCCESS
        || !matches!(kind, REG_SZ | REG_EXPAND_SZ)
    {
        return None;
    }
    let end = data
        .iter()
        .position(|value| *value == 0)
        .unwrap_or(data.len());
    String::from_utf16(&data[..end]).ok()
}

/// Reads the last user-input tick without changing input or system state.
/// Returns 1 only when Windows supplied a non-zero tick.
///
/// # Safety
/// `tick` must point to writable, aligned u32 storage.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_read_last_input_tick(tick: *mut u32) -> i32 {
    if tick.is_null() {
        return 0;
    }
    let mut info = LASTINPUTINFO {
        cbSize: std::mem::size_of::<LASTINPUTINFO>() as u32,
        dwTime: 0,
    };
    if !GetLastInputInfo(&mut info).as_bool() || info.dwTime == 0 {
        return 0;
    }
    *tick = info.dwTime;
    1
}

const PDH_SUCCESS: u32 = 0;
const PDH_MORE_DATA: u32 = 0x8000_07D2;

struct CpuPdhState {
    query: PDH_HQUERY,
    counter: PDH_HCOUNTER,
    buffer: Vec<u64>,
}

#[derive(Default)]
struct CpuPdhSampler {
    state: Option<CpuPdhState>,
    retry_after: Option<std::time::Instant>,
}

// SAFETY: all access to these handles is serialized by CPU_PDH's mutex.
unsafe impl Send for CpuPdhState {}

impl Drop for CpuPdhState {
    fn drop(&mut self) {
        if !self.query.is_invalid() {
            unsafe {
                let _ = PdhCloseQuery(self.query);
            }
        }
    }
}

static CPU_PDH: std::sync::OnceLock<std::sync::Mutex<CpuPdhSampler>> = std::sync::OnceLock::new();

struct DiskPdhState {
    query: PDH_HQUERY,
    busy: PDH_HCOUNTER,
    latency: PDH_HCOUNTER,
}

unsafe impl Send for DiskPdhState {}

impl Drop for DiskPdhState {
    fn drop(&mut self) {
        if !self.query.is_invalid() {
            unsafe {
                let _ = PdhCloseQuery(self.query);
            }
        }
    }
}

static DISK_PDH: std::sync::OnceLock<std::sync::Mutex<Option<DiskPdhState>>> =
    std::sync::OnceLock::new();

struct GpuPdhState {
    query: PDH_HQUERY,
    counter: PDH_HCOUNTER,
    /// Reused across samples; `u64` storage guarantees alignment for `PDH_FMT_COUNTERVALUE_ITEM_W`.
    buffer: Vec<u64>,
}

unsafe impl Send for GpuPdhState {}

impl Drop for GpuPdhState {
    fn drop(&mut self) {
        if !self.query.is_invalid() {
            unsafe {
                let _ = PdhCloseQuery(self.query);
            }
        }
    }
}

static GPU_PDH: std::sync::OnceLock<std::sync::Mutex<Option<GpuPdhState>>> =
    std::sync::OnceLock::new();

unsafe fn add_english_counter(query: PDH_HQUERY, path: &str) -> Option<PDH_HCOUNTER> {
    let encoded: Vec<u16> = path.encode_utf16().chain(std::iter::once(0)).collect();
    let mut counter = PDH_HCOUNTER::default();
    if PdhAddEnglishCounterW(
        query,
        windows::core::PCWSTR(encoded.as_ptr()),
        0,
        &mut counter,
    ) == PDH_SUCCESS
    {
        Some(counter)
    } else {
        None
    }
}

unsafe fn read_disk_counter(counter: PDH_HCOUNTER) -> Option<f64> {
    if counter.is_invalid() {
        return None;
    }
    let mut value = PDH_FMT_COUNTERVALUE::default();
    if PdhGetFormattedCounterValue(counter, PDH_FMT_DOUBLE, None, &mut value) != PDH_SUCCESS
        || value.CStatus > 1
    {
        return None;
    }
    let number = value.Anonymous.doubleValue;
    number.is_finite().then_some(number)
}

/// Reads disk busy time and optional average transfer latency from one persistent PDH query.
/// Returns 1 when busy time is valid, with latency in seconds or -1 when unavailable.
/// Returns 0 when the provider cannot produce a busy sample.
///
/// # Safety
/// `busy` and `latency_seconds` must point to writable, aligned `f64` storage.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_read_disk_pdh(
    busy: *mut f64,
    latency_seconds: *mut f64,
) -> i32 {
    if busy.is_null() || latency_seconds.is_null() {
        return 0;
    }
    let lock = DISK_PDH.get_or_init(|| std::sync::Mutex::new(None));
    let Ok(mut state_guard) = lock.lock() else {
        return 0;
    };
    if state_guard.is_none() {
        let mut query = PDH_HQUERY::default();
        if PdhOpenQueryW(None, 0, &mut query) != PDH_SUCCESS {
            return 0;
        }
        let Some(busy_counter) = add_english_counter(query, r"\PhysicalDisk(_Total)\% Disk Time")
        else {
            let _ = PdhCloseQuery(query);
            return 0;
        };
        let latency_counter =
            add_english_counter(query, r"\PhysicalDisk(_Total)\Avg. Disk sec/Transfer")
                .unwrap_or_default();
        if PdhCollectQueryData(query) != PDH_SUCCESS {
            let _ = PdhCloseQuery(query);
            return 0;
        }
        *state_guard = Some(DiskPdhState {
            query,
            busy: busy_counter,
            latency: latency_counter,
        });
    }
    let Some(state) = state_guard.as_ref() else {
        return 0;
    };
    if PdhCollectQueryData(state.query) != PDH_SUCCESS {
        return 0;
    }
    let Some(value) = read_disk_counter(state.busy) else {
        return 0;
    };
    *busy = value;
    *latency_seconds = read_disk_counter(state.latency).unwrap_or(-1.0);
    1
}

#[no_mangle]
pub extern "C" fn spanky_dispose_disk_pdh() {
    if let Some(lock) = DISK_PDH.get() {
        if let Ok(mut state) = lock.lock() {
            *state = None;
        }
    }
}

/// Case-insensitive ASCII substring search over a UTF-16 slice.
///
/// The GPU engine filter runs once per PDH row on every sample, and the row
/// names are ASCII; folding into a `String` per row allocated three buffers
/// where a comparison needs none. A non-ASCII unit maps to a byte no needle
/// can contain, so it can never produce a false match.
fn utf16_contains_ascii(haystack: &[u16], needle: &[u8]) -> bool {
    if needle.is_empty() || haystack.len() < needle.len() {
        return false;
    }
    haystack.windows(needle.len()).any(|window| {
        window
            .iter()
            .zip(needle)
            .all(|(unit, byte)| u8::try_from(*unit).unwrap_or(0xff).to_ascii_lowercase() == *byte)
    })
}

/// Reads the highest valid GPU engine utilization from one persistent PDH query.
/// Only 3D and Compute engines are included, matching the managed provider.
/// Returns 1 when a sample is available and 0 otherwise.
///
/// # Safety
/// `percent` must point to writable, aligned `f64` storage.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_read_gpu_pdh(percent: *mut f64) -> i32 {
    if percent.is_null() || !percent.is_aligned() {
        return 0;
    }
    let lock = GPU_PDH.get_or_init(|| std::sync::Mutex::new(None));
    let Ok(mut state_guard) = lock.lock() else {
        return 0;
    };
    if state_guard.is_none() {
        let mut query = PDH_HQUERY::default();
        if PdhOpenQueryW(None, 0, &mut query) != PDH_SUCCESS {
            return 0;
        }
        let Some(counter) = add_english_counter(query, r"\GPU Engine(*)\Utilization Percentage")
        else {
            let _ = PdhCloseQuery(query);
            return 0;
        };
        if PdhCollectQueryData(query) != PDH_SUCCESS {
            let _ = PdhCloseQuery(query);
            return 0;
        }
        *state_guard = Some(GpuPdhState {
            query,
            counter,
            buffer: Vec::new(),
        });
    }
    let Some(state) = state_guard.as_mut() else {
        return 0;
    };
    if PdhCollectQueryData(state.query) != PDH_SUCCESS {
        return 0;
    }

    let mut bytes = 0u32;
    let mut count = 0u32;
    if PdhGetFormattedCounterArrayW(state.counter, PDH_FMT_DOUBLE, &mut bytes, &mut count, None)
        != PDH_MORE_DATA
        || bytes == 0
        || count == 0
        || bytes > 1024 * 1024
    {
        return 0;
    }
    let words = (bytes as usize).div_ceil(std::mem::size_of::<u64>());
    if state.buffer.len() < words {
        if state
            .buffer
            .try_reserve(words - state.buffer.len())
            .is_err()
        {
            return 0;
        }
        state.buffer.resize(words, 0);
    }
    let mut available = (state.buffer.len() * std::mem::size_of::<u64>()) as u32;
    if PdhGetFormattedCounterArrayW(
        state.counter,
        PDH_FMT_DOUBLE,
        &mut available,
        &mut count,
        Some(
            state
                .buffer
                .as_mut_ptr()
                .cast::<PDH_FMT_COUNTERVALUE_ITEM_W>(),
        ),
    ) != PDH_SUCCESS
        || available as usize > state.buffer.len() * std::mem::size_of::<u64>()
    {
        return 0;
    }
    let stride = std::mem::size_of::<PDH_FMT_COUNTERVALUE_ITEM_W>();
    if count as usize > 4096 || (count as usize).saturating_mul(stride) > available as usize {
        return 0;
    }
    let items = std::slice::from_raw_parts(
        state.buffer.as_ptr().cast::<PDH_FMT_COUNTERVALUE_ITEM_W>(),
        count as usize,
    );
    let start = state.buffer.as_ptr() as usize;
    let end = start + available as usize;
    let mut best: Option<f64> = None;
    for item in items {
        let value = item.FmtValue.Anonymous.doubleValue;
        if item.FmtValue.CStatus > 1 || !value.is_finite() || !(0.0..=100.0).contains(&value) {
            continue;
        }
        let address = item.szName.0 as usize;
        if item.szName.0.is_null() || !item.szName.0.is_aligned() || address < start || address >= end
        {
            continue;
        }
        let names = std::slice::from_raw_parts(item.szName.0, ((end - address) / 2).min(1024));
        let Some(length) = names.iter().position(|&unit| unit == 0) else {
            continue;
        };
        let units = &names[..length];
        if !utf16_contains_ascii(units, b"engtype_3d")
            && !utf16_contains_ascii(units, b"engtype_compute")
        {
            continue;
        }
        best = Some(best.map_or(value, |current| current.max(value)));
    }
    let Some(value) = best else {
        return 0;
    };
    *percent = value;
    1
}

#[no_mangle]
pub extern "C" fn spanky_dispose_gpu_pdh() {
    if let Some(lock) = GPU_PDH.get() {
        if let Ok(mut state) = lock.lock() {
            *state = None;
        }
    }
}

/// Reads the highest valid logical-processor utilization from one read-only PDH query.
/// The return value is the required UTF-8 byte count including the trailing NUL when the
/// output buffer is null or too small; zero means that no valid sample was available.
///
/// # Safety
/// `name` may be null for a size query. When non-null, it must point to `capacity` writable
/// bytes. `percent` must point to writable f64 storage.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_read_logical_cpu_peak(
    name: *mut u8,
    capacity: usize,
    percent: *mut f64,
) -> usize {
    if percent.is_null() || !percent.is_aligned() {
        return 0;
    }
    let lock = CPU_PDH.get_or_init(|| std::sync::Mutex::new(CpuPdhSampler::default()));
    let Ok(mut sampler) = lock.lock() else {
        return 0;
    };
    if sampler.state.is_none() {
        if sampler
            .retry_after
            .is_some_and(|deadline| std::time::Instant::now() < deadline)
        {
            return 0;
        }
        let mut query = PDH_HQUERY::default();
        let mut counter = PDH_HCOUNTER::default();
        if PdhOpenQueryW(None, 0, &mut query) != PDH_SUCCESS
            || PdhAddEnglishCounterW(
                query,
                windows::core::w!("\\Processor Information(*)\\% Processor Time"),
                0,
                &mut counter,
            ) != PDH_SUCCESS
        {
            if !query.is_invalid() {
                let _ = PdhCloseQuery(query);
            }
            sampler.retry_after =
                Some(std::time::Instant::now() + std::time::Duration::from_secs(300));
            return 0;
        }
        let _ = PdhCollectQueryData(query);
        sampler.state = Some(CpuPdhState {
            query,
            counter,
            buffer: Vec::new(),
        });
        sampler.retry_after = None;
        // A rate counter needs a later observation, not a second immediate collection.
        return 0;
    }
    let Some(state) = sampler.state.as_mut() else {
        return 0;
    };
    if PdhCollectQueryData(state.query) != PDH_SUCCESS {
        return 0;
    }

    let mut bytes = 0u32;
    let mut count = 0u32;
    let status =
        PdhGetFormattedCounterArrayW(state.counter, PDH_FMT_DOUBLE, &mut bytes, &mut count, None);
    if status != PDH_MORE_DATA || bytes == 0 || count == 0 || bytes > 1024 * 1024 {
        return 0;
    }
    let words = (bytes as usize).div_ceil(std::mem::size_of::<u64>());
    if state.buffer.len() < words {
        if state
            .buffer
            .try_reserve(words - state.buffer.len())
            .is_err()
        {
            return 0;
        }
        state.buffer.resize(words, 0);
    }
    let mut available = (state.buffer.len() * std::mem::size_of::<u64>()) as u32;
    let status = PdhGetFormattedCounterArrayW(
        state.counter,
        PDH_FMT_DOUBLE,
        &mut available,
        &mut count,
        Some(
            state
                .buffer
                .as_mut_ptr()
                .cast::<PDH_FMT_COUNTERVALUE_ITEM_W>(),
        ),
    );
    if status != PDH_SUCCESS || available as usize > state.buffer.len() * std::mem::size_of::<u64>()
    {
        return 0;
    }
    let stride = std::mem::size_of::<PDH_FMT_COUNTERVALUE_ITEM_W>();
    if count as usize > 1024 || (count as usize).saturating_mul(stride) > available as usize {
        return 0;
    }
    let items = std::slice::from_raw_parts(
        state.buffer.as_ptr().cast::<PDH_FMT_COUNTERVALUE_ITEM_W>(),
        count as usize,
    );
    let start = state.buffer.as_ptr() as usize;
    let end = start + available as usize;
    let mut best: Option<(&[u16], f64)> = None;
    for item in items {
        let value = item.FmtValue.Anonymous.doubleValue;
        if item.FmtValue.CStatus > 1 || !value.is_finite() || !(0.0..=100.0).contains(&value) {
            continue;
        }
        if best.is_some_and(|(_, current)| value <= current) {
            continue;
        }
        let address = item.szName.0 as usize;
        if item.szName.0.is_null() || !item.szName.0.is_aligned() || address < start || address >= end
        {
            continue;
        }
        let names = std::slice::from_raw_parts(item.szName.0, ((end - address) / 2).min(1024));
        let Some(length) = names.iter().position(|&unit| unit == 0) else {
            continue;
        };
        let units = &names[..length];
        if !is_valid_logical_cpu_name(units) {
            continue;
        }
        if best.is_none_or(|(_, current)| value > current) {
            best = Some((units, value));
        }
    }
    let Some((units, value)) = best else {
        return 0;
    };
    let required = units.len() + 1;
    if name.is_null() || capacity < required {
        return required;
    }
    for (index, &unit) in units.iter().enumerate() {
        *name.add(index) = unit as u8;
    }
    *name.add(units.len()) = 0;
    *percent = value;
    required
}

fn is_valid_non_negative_i32_utf16(units: &[u16]) -> bool {
    if units.is_empty() {
        return false;
    }
    let mut acc: i32 = 0;
    for &unit in units {
        if !(u16::from(b'0')..=u16::from(b'9')).contains(&unit) {
            return false;
        }
        let digit = i32::from((unit - u16::from(b'0')) as u8);
        let Some(next) = acc.checked_mul(10).and_then(|v| v.checked_add(digit)) else {
            return false;
        };
        acc = next;
    }
    true
}

fn is_valid_logical_cpu_name(units: &[u16]) -> bool {
    if units.is_empty() {
        return false;
    }
    if let Some(comma) = units.iter().position(|&unit| unit == u16::from(b',')) {
        is_valid_non_negative_i32_utf16(&units[..comma])
            && is_valid_non_negative_i32_utf16(&units[comma + 1..])
    } else {
        is_valid_non_negative_i32_utf16(units)
    }
}

#[no_mangle]
pub extern "C" fn spanky_dispose_logical_cpu_pdh() {
    if let Some(lock) = CPU_PDH.get() {
        if let Ok(mut sampler) = lock.lock() {
            *sampler = CpuPdhSampler::default();
        }
    }
}

/// Reads an AC power-setting index for a scheme without modifying it.
///
/// # Safety
/// Each non-null pointer must remain valid, aligned, and readable or writable
/// for the duration of this call.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_ac_power_value_index(
    scheme: *const Guid,
    subgroup: *const Guid,
    setting: *const Guid,
    value: *mut u32,
) -> i32 {
    if scheme.is_null() || subgroup.is_null() || setting.is_null() || value.is_null() {
        return 87;
    }
    windows::Win32::System::Power::PowerReadACValueIndex(
        None,
        Some(scheme.cast()),
        Some(subgroup.cast()),
        Some(setting.cast()),
        value,
    )
    .0 as i32
}

/// Mirrors the RuntimeHost session policy without touching Windows state.
#[no_mangle]
pub extern "C" fn spanky_runtime_host_should_run_in_session(
    session_id: i32,
    _watchdog: i32,
    _watchdog_loop: i32,
    hardware_bridge: i32,
) -> i32 {
    if hardware_bridge != 0 || session_id != 0 {
        1
    } else {
        0
    }
}

/// Reads the current Windows power-scheme GUID into the caller-provided output.
///
/// # Safety
/// `out_guid` must point to a writable, properly aligned `Guid` for the duration
/// of this call. It may be null, in which case the function returns error 87.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_active_power_scheme(out_guid: *mut Guid) -> i32 {
    if out_guid.is_null() {
        return 87;
    }
    let mut active: *mut windows::core::GUID = null_mut();
    let result = windows::Win32::System::Power::PowerGetActiveScheme(None, &mut active);
    if result.0 != 0 || active.is_null() {
        return result.0 as i32;
    }
    *out_guid = *(active as *const Guid);
    let _ = LocalFree(Some(HLOCAL(active.cast())));
    0
}

/// Reads the friendly name of the active power scheme as one UTF-8 line.
///
/// The managed reader needs the GUID, a `LocalFree` and a byte array to produce
/// the same string; this answers in one transition with a bounded first read
/// and grows only when Windows reports more data. It reads only the active
/// scheme, because enumerating every installed scheme would cost more than it
/// saves. `-1` means no verdict, including an empty name, so the caller keeps
/// its GUID-formatted fallback.
///
/// # Safety
/// `buffer` must be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_active_power_scheme_name_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use windows::Win32::Foundation::ERROR_MORE_DATA;
    use windows::Win32::System::Power::PowerReadFriendlyName;

    let mut active = Guid {
        data1: 0,
        data2: 0,
        data3: 0,
        data4: [0; 8],
    };
    if spanky_get_active_power_scheme(&mut active) != 0 {
        return -1;
    }
    let guid = (&active as *const Guid).cast();
    let mut name = vec![0u16; 512];
    let mut written = (name.len() * 2) as u32;
    let mut result = PowerReadFriendlyName(
        None,
        Some(guid),
        None,
        None,
        Some(name.as_mut_ptr().cast()),
        &mut written,
    );
    if result == ERROR_MORE_DATA {
        let required = written as usize;
        if required == 0 || required > 64 * 1024 || !required.is_multiple_of(2) {
            return -1;
        }
        name.resize(required / 2, 0);
        written = required as u32;
        result = PowerReadFriendlyName(
            None,
            Some(guid),
            None,
            None,
            Some(name.as_mut_ptr().cast()),
            &mut written,
        );
    }
    if result.0 != 0
        || written == 0
        || written as usize > name.len() * 2
        || !written.is_multiple_of(2)
    {
        return -1;
    }
    let wide = std::slice::from_raw_parts(name.as_ptr(), written as usize / 2);
    let end = wide.iter().position(|x| *x == 0).unwrap_or(wide.len());
    let text = clean_field(String::from_utf16_lossy(&wide[..end]).trim().to_owned());
    if text.is_empty() || text.contains('\t') || text.contains('\n') {
        return -1;
    }
    let bytes = text.as_bytes();
    let needed = bytes.len().saturating_add(1);
    if buffer.is_null() || capacity < needed {
        return -(needed as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Validates a directory path handed to a snapshot export and returns it with
/// the extended-length prefix the find APIs need.
///
/// A directory path may legitimately contain spaces, but not wildcards:
/// `FindFirstFile` would expand them, while the managed enumeration treats the
/// name literally. The scan is bounded so a non-terminated pointer cannot run
/// off the caller's buffer.
unsafe fn rooted_extended_path(root: *const u16) -> Option<String> {
    if root.is_null() {
        return None;
    }
    let mut units: Vec<u16> = Vec::with_capacity(260);
    let mut index = 0usize;
    loop {
        let unit = *root.add(index);
        if unit == 0 {
            break;
        }
        if index >= 32_767 || unit < 0x20 || unit == 0x7f || unit == 0x2A || unit == 0x3F {
            return None;
        }
        units.push(unit);
        index += 1;
    }
    let raw = String::from_utf16(&units)
        .ok()?
        .replace('/', dir_walk::SEPARATOR.to_string().as_str());
    let mut path = raw
        .as_str()
        .trim_end_matches(dir_walk::SEPARATOR)
        .to_owned();
    if path.is_empty() {
        return None;
    }
    // Extended-length prefixes disable parsing, so the path must already be
    // absolute and normalised. Nothing rooted here can be relative.
    if !is_rooted_path(&path) {
        return None;
    }
    if !path.starts_with(dir_walk::EXTENDED_PREFIX) {
        path = format!("{}{}", dir_walk::EXTENDED_PREFIX, path);
    }
    Some(path)
}

/// Reports recursive directory usage as one UTF-8 row.
///
/// The managed size scan paid three metadata round trips per file: the
/// enumeration record, a reparse check and a length stat. `FindNextFileW`
/// already carries attributes and the 64-bit size, so this answers the whole
/// aggregate in one pass and never materialises the path list.
///
/// Row layout is `files\tbytes\tdirs\treparse\terrs\tdepth`. `-1` means no
/// verdict: a rejected root, a root that could not be inspected, or a walk the
/// caller asked to stop — in every case the caller keeps its own traversal,
/// which is also what reports the cancellation. `depth` counts directories
/// dropped by the depth cap, so a caller that needs an exact total must only
/// accept a row where it is zero.
///
/// # Safety
/// `root` must be a NUL-terminated UTF-16 path, `cancel` must be null or point
/// to a readable `i32`, and `buffer` must be null for a size query or point to
/// `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_directory_usage_utf8(
    root: *const u16,
    cancel: *const i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use std::fmt::Write;

    let Some(path) = rooted_extended_path(root) else {
        return -1;
    };
    let Some(usage) = dir_walk::walk(&path, cancel) else {
        // A cancelled walk and an uninspectable root share `-1`: the caller
        // falls back, and its own traversal answers the cancellation.
        return -1;
    };
    let mut row = String::new();
    let _ = writeln!(
        row,
        "{}\t{}\t{}\t{}\t{}\t{}",
        usage.files, usage.bytes, usage.dirs, usage.reparse, usage.errors, usage.depth_limited
    );
    let bytes = row.as_bytes();
    let needed = bytes.len().saturating_add(1);
    if buffer.is_null() || capacity < needed {
        return -(needed as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Sets or clears the NTFS compression state of every entry under `root`, which
/// is the pass `compact.exe /C|/U /S:"root" /I /Q "root\*"` makes one
/// `FSCTL_SET_COMPRESSION` at a time.
///
/// Row layout is `entries\tapplied\talready\tskipped\tfailed\tlastError`, ended
/// by `\n` and a NUL. `-1` means no verdict: a rejected or uninspectable root, a root
/// that is itself a link, a sweep the caller asked to stop, a tree the walk
/// refused to finish, or a buffer too small for the row. The caller keeps its
/// own answer in every one of those cases, which also keeps a partial sweep
/// from being reported as a completed one.
///
/// Unlike the snapshot queries this export has no sizing mode. A call that
/// cannot receive its answer must not run a mutation that then reports nothing,
/// so the capacity is checked before the first entry opens against
/// `MIN_ROW_CAPACITY`, which is a proven upper bound on the row.
///
/// # Safety
/// `root` must be a NUL-terminated UTF-16 path, `cancel` must be null or point
/// to a readable `i32`, and `buffer` must point to `capacity` writable bytes
/// with `capacity` at least `MIN_ROW_CAPACITY`.
#[no_mangle]
pub unsafe extern "C" fn spanky_set_ntfs_compression(
    root: *const u16,
    compress: i32,
    cancel: *const i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(path) = rooted_extended_path(root) else {
        return -1;
    };
    if buffer.is_null() || capacity < ntfs_compression::MIN_ROW_CAPACITY {
        return -1;
    }
    let Some(mut row) = ntfs_compression::set_tree(&path, compress != 0, cancel) else {
        return -1;
    };
    row.push('\n');
    let bytes = row.as_bytes();
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Sweeps the files below a user TEMP root as `SafeTempCleanupService.Scan`
/// does, in one enumeration pass that reads the attributes, the timestamp and
/// the length out of the record the find already returned.
///
/// Row layout is
/// `visited\teligible\tremoved\tskipped\tfailed\teligibleBytes\tremovedBytes\ttruncated`,
/// ended by `\n` and a NUL. `-1` means no verdict: a rejected or uninspectable
/// root, a root that is itself a link or a system directory, a sweep the caller
/// asked to stop, a tree this walk refused to descend, or a buffer too small for
/// the row. The caller keeps its own traversal for every one of those, so a
/// partial delete is never reported as the whole answer.
///
/// Like the compression sweep this export has no sizing mode, because `delete`
/// makes it a mutation: a call that cannot receive its answer must not remove
/// files and then report nothing. The capacity is therefore checked against
/// `temp_sweep::MIN_ROW_CAPACITY`, a proven upper bound on one row, before the
/// first directory opens.
///
/// # Safety
/// `root` must be a NUL-terminated UTF-16 path, `cancel` must be null or point to
/// a readable `i32`, and `buffer` must point to `capacity` writable bytes with
/// `capacity` at least `MIN_ROW_CAPACITY`.
#[no_mangle]
pub unsafe extern "C" fn spanky_sweep_temp_files_utf8(
    root: *const u16,
    delete: i32,
    min_age_ticks: i64,
    max_visited: i64,
    max_dirs: i64,
    cancel: *const i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(path) = rooted_extended_path(root) else {
        return -1;
    };
    if buffer.is_null() || capacity < temp_sweep::MIN_ROW_CAPACITY {
        return -1;
    }
    let Some(mut row) = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
        temp_sweep::sweep(
            &path,
            delete != 0,
            min_age_ticks,
            max_visited,
            max_dirs,
            cancel,
        )
    }))
    .ok()
    .flatten() else {
        return -1;
    };
    row.push('\n');
    let bytes = row.as_bytes();
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// True for a drive-qualified or UNC path once separators are normalised.
fn is_rooted_path(path: &str) -> bool {
    let drive_root = path.len() >= 3
        && path.as_bytes()[0].is_ascii_alphabetic()
        && path.as_bytes()[1] == b':'
        && path.as_bytes()[2] == SEPARATOR as u8;
    // UNC: two leading separators followed by a non-separator server name.
    let unc = path.len() > 2
        && path.as_bytes()[0] == SEPARATOR as u8
        && path.as_bytes()[1] == SEPARATOR as u8
        && path.as_bytes()[2] != SEPARATOR as u8;
    drive_root || unc
}

/// Returns all installed scheme GUIDs and their friendly names as UTF-8 rows.
///
/// # Safety
/// `buffer` is null for sizing or writable for `capacity` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_power_scheme_snapshot_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use std::fmt::Write;
    use windows::Win32::Foundation::{ERROR_MORE_DATA, ERROR_NO_MORE_ITEMS};
    use windows::Win32::System::Power::{PowerEnumerate, PowerReadFriendlyName, ACCESS_SCHEME};

    let mut output = String::new();
    let mut index = 0u32;
    let mut active = Guid {
        data1: 0,
        data2: 0,
        data3: 0,
        data4: [0; 8],
    };
    if spanky_get_active_power_scheme(&mut active) != 0 {
        return -1;
    }
    loop {
        let mut raw = [0u8; 16];
        let mut size = raw.len() as u32;
        let status = PowerEnumerate(
            None,
            None,
            None,
            ACCESS_SCHEME,
            index,
            Some(raw.as_mut_ptr()),
            &mut size,
        );
        if status == ERROR_NO_MORE_ITEMS {
            break;
        }
        if status.0 != 0 {
            return -1;
        }
        if size != 16 {
            return -1;
        }
        let guid = std::ptr::read_unaligned(raw.as_ptr().cast::<Guid>());
        let mut name = vec![0u16; 512];
        let mut name_bytes = (name.len() * 2) as u32;
        let mut name_result = PowerReadFriendlyName(
            None,
            Some((&guid as *const Guid).cast()),
            None,
            None,
            Some(name.as_mut_ptr().cast()),
            &mut name_bytes,
        );
        if name_result == ERROR_MORE_DATA {
            let required = name_bytes as usize;
            if required == 0 || required > 64 * 1024 || !required.is_multiple_of(2) {
                return -1;
            }
            name.resize(required / 2, 0);
            name_bytes = required as u32;
            name_result = PowerReadFriendlyName(
                None,
                Some((&guid as *const Guid).cast()),
                None,
                None,
                Some(name.as_mut_ptr().cast()),
                &mut name_bytes,
            );
        }
        if name_result.0 != 0
            || name_bytes == 0
            || name_bytes as usize > name.len() * 2
            || !name_bytes.is_multiple_of(2)
        {
            return -1;
        }
        let name = String::from_utf16_lossy(std::slice::from_raw_parts(
            name.as_ptr(),
            name_bytes as usize / 2,
        ));
        let name = clean_field(name.trim_end_matches('\0').to_owned());
        let active_flag = if guid.data1 == active.data1
            && guid.data2 == active.data2
            && guid.data3 == active.data3
            && guid.data4 == active.data4
        {
            1
        } else {
            0
        };
        let _ = writeln!(
            output,
            "{:08x}-{:04x}-{:04x}-{:02x}{:02x}-{:02x}{:02x}{:02x}{:02x}{:02x}{:02x}\t{}\t{}",
            guid.data1,
            guid.data2,
            guid.data3,
            guid.data4[0],
            guid.data4[1],
            guid.data4[2],
            guid.data4[3],
            guid.data4[4],
            guid.data4[5],
            guid.data4[6],
            guid.data4[7],
            active_flag,
            name
        );
        index += 1;
        if index > 4096 {
            return -1;
        }
    }
    let bytes = output.as_bytes();
    let required = bytes.len().saturating_add(1);
    if required > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() {
        return -(required as isize);
    }
    if capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Requests activation of the supplied Windows power scheme.
///
/// # Safety
/// `guid` must point to a readable, properly aligned, initialized `Guid`
/// for the duration of the call. Null is rejected with error 87.
#[no_mangle]
pub unsafe extern "C" fn spanky_set_active_power_scheme(guid: *const Guid) -> i32 {
    if guid.is_null() {
        return 87;
    }
    windows::Win32::System::Power::PowerSetActiveScheme(None, Some(guid.cast())).0 as i32
}

/// Writes the AC value index of one setting in one scheme, which is exactly what
/// `powercfg /setacvalueindex` does.
///
/// The tool accepts the alias `SCHEME_CURRENT`; this API does not, so the caller
/// resolves the alias to a scheme GUID first. Returns `0` on success and the
/// HRESULT otherwise, matching `spanky_set_active_power_scheme`.
///
/// # Safety
/// Every non-null pointer must stay valid, aligned and readable for the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_write_ac_power_value_index(
    scheme: *const Guid,
    subgroup: *const Guid,
    setting: *const Guid,
    value: u32,
) -> i32 {
    if scheme.is_null() || subgroup.is_null() || setting.is_null() {
        return 87;
    }
    windows::Win32::System::Power::PowerWriteACValueIndex(
        None,
        scheme.cast(),
        Some(subgroup.cast()),
        Some(setting.cast()),
        value,
    )
    .0 as i32
}

/// Duplicates a power scheme and stores the new scheme GUID in `out_guid`, the
/// equivalent of `powercfg /duplicatescheme`. A created scheme is inert until it
/// is activated, so the caller's own rollback still applies.
///
/// # Safety
/// `source` and `out_guid` must point to readable/writable aligned `Guid` values
/// for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_duplicate_power_scheme(
    source: *const Guid,
    out_guid: *mut Guid,
) -> i32 {
    if source.is_null() || out_guid.is_null() {
        return 87;
    }
    let mut created: *mut windows::core::GUID = null_mut();
    let code =
        windows::Win32::System::Power::PowerDuplicateScheme(None, source.cast(), &mut created).0
            as i32;
    if code != 0 {
        return code;
    }
    if created.is_null() {
        return 87;
    }
    *out_guid = *(created as *const Guid);
    // The API allocates the identifier it hands back, the same way
    // `PowerGetActiveScheme` does.
    let _ = LocalFree(Some(HLOCAL(created.cast())));
    0
}

/// Deletes a non-active power scheme, the equivalent of `powercfg /delete`.
/// Windows refuses to remove the active scheme, so a caller that wants the
/// current plan gone has to activate another one first.
///
/// # Safety
/// `guid` must point to a readable, aligned, initialized `Guid` for the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_delete_power_scheme(guid: *const Guid) -> i32 {
    if guid.is_null() {
        return 87;
    }
    windows::Win32::System::Power::PowerDeleteScheme(None, guid.cast()).0 as i32
}

/// The `powercfg /aliases` table as rows, `SYMBOL\tguid\n` per line. The
/// symbols are compiled into the tool and exist in no registry key, so this is
/// the whole of what the child process prints, without one.
///
/// Returns the number of bytes written including the terminating NUL; a null
/// `buffer` or `capacity == 0` asks for the required capacity, and a capacity
/// below it is returned negated.
///
/// # Safety
/// `buffer`, when non-null, must be writable for `capacity` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_power_alias_rows_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let text = power_alias::rows();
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

/// The `bcdedit /enum {current}` settings the application reads, as
/// `name\tvalue\n` rows, taken from the store hive instead of the tool.
///
/// Returns the number of bytes written including the terminating NUL; a null
/// `buffer` or `capacity == 0` asks for the required capacity, a capacity below
/// it is returned negated, and `-1` means no verdict: the hive could not be
/// opened, `{current}` could not be resolved to exactly one boot application, an
/// element enumeration stopped short, or a payload did not match the shape its
/// element id promises. A `0`-length answer is a verdict, not a failure - it
/// means the object carries none of the listed settings - which is why the
/// no-verdict sentinel stays `-1` and never the empty row set.
///
/// # Safety
/// `buffer`, when non-null, must be writable for `capacity` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_bcd_current_rows_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(text) = bcd_store::current_rows() else {
        return -1;
    };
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

/// Reads a text a caller may hand as null without the rule changing meaning:
/// the managed gate treats a null status line as no success, so an empty unit
/// vector is the faithful reading. `None` appears only when no terminator
/// shows up inside the bound, which is a text this file must not answer for.
unsafe fn read_utf16_or_empty(value: *const u16) -> Option<Vec<u16>> {
    if value.is_null() {
        return Some(Vec::new());
    }
    read_bounded_utf16_units(value, 32_767)
}

/// Decides which registered Task Scheduler action belongs to this optimizer's
/// power plan guard, and hands back the GUID the guard uses as its own identity.
///
/// The names of the two guard tasks are shared with anything else on the machine
/// that registers a RuntimeHost task, so this answer is what allows or blocks
/// replacing and deleting them; a second engine deciding it would be a second
/// chance to remove a stranger's task.
///
/// `command` and `arguments` are the `<Exec>` values read from the registered
/// XML, `trusted_host` is the RuntimeHost path the caller intends to register and
/// `flag` the mode switch that identifies a guard run - the guard has lived both
/// as a `cmd.exe` task running a script and as this binary, and the parameter
/// order has stayed the same across that change.
///
/// `1` writes the canonical lowercase `D`-format GUID, thirty-six units plus a
/// terminator, and means the action is ours; `0` means it is not ours; `-1`
/// means no verdict - a host path or flag outside ASCII, or an unreadable text -
/// and the caller keeps its own rule.
///
/// # Safety
/// The four inputs must be null or point to readable, NUL-terminated UTF-16 of
/// at most 32767 units, and `out_guid` must be writable for `capacity` units.
#[no_mangle]
pub unsafe extern "C" fn spanky_guard_exec_owned_guid_utf16(
    command: *const u16,
    trusted_host: *const u16,
    arguments: *const u16,
    flag: *const u16,
    out_guid: *mut u16,
    capacity: u32,
) -> i32 {
    if out_guid.is_null() || capacity < 37 {
        return -1;
    }
    let (Some(command), Some(host), Some(arguments), Some(flag)) = (
        read_bounded_utf16_units(command, 32_767),
        read_bounded_utf16_units(trusted_host, 32_767),
        read_bounded_utf16_units(arguments, 32_767),
        read_bounded_utf16_units(flag, 32_767),
    ) else {
        return -1;
    };
    match power_guard::owned_exec_guid(&command, &host, &arguments, &flag) {
        None => -1,
        Some(None) => 0,
        Some(Some(guid)) => {
            std::ptr::copy_nonoverlapping(guid.as_ptr(), out_guid, guid.len());
            *out_guid.add(36) = 0;
            1
        }
    }
}

/// Decides whether a registered task is the guard shape that *earlier* releases
/// of this application created: `cmd.exe /D /S /C ""<our script>" <guid> …"`.
///
/// This is the migration gate. Without it every upgraded machine keeps a task the
/// current application cannot replace, because `/Create /F` and `/Delete` are both
/// destructive and both demand proof that the task is ours. The proof is as strict
/// as the host one, and it grants less: the right to replace or delete, never the
/// right to run, since the script was writable by anyone with local administrator
/// rights and the task runs as LocalSystem.
///
/// `command` and `arguments` are the `<Exec>` values read from the registered XML,
/// `trusted_cmd` is the system `cmd.exe` the caller treats as trusted and `script`
/// is the retired guard script path, unquoted.
///
/// `1` writes the canonical lowercase `D`-format GUID, thirty-six units plus a
/// terminator, and means the action is ours; `0` means it is not ours; `-1` means
/// no verdict - a trusted path or script outside ASCII, or an unreadable text - and
/// the caller keeps its own rule.
///
/// # Safety
/// The four inputs must be null or point to readable, NUL-terminated UTF-16 of at
/// most 32767 units, and `out_guid` must be writable for `capacity` units.
#[no_mangle]
pub unsafe extern "C" fn spanky_guard_legacy_cmd_owned_guid_utf16(
    command: *const u16,
    trusted_cmd: *const u16,
    arguments: *const u16,
    script: *const u16,
    out_guid: *mut u16,
    capacity: u32,
) -> i32 {
    if out_guid.is_null() || capacity < 37 {
        return -1;
    }
    let (Some(command), Some(cmd_path), Some(arguments), Some(script)) = (
        read_bounded_utf16_units(command, 32_767),
        read_bounded_utf16_units(trusted_cmd, 32_767),
        read_bounded_utf16_units(arguments, 32_767),
        read_bounded_utf16_units(script, 32_767),
    ) else {
        return -1;
    };
    match power_guard::legacy_cmd_owned_guid(&command, &cmd_path, &arguments, &script) {
        None => -1,
        Some(None) => 0,
        Some(Some(guid)) => {
            std::ptr::copy_nonoverlapping(guid.as_ptr(), out_guid, guid.len());
            *out_guid.add(36) = 0;
            1
        }
    }
}

/// Decides whether one line of the guard's own status log proves a completed
/// run. The guard appends forever, so a torn or hand-edited last record must
/// never read as a finished repair.
///
/// `1` for success, `0` for not success, `-1` for a text that could not be
/// read. No rule here leaves ASCII, so nothing else declines.
///
/// # Safety
/// `line` and `expected_guid` must be null or point to readable,
/// NUL-terminated UTF-16 of at most 32767 units.
#[no_mangle]
pub unsafe extern "C" fn spanky_guard_status_line_is_successful(
    line: *const u16,
    expected_guid: *const u16,
    complete: i32,
) -> i32 {
    let (Some(line), Some(expected)) = (
        read_utf16_or_empty(line),
        read_utf16_or_empty(expected_guid),
    ) else {
        return -1;
    };
    i32::from(power_guard::status_line_is_successful(
        &line,
        &expected,
        complete != 0,
    ))
}

/// Answers whether a BCD setting is still a line head in `bcdedit /enum
/// {current}` output, which is the read-back after asking the tool to delete
/// the value. Reporting a finished repair that left the platform clock
/// override in place is the failure this gate exists to prevent.
///
/// `1` present, `0` absent, `-1` no verdict: a name outside ASCII, an empty
/// name, or output longer than this reader takes.
///
/// # Safety
/// `output` and `name` must point to readable, NUL-terminated UTF-16, the
/// first of at most 32767 units and the second of at most 255.
#[no_mangle]
pub unsafe extern "C" fn spanky_bcd_setting_line_present(
    output: *const u16,
    name: *const u16,
) -> i32 {
    let (Some(text), Some(name)) = (
        read_bounded_utf16_units(output, 32_767),
        read_bounded_utf16_units(name, 255),
    ) else {
        return -1;
    };
    verdict(power_guard::setting_line_present(&text, &name))
}

/// Reads the resolver table out of the downloaded upstream DNS document as
/// UTF-8 `protocol\taddress\tport\ttls_host\tprovider\n` rows, in the order the
/// managed catalog builder produced them.
///
/// A null buffer with zero capacity returns the required size; `-1` means the
/// input was unusable (empty, over the bound, not UTF-8), which is the caller's
/// signal to parse the text itself rather than an answer of "no resolvers".
/// # Safety
/// `source` must point to `source_length` readable UTF-8 bytes and `buffer` to
/// `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_parse_dns_upstream_utf8(
    buffer: *mut u8,
    capacity: usize,
    source: *const u8,
    source_length: usize,
) -> isize {
    if (buffer.is_null() && capacity != 0) || source.is_null() {
        return -1;
    }
    // The upstream document is a source file, so a megabyte is already far
    // past anything the real feed carries; more than that is not this parser's
    // input and the caller keeps its own answer.
    if source_length == 0 || source_length > 8 * 1024 * 1024 {
        return -1;
    }
    let Ok(text) = std::str::from_utf8(std::slice::from_raw_parts(source, source_length)) else {
        return -1;
    };
    let bytes = match dns_upstream::rows(text) {
        Some(bytes) => bytes,
        // An argument the row format cannot carry, or a document this parser
        // was not written for: the caller keeps its own answer.
        None => return -1,
    };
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

/// Reads global RSS, receive-window auto-tuning and ECN state.
/// Returns `-1` unless all three values are available and recognized.
///
/// # Safety
/// All out pointers must be writable for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_tcp_global_state(
    rss: *mut i32,
    auto_tuning: *mut i32,
    ecn: *mut i32,
) -> i32 {
    if rss.is_null()
        || auto_tuning.is_null()
        || ecn.is_null()
        || !rss.is_aligned()
        || !auto_tuning.is_aligned()
        || !ecn.is_aligned()
    {
        return -1;
    }
    // SAFETY: the caller guarantees writable, aligned storage for all outputs.
    unsafe {
        rss.write(-1);
        auto_tuning.write(-1);
        ecn.write(-1);
    }
    let Ok(Some((rss_state, auto_tuning_state, ecn_state))) =
        std::panic::catch_unwind(cim_read::tcp_global_state)
    else {
        return -1;
    };
    // SAFETY: the pointers were checked above and remain valid for this call.
    unsafe {
        rss.write(rss_state);
        auto_tuning.write(auto_tuning_state);
        ecn.write(ecn_state);
    }
    0
}

/// Reads the active profile mask and the Domain/Private/Public enabled mask.
/// Returns `-1` when COM cannot supply a complete snapshot.
///
/// # Safety
/// Both out pointers must be writable for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_firewall_state(active: *mut i32, enabled: *mut u32) -> i32 {
    if active.is_null() || enabled.is_null() {
        return -1;
    }
    // SAFETY: the caller guarantees writable, aligned storage for both outputs.
    unsafe {
        active.write(-1);
        enabled.write(0);
    }
    match std::panic::catch_unwind(firewall::snapshot) {
        Ok(Some((active_profiles, enabled_mask))) => {
            // SAFETY: the pointers passed the null check above and remain valid
            // for this call, so these writes satisfy the FFI contract.
            unsafe {
                active.write(active_profiles);
                enabled.write(enabled_mask);
            }
            0
        }
        _ => -1,
    }
}

/// Enables or disables all three firewall profiles and reads every profile back.
/// Returns `0` only for a verified match, `-1` when COM is unavailable.
///
/// # Safety
/// This function has no pointer parameters.
#[no_mangle]
pub extern "C" fn spanky_set_firewall_all_profiles(enabled: i32) -> i32 {
    std::panic::catch_unwind(|| firewall::set_all(enabled != 0)).unwrap_or(-1)
}

/// Flushes the DNS resolver cache, which is the only thing `ipconfig /flushdns`
/// does. Returns `0` on success and a non-zero code when the resolver refused or
/// the entry point could not be resolved, so the caller keeps its process
/// fallback. No resolver setting is read or written.
#[no_mangle]
pub extern "C" fn spanky_flush_dns_cache() -> i32 {
    use windows::Win32::Foundation::HMODULE;
    use windows::Win32::System::LibraryLoader::{
        GetProcAddress, LoadLibraryExW, LOAD_LIBRARY_SEARCH_SYSTEM32,
    };
    type Flush = unsafe extern "system" fn() -> windows::core::BOOL;
    // `LoadLibraryExW` pins the module for the life of the process, and
    // `DnsFlushResolverCache` is not in the metadata of the pinned `windows`
    // crate, so it is late-bound the way the other optional entry points are.
    static ENTRY: std::sync::OnceLock<Option<Flush>> = std::sync::OnceLock::new();
    let flush = *ENTRY.get_or_init(|| {
        let name: Vec<u16> = "dnsapi.dll"
            .encode_utf16()
            .chain(std::iter::once(0))
            .collect();
        let module: Option<HMODULE> = unsafe {
            LoadLibraryExW(
                windows::core::PCWSTR(name.as_ptr()),
                None,
                LOAD_LIBRARY_SEARCH_SYSTEM32,
            )
        }
        .ok();
        let address = module.and_then(|module| unsafe {
            GetProcAddress(
                module,
                windows::core::PCSTR(c"DnsFlushResolverCache".as_ptr().cast()),
            )
        })?;
        // FARPROC carries the system ABI, which is the ABI of this entry point.
        Some(unsafe { std::mem::transmute_copy(&address) })
    });
    let Some(flush) = flush else {
        return 127;
    };
    if unsafe { flush() }.as_bool() {
        return 0;
    }
    // A refused flush carries a Win32 error; a zero one still means no verdict.
    match unsafe { GetLastError() } {
        ERROR_SUCCESS => 1,
        other => other.0 as i32,
    }
}

/// Registers or replaces a scheduled task from an XML definition, the equivalent
/// of `schtasks /Create /F /TN <name> /XML <file>`. The task name may carry a
/// folder path (`\ASUS\Agent`), which is resolved the same way the tool does.
/// Returns `0` on success, `87` for unusable arguments and the HRESULT otherwise.
///
/// # Safety
/// `name` and `xml` must be null-terminated UTF-16 strings readable for the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_register_task_from_xml(name: *const u16, xml: *const u16) -> i32 {
    tasks::register_from_xml(name, xml)
}

/// Removes a scheduled task, the equivalent of `schtasks /Delete /TN <name> /F`.
///
/// # Safety
/// `name` must be a null-terminated UTF-16 string readable for the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_delete_task(name: *const u16) -> i32 {
    tasks::delete(name)
}

/// Reads one scheduled task as `bit0` registered and `bit1` enabled, so a caller
/// can compare a requested state before writing and prove the write afterwards.
/// A name the scheduler never registered - or lives under a folder it does not
/// have - returns `0`, which is a verdict of absence. A negative return means no
/// verdict: the scheduler was unreachable, access was refused or the property
/// could not be read, and the caller must keep its own path.
///
/// # Safety
/// `name` must be a null-terminated UTF-16 string readable for the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_task_state(name: *const u16) -> i32 {
    tasks::state(name).unwrap_or(-1)
}

/// Enables or disables a scheduled task, the equivalent of
/// `schtasks /Change /TN <name> /Enable` or `/Disable`. `enabled` is a plain
/// flag - zero disables, anything else enables - so the bridge needs no
/// `VARIANT_BOOL` marshalling. Returns `0` when the task accepted the state,
/// `87` for unusable arguments and the HRESULT otherwise, including the
/// not-found code the scheduler answers for a name it never registered -
/// measured here as `0x80070002`, the same code removal treats as absence -
/// unlike removal, absence is not success here.
///
/// # Safety
/// `name` must be a null-terminated UTF-16 string readable for the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_set_task_enabled(name: *const u16, enabled: i32) -> i32 {
    tasks::set_enabled(name, enabled != 0)
}

/// Applies a batch of `Enabled` changes through one scheduler connection and
/// answers what the managed enable loop would have done with each item.
///
/// `list` holds `units` UTF-16 units forming `count` NUL-terminated `/TN`-style
/// paths and `wanted` `count` flags, nonzero enabling. `out` receives verdict
/// rows of 12 bytes - a `u32` input index, a `u32` verdict (`0` applied, `1`
/// already in the requested state and never written, `2` no such task, `3`
/// refused, `4` written but not confirmed, `5` cancelled here, `6` a change the
/// rollback could not re-open) and the `i32` scheduler HRESULT behind it - one
/// row per input item up to the point the batch stopped, then one row per
/// rollback refusal in the order the managed rollback loop would have reported
/// them. `cancel` is null or an `i32` the caller sets to stop the batch.
///
/// Returns the row count, `87` for unusable arguments and `-1` when the
/// scheduler was unreachable, so the caller runs its managed COM path and gets
/// the exception that path raises.
///
/// # Safety
/// `list` exposes `units` readable UTF-16 units, `wanted` `count` readable
/// flags, `cancel` is null or one readable `i32` and `out` is writable for
/// `capacity` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_set_task_enabled_checked(
    list: *const u16,
    units: i32,
    count: i32,
    wanted: *const i32,
    cancel: *const i32,
    out: *mut u8,
    capacity: usize,
) -> i32 {
    if units < 0 || count < 0 {
        return 87;
    }
    tasks::set_enabled_checked(
        list,
        units as usize,
        count as usize,
        wanted,
        cancel,
        out,
        capacity,
    )
}

/// Reads the runtime state of several scheduled tasks through one scheduler
/// connection. `list` holds `units` UTF-16 units forming `count` NUL-terminated
/// `/TN`-style names; `out` receives `count` rows of 24 bytes, each an `i32`
/// status (`0` answered, otherwise the scheduler HRESULT for that one task), a
/// `u32` with `bit0` enabled and `bit1` running, and the `NextRunTime` and
/// `LastRunTime` OLE `DATE` values exactly as the scheduler reports them. A task
/// that refused is a row, not a failed call, so one unreadable task never costs
/// the whole batch a second connection. Returns `0` when every row was written,
/// `87` for unusable arguments and `-1` when the scheduler was unreachable.
///
/// # Safety
/// `list` must expose `units` readable UTF-16 units and `out` must be writable
/// for `capacity` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_task_runtime_list(
    list: *const u16,
    units: i32,
    count: i32,
    out: *mut u8,
    capacity: i32,
) -> i32 {
    tasks::runtime_rows(list, units, count, out, capacity)
}

/// Reads one scheduled task definition without a `schtasks` process or a managed
/// COM binder. `name` is a NUL-terminated UTF-16 `/TN`-style path.
///
/// `*status` carries the verdict: `0` means `buffer` holds the XML, `1` means the
/// scheduler refused with the HRESULT still stored in `*status`, and `-1` means
/// this reader cannot answer, so the caller must keep its own behaviour rather
/// than treat an empty result as a missing task. A found definition is copied as
/// UTF-16 little-endian and NUL-terminated, and the return value is its byte
/// length excluding the terminator. When `buffer` is null or `capacity` is too
/// small for the definition plus terminator, `*status` stays `0` and the return
/// value is the negative required size, so the caller retries once with room.
///
/// # Safety
/// `name` must be a valid NUL-terminated UTF-16 string, `buffer` must be null or
/// point to at least `capacity` writable bytes, and `status` must point to a
/// writable `i32`.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_task_xml_utf16(
    name: *const u16,
    buffer: *mut u8,
    capacity: usize,
    status: *mut i32,
) -> isize {
    if status.is_null() {
        return -1;
    }
    *status = -1;
    let outcome = tasks::xml(name);
    let (bytes, code) = match &outcome {
        tasks::XmlOutcome::Found(bytes) => (bytes.as_slice(), 0),
        tasks::XmlOutcome::Hresult(code) => (&[][..], *code),
        tasks::XmlOutcome::NoVerdict => return -1,
    };
    *status = code;
    if code != 0 {
        return 0;
    }
    let required = bytes.len().saturating_add(2);
    if bytes.len() > isize::MAX as usize - 2 {
        *status = -1;
        return -1;
    }
    if buffer.is_null() || capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    *buffer.add(bytes.len() + 1) = 0;
    bytes.len() as isize
}

/// Reads a batch of task definitions over one Task Scheduler connection.
///
/// `list` holds `count` NUL-terminated UTF-16 `/TN` names packed into `units`
/// units; `out` receives `count` rows of `i32` status, `i32` payload length and
/// that many UTF-16 little-endian bytes. `0` means every row was written,
/// `-(needed)` asks the caller to retry with `needed` bytes, `87` rejects
/// unusable arguments and `-1` means no verdict, leaving the caller's own COM
/// reads in charge.
///
/// # Safety
/// `list` must expose `units` readable UTF-16 units and `out` must be writable
/// for `capacity` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_task_xml_batch_utf16(
    list: *const u16,
    units: i32,
    count: i32,
    out: *mut u8,
    capacity: i32,
) -> i32 {
    tasks::xml_batch(list, units, count, out, capacity)
}

fn service_error_code(error: windows::core::Error) -> i32 {
    event_log::win32_code(&error) as i32
}

/// A process-wide SCM connect handle, reused by the per-service reads.
///
/// Opening the manager costs more than the query that follows it, and a connect
/// handle carries no state that can go stale: every read still opens its own
/// service and asks the SCM live. A handle the SCM stops accepting is dropped so
/// the next call reconnects, and the mutating paths deliberately keep opening
/// their own handle instead of sharing this one.
struct ScmConnect(windows::Win32::System::Services::SC_HANDLE);

// A kernel object handle is valid for every thread of the process, which is all
// this cache asks of it.
unsafe impl Send for ScmConnect {}

static SCM_CONNECT: std::sync::Mutex<Option<ScmConnect>> = std::sync::Mutex::new(None);

fn scm_connect() -> Result<windows::Win32::System::Services::SC_HANDLE, i32> {
    use windows::Win32::System::Services::{OpenSCManagerW, SC_MANAGER_CONNECT};
    let mut held = SCM_CONNECT
        .lock()
        .unwrap_or_else(|poisoned| poisoned.into_inner());
    if let Some(cached) = held.as_ref() {
        return Ok(cached.0);
    }
    match unsafe { OpenSCManagerW(None, None, SC_MANAGER_CONNECT) } {
        Ok(handle) => {
            *held = Some(ScmConnect(handle));
            Ok(handle)
        }
        Err(error) => Err(service_error_code(error)),
    }
}

/// Drops a cached connect handle the SCM no longer recognises, so a service
/// database restart or a recycled handle cannot wedge every later read.
fn scm_connect_forget(stale: windows::Win32::System::Services::SC_HANDLE) {
    use windows::Win32::System::Services::CloseServiceHandle;
    let mut held = SCM_CONNECT
        .lock()
        .unwrap_or_else(|poisoned| poisoned.into_inner());
    if held.as_ref().is_some_and(|cached| cached.0 == stale) {
        let _ = unsafe { CloseServiceHandle(stale) };
        *held = None;
    }
}

// ERROR_INVALID_HANDLE: the only failure that says the cached manager, not the
// requested service, is unusable.
const SCM_HANDLE_REJECTED: i32 = 6;

/// Opens a service through the cached manager, reconnecting once if the handle
/// was recycled behind our back. Any other failure is the service's own and is
/// reported unchanged.
///
/// # Safety
/// `name` must point to a valid NUL-terminated UTF-16 service name.
unsafe fn scm_open_service(
    name: *const u16,
    access: u32,
) -> Result<windows::Win32::System::Services::SC_HANDLE, i32> {
    use windows::core::PCWSTR;
    for attempt in 0..2 {
        let manager = scm_connect()?;
        let code =
            match windows::Win32::System::Services::OpenServiceW(manager, PCWSTR(name), access) {
                Ok(service) => return Ok(service),
                Err(error) => service_error_code(error),
            };
        if attempt != 0 || code != SCM_HANDLE_REJECTED {
            return Err(code);
        }
        scm_connect_forget(manager);
    }
    Err(SCM_HANDLE_REJECTED)
}

unsafe fn query_scm_statuses_utf8(
    list: *const u16,
    units: i32,
    count: i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use windows::Win32::System::Services::{
        CloseServiceHandle, QueryServiceStatus, SERVICE_QUERY_STATUS, SERVICE_STATUS,
    };

    const SERVICE_ABSENT: i32 = 1060;
    const SERVICE_NOT_FOUND: i32 = 203;
    const MAX_SERVICES: i32 = 256;
    const MAX_NAME_UNITS: usize = 256;
    const MAX_LIST_UNITS: usize = 1024 * 1024;

    if list.is_null() || units < 0 || !(0..=MAX_SERVICES).contains(&count) {
        return -1;
    }
    let units = units as usize;
    if units > MAX_LIST_UNITS {
        return -1;
    }
    // SAFETY: the caller exposes `units` readable UTF-16 units for this call.
    let wide = unsafe { std::slice::from_raw_parts(list, units) };
    let mut offset = 0usize;
    let mut text = String::with_capacity(units.saturating_mul(2));
    for _ in 0..count {
        let Some(name_units) = wide
            .get(offset..)
            .and_then(|remaining| remaining.iter().position(|unit| *unit == 0))
        else {
            return -1;
        };
        if name_units == 0 || name_units > MAX_NAME_UNITS {
            return -1;
        }
        let name_ptr = wide[offset..].as_ptr();
        let name = match String::from_utf16(&wide[offset..offset + name_units]) {
            Ok(name) => name,
            Err(_) => return -1,
        };
        offset += name_units + 1;

        // SAFETY: `name_ptr` is NUL-terminated UTF-16 and `scm_open_service`
        // returns an owned handle which is closed after the status query.
        let state = match unsafe { scm_open_service(name_ptr, SERVICE_QUERY_STATUS) } {
            Ok(service) => {
                let mut status = SERVICE_STATUS::default();
                // SAFETY: `service` is live and `status` is writable for this call.
                let result = unsafe { QueryServiceStatus(service, &mut status) };
                // SAFETY: `service` is the owned handle returned above.
                let _ = unsafe { CloseServiceHandle(service) };
                let Ok(()) = result else {
                    return -1;
                };
                status.dwCurrentState.0
            }
            Err(code) if code == SERVICE_ABSENT || code == SERVICE_NOT_FOUND => 0,
            Err(_) => return -1,
        };
        if state > 7 {
            return -1;
        }
        text.push_str(&name);
        text.push('\t');
        text.push_str(&state.to_string());
        text.push('\n');
    }
    if offset != units {
        return -1;
    }
    write_text(&text, buffer, capacity)
}

/// Queries only the named services through one cached SCM connection.
///
/// `list` holds `count` NUL-terminated UTF-16 names packed into `units` units.
/// The UTF-8 payload contains one `name\tstate\n` row per requested service;
/// state `0` means the service is absent and `1..7` match
/// `ServiceControllerStatus`. `-1` means no complete verdict, while another
/// negative value is the exact required buffer size including its terminator.
///
/// # Safety
/// `list` must expose `units` readable UTF-16 units forming `count`
/// NUL-terminated names. `buffer` must be null for a size query or point to
/// `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_query_service_statuses_utf8(
    list: *const u16,
    units: i32,
    count: i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    std::panic::catch_unwind(|| {
        // SAFETY: the caller satisfies the pointer and buffer contract above.
        unsafe { query_scm_statuses_utf8(list, units, count, buffer, capacity) }
    })
    .unwrap_or(-1)
}

/// Reads every non-empty context-menu handler registration in one native pass.
///
/// Each UTF-8 row is `clsid\tpath\n`; `-` means the InprocServer32 value is absent.
/// `-1` means no complete verdict and another negative value is the required
/// buffer size including its terminator.
///
/// # Safety
/// `buffer` must be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_shell_handler_rows_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    std::panic::catch_unwind(|| {
        // SAFETY: the caller satisfies the pointer and buffer contract above.
        let Some(text) = shell_handlers::read_rows() else {
            return -1;
        };
        unsafe { write_text(&text, buffer, capacity) }
    })
    .unwrap_or(-1)
}

/// Přečte inventuru context menu handlerů jedním native průchodem.
///
/// Každý UTF-8 řádek má tvar `name\tclsid\troot\tdisabled`; `-1` znamená
/// neúplný verdikt a jiná záporná hodnota vyžadovanou velikost bufferu včetně nuly.
///
/// # Safety
/// `buffer` musí být null pro dotaz na velikost nebo ukazovat na `capacity`
/// zapisovatelných bajtů po celou dobu volání.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_context_menu_handlers_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    std::panic::catch_unwind(|| {
        // SAFETY: volající splňuje výše uvedený kontrakt bufferu.
        let Some(text) = shell_handlers::read_context_menu_rows() else {
            return -1;
        };
        unsafe { write_text(&text, buffer, capacity) }
    })
    .unwrap_or(-1)
}

/// Přečte nejvyšší verze PowerShell modulů jedním native průchodem.
///
/// Názvy i kořeny jsou NUL ukončené UTF-16 pole. Každý UTF-8 řádek má tvar
/// `name\tversion`; chybějící modul má verzi `-`. `-1` znamená neúplný verdikt
/// a jiná záporná hodnota vyžadovanou velikost bufferu včetně nuly.
///
/// # Safety
/// `names` a `roots` musí ukazovat na uvedený počet UTF-16 jednotek;
/// `cancel` může být null nebo platný ukazatel na atomicky čtené `i32`.
/// `buffer` musí být null pro dotaz na velikost nebo ukazovat na `capacity`
/// zapisovatelných bajtů po celou dobu volání.
#[no_mangle]
pub unsafe extern "C" fn spanky_resolve_powershell_modules_utf8(
    names: *const u16,
    name_units: i32,
    name_count: i32,
    roots: *const u16,
    root_units: i32,
    root_count: i32,
    cancel: *const i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    std::panic::catch_unwind(|| {
        if names.is_null()
            || roots.is_null()
            || name_units < 0
            || root_units < 0
            || name_count < 0
            || root_count < 0
        {
            return -1;
        }
        // SAFETY: volající splňuje kontrakt délek a životnosti UTF-16 polí.
        let names = unsafe { std::slice::from_raw_parts(names, name_units as usize) };
        // SAFETY: stejný kontrakt platí pro pole kořenů.
        let roots = unsafe { std::slice::from_raw_parts(roots, root_units as usize) };
        let Some(text) = powershell_modules::resolve(
            names,
            name_count as usize,
            roots,
            root_count as usize,
            cancel,
        ) else {
            return -1;
        };
        // SAFETY: volající splňuje výše uvedený kontrakt bufferu.
        unsafe { write_text(&text, buffer, capacity) }
    })
    .unwrap_or(-1)
}

unsafe fn scm_query_service_config(name: *const u16) -> Result<(u32, u32), i32> {
    use windows::Win32::System::Services::{
        CloseServiceHandle, QueryServiceConfigW, SERVICE_QUERY_CONFIG,
    };

    let service = scm_open_service(name, SERVICE_QUERY_CONFIG)?;
    let mut needed = 0u32;
    let first = QueryServiceConfigW(service, None, 0, &mut needed);
    let min_size = std::mem::size_of::<windows::Win32::System::Services::QUERY_SERVICE_CONFIGW>();
    let capacity = (needed as usize).max(min_size);
    let mut storage = vec![0usize; capacity.div_ceil(std::mem::size_of::<usize>())];
    let bytes = storage.len() * std::mem::size_of::<usize>();
    let result = if bytes <= u32::MAX as usize && (first.is_err() || needed as usize >= min_size) {
        QueryServiceConfigW(
            service,
            Some(
                storage
                    .as_mut_ptr()
                    .cast::<windows::Win32::System::Services::QUERY_SERVICE_CONFIGW>(),
            ),
            bytes as u32,
            &mut needed,
        )
    } else {
        Err(windows::core::Error::from_thread())
    };
    let config = result
        .map(|_| unsafe {
            let config = &*(storage
                .as_ptr()
                .cast::<windows::Win32::System::Services::QUERY_SERVICE_CONFIGW>());
            (config.dwServiceType.0, config.dwStartType.0)
        })
        .map_err(service_error_code);
    let _ = CloseServiceHandle(service);
    config
}

/// Queries the Windows Service Control Manager for a service start type.
///
/// # Safety
/// `name` must be a valid NUL-terminated UTF-16 service name; `start_type`
/// must point to writable aligned `u32` storage. If non-null, `error`
/// must point to writable aligned `i32` storage. The pointers must remain
/// valid throughout the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_query_service_start_type(
    name: *const u16,
    start_type: *mut u32,
    error: *mut i32,
) -> i32 {
    if name.is_null() || start_type.is_null() {
        if !error.is_null() {
            *error = 87;
        }
        return 0;
    }
    match scm_query_service_config(name) {
        Ok((_, value)) => {
            *start_type = value;
            if !error.is_null() {
                *error = 0;
            }
            1
        }
        Err(code) => {
            if !error.is_null() {
                *error = code;
            }
            0
        }
    }
}

/// Queries one live service or driver configuration without enumerating SCM.
///
/// # Safety
/// `name` must be a valid NUL-terminated UTF-16 service name. `service_type`
/// and `start_type` must point to writable aligned `u32` storage. If non-null,
/// `error` must point to writable aligned `i32` storage.
#[no_mangle]
pub unsafe extern "C" fn spanky_query_service_config(
    name: *const u16,
    service_type: *mut u32,
    start_type: *mut u32,
    error: *mut i32,
) -> i32 {
    if name.is_null() || service_type.is_null() || start_type.is_null() {
        if !error.is_null() {
            *error = 87;
        }
        return 0;
    }
    match scm_query_service_config(name) {
        Ok((kind, start)) => {
            *service_type = kind;
            *start_type = start;
            if !error.is_null() {
                *error = 0;
            }
            1
        }
        Err(code) => {
            if !error.is_null() {
                *error = code;
            }
            0
        }
    }
}

// The managed RegistryKey owns this handle; borrowing it preserves its view and access rights.
#[no_mangle]
unsafe extern "C" fn spanky_try_read_driver_registry_dword(
    key: HKEY,
    value_name: windows::core::PCWSTR,
    value: *mut i32,
) -> i32 {
    if key.is_invalid() || value_name.0.is_null() || value.is_null() {
        return 0;
    }
    let mut kind = REG_VALUE_TYPE::default();
    let mut data = 0i32;
    let mut size = std::mem::size_of::<i32>() as u32;
    let result = RegQueryValueExW(
        key,
        value_name,
        None,
        Some(&mut kind),
        Some((&mut data as *mut i32).cast()),
        Some(&mut size),
    );
    if result != ERROR_SUCCESS || kind != REG_DWORD || size != std::mem::size_of::<i32>() as u32 {
        return 0;
    }
    *value = data;
    1
}

#[no_mangle]
unsafe extern "C" fn spanky_try_read_service_registry_string(
    key: HKEY,
    value_name: windows::core::PCWSTR,
    output: *mut u16,
    capacity: u32,
) -> i32 {
    use windows::Win32::System::Registry::{RegQueryValueExW, REG_EXPAND_SZ, REG_SZ};
    if key.is_invalid() || value_name.0.is_null() || output.is_null() || capacity == 0 {
        return 0;
    }
    let mut kind = REG_VALUE_TYPE::default();
    let mut byte_len = 0u32;
    if RegQueryValueExW(
        key,
        value_name,
        None,
        Some(&mut kind),
        None,
        Some(&mut byte_len),
    ) != ERROR_SUCCESS
        || (kind != REG_SZ && kind != REG_EXPAND_SZ)
        || byte_len < 2
        || !byte_len.is_multiple_of(2)
        || byte_len > 64 * 1024
    {
        return 0;
    }
    let mut wide = vec![0u16; (byte_len as usize) / 2];
    if RegQueryValueExW(
        key,
        value_name,
        None,
        Some(&mut kind),
        Some(wide.as_mut_ptr().cast::<u8>()),
        Some(&mut byte_len),
    ) != ERROR_SUCCESS
        || (kind != REG_SZ && kind != REG_EXPAND_SZ)
    {
        return 0;
    }
    let units = ((byte_len as usize) / 2).min(wide.len());
    let wide = &wide[..units];
    let Some(end) = wide.iter().position(|value| *value == 0) else {
        return 0;
    };
    if end + 1 > capacity as usize {
        return 0;
    }
    std::ptr::copy_nonoverlapping(wide.as_ptr(), output, end + 1);
    1
}

#[no_mangle]
unsafe extern "C" fn spanky_try_read_current_process_cpu_ticks(ticks: *mut i64) -> i32 {
    use windows::Win32::Foundation::FILETIME;
    use windows::Win32::System::Threading::{GetCurrentProcess, GetProcessTimes};

    if ticks.is_null() {
        return 0;
    }
    let (mut creation, mut exit, mut kernel, mut user) = (
        FILETIME::default(),
        FILETIME::default(),
        FILETIME::default(),
        FILETIME::default(),
    );
    // The pseudo-handle refers to this process without a PID lookup or an owned handle.
    if GetProcessTimes(
        GetCurrentProcess(),
        &mut creation,
        &mut exit,
        &mut kernel,
        &mut user,
    )
    .is_err()
    {
        return 0;
    }
    let filetime_ticks =
        |time: FILETIME| (i64::from(time.dwHighDateTime) << 32) | i64::from(time.dwLowDateTime);
    let Some(total) = filetime_ticks(kernel).checked_add(filetime_ticks(user)) else {
        return 0;
    };
    *ticks = total;
    1
}

#[no_mangle]
unsafe extern "C" fn spanky_try_read_current_process_handle_count(count: *mut i32) -> i32 {
    use windows::Win32::System::Threading::{GetCurrentProcess, GetProcessHandleCount};

    if count.is_null() {
        return 0;
    }
    let mut native_count = 0u32;
    // The pseudo-handle avoids opening and counting another real process handle.
    if GetProcessHandleCount(GetCurrentProcess(), &mut native_count).is_err() {
        return 0;
    }
    let Ok(value) = i32::try_from(native_count) else {
        return 0;
    };
    *count = value;
    1
}

#[no_mangle]
unsafe extern "C" fn spanky_try_read_current_process_working_set(bytes: *mut i64) -> i32 {
    use windows::Win32::System::ProcessStatus::{K32GetProcessMemoryInfo, PROCESS_MEMORY_COUNTERS};
    use windows::Win32::System::Threading::GetCurrentProcess;

    if bytes.is_null() {
        return 0;
    }
    let size = std::mem::size_of::<PROCESS_MEMORY_COUNTERS>() as u32;
    let mut counters = PROCESS_MEMORY_COUNTERS {
        cb: size,
        ..Default::default()
    };
    if !K32GetProcessMemoryInfo(GetCurrentProcess(), &mut counters, size).as_bool() {
        return 0;
    }
    let Ok(working_set) = i64::try_from(counters.WorkingSetSize) else {
        return 0;
    };
    *bytes = working_set;
    1
}

#[no_mangle]
/// Reads the system battery flag without changing power settings.
///
/// # Safety
/// `battery_flag` must be null or point to writable, properly aligned storage
/// for one `u8` for the duration of the call.
pub unsafe extern "C" fn spanky_try_read_system_power_status(battery_flag: *mut u8) -> i32 {
    use windows::Win32::System::Power::{GetSystemPowerStatus, SYSTEM_POWER_STATUS};

    if battery_flag.is_null() {
        return 0;
    }
    let mut status = SYSTEM_POWER_STATUS::default();
    if GetSystemPowerStatus(&mut status).is_err() {
        return 0;
    }
    *battery_flag = status.BatteryFlag;
    1
}

#[no_mangle]
unsafe extern "C" fn spanky_try_read_physical_memory(total: *mut u64, available: *mut u64) -> i32 {
    use windows::Win32::System::SystemInformation::{GlobalMemoryStatusEx, MEMORYSTATUSEX};

    if total.is_null() || available.is_null() {
        return 0;
    }
    let mut status = MEMORYSTATUSEX {
        dwLength: std::mem::size_of::<MEMORYSTATUSEX>() as u32,
        ..Default::default()
    };
    if GlobalMemoryStatusEx(&mut status).is_err() {
        return 0;
    }
    *total = status.ullTotalPhys;
    *available = status.ullAvailPhys;
    1
}

#[no_mangle]
unsafe extern "C" fn spanky_try_read_system_times(
    idle: *mut u64,
    kernel: *mut u64,
    user: *mut u64,
) -> i32 {
    use windows::Win32::Foundation::FILETIME;
    use windows::Win32::System::Threading::GetSystemTimes;

    if idle.is_null() || kernel.is_null() || user.is_null() {
        return 0;
    }
    let mut idle_time = FILETIME::default();
    let mut kernel_time = FILETIME::default();
    let mut user_time = FILETIME::default();
    if GetSystemTimes(
        Some(&mut idle_time),
        Some(&mut kernel_time),
        Some(&mut user_time),
    )
    .is_err()
    {
        return 0;
    }
    // Reassemble the FILETIMEs without scaling their 100-nanosecond units.
    let ticks =
        |time: FILETIME| (u64::from(time.dwHighDateTime) << 32) | u64::from(time.dwLowDateTime);
    *idle = ticks(idle_time);
    *kernel = ticks(kernel_time);
    *user = ticks(user_time);
    1
}

#[no_mangle]
unsafe extern "C" fn spanky_try_read_foreground_window_identity(
    window: *mut isize,
    process_id: *mut u32,
) -> i32 {
    use windows::Win32::UI::WindowsAndMessaging::{GetForegroundWindow, GetWindowThreadProcessId};

    if window.is_null() || process_id.is_null() {
        return 0;
    }
    let hwnd = GetForegroundWindow();
    if hwnd.0.is_null() {
        return 0;
    }
    let mut pid = 0;
    if GetWindowThreadProcessId(hwnd, Some(&mut pid)) == 0 || pid == 0 {
        return 0;
    }
    *window = hwnd.0 as isize;
    *process_id = pid;
    1
}

#[no_mangle]
unsafe extern "C" fn spanky_try_read_cpu_set_counts(
    count: *mut i32,
    groups: *mut i32,
    efficiencies: *mut i32,
) -> i32 {
    use std::collections::HashSet;
    use windows::Win32::System::SystemInformation::GetSystemCpuSetInformation;

    if count.is_null() || groups.is_null() || efficiencies.is_null() {
        return 0;
    }
    let mut required = 0u32;
    let probe = GetSystemCpuSetInformation(None, 0, &mut required, None, None);
    if probe.as_bool() || !(24..=256 * 1024).contains(&required) {
        return 0;
    }
    let mut buffer = vec![0u8; required as usize];
    let mut actual = 0u32;
    if !GetSystemCpuSetInformation(
        Some(buffer.as_mut_ptr().cast()),
        buffer.len() as u32,
        &mut actual,
        None,
        None,
    )
    .as_bool()
        || actual as usize > buffer.len()
    {
        return 0;
    }
    let bytes = &buffer[..actual as usize];
    let mut offset = 0usize;
    let mut cpu_count = 0i32;
    let mut group_set = HashSet::new();
    let mut efficiency_set = HashSet::new();
    while offset + 8 <= bytes.len() {
        let size = u32::from_le_bytes(bytes[offset..offset + 4].try_into().unwrap()) as usize;
        let kind = u32::from_le_bytes(bytes[offset + 4..offset + 8].try_into().unwrap());
        if size < 8 || size > bytes.len() - offset {
            return 0;
        }
        if kind == 0 {
            if size < 24 {
                return 0;
            }
            group_set.insert(u16::from_le_bytes(
                bytes[offset + 12..offset + 14].try_into().unwrap(),
            ));
            efficiency_set.insert(bytes[offset + 18]);
            cpu_count += 1;
        }
        offset += size;
    }
    if offset != bytes.len() || cpu_count <= 0 {
        return 0;
    }
    *count = cpu_count;
    *groups = group_set.len() as i32;
    *efficiencies = efficiency_set.len() as i32;
    1
}

#[no_mangle]
unsafe extern "C" fn spanky_try_create_high_resolution_waitable_timer(timer: *mut isize) -> i32 {
    use windows::Win32::System::Threading::CreateWaitableTimerExW;
    if timer.is_null() {
        return 0;
    }
    let Ok(handle) = CreateWaitableTimerExW(None, windows::core::PCWSTR::null(), 2, 0x0010_0002)
    else {
        return 0;
    };
    *timer = handle.0 as isize;
    1
}

#[no_mangle]
unsafe extern "C" fn spanky_try_set_waitable_timer(timer: isize, due_time: *const i64) -> i32 {
    use windows::Win32::Foundation::HANDLE;
    use windows::Win32::System::Threading::SetWaitableTimer;
    if timer == 0 || due_time.is_null() {
        return 0;
    }
    SetWaitableTimer(HANDLE(timer as *mut _), due_time, 0, None, None, false).is_ok() as i32
}

#[no_mangle]
unsafe extern "C" fn spanky_wait_waitable_timer(timer: isize, timeout_ms: u32) -> i32 {
    use windows::Win32::Foundation::{HANDLE, WAIT_OBJECT_0};
    use windows::Win32::System::Threading::WaitForSingleObject;
    if timer == 0 {
        return 0;
    }
    (WaitForSingleObject(HANDLE(timer as *mut _), timeout_ms) == WAIT_OBJECT_0) as i32
}

#[no_mangle]
unsafe extern "C" fn spanky_close_waitable_timer(timer: isize) -> i32 {
    use windows::Win32::Foundation::{CloseHandle, HANDLE};
    if timer == 0 {
        return 0;
    }
    CloseHandle(HANDLE(timer as *mut _)).is_ok() as i32
}

unsafe fn read_scm_status_counts(service_type: u32) -> Option<(u32, u32)> {
    use windows::core::PCWSTR;
    use windows::Win32::System::Services::{
        CloseServiceHandle, EnumServicesStatusExW, OpenSCManagerW, ENUM_SERVICE_STATUS_PROCESSW,
        ENUM_SERVICE_TYPE, SC_ENUM_PROCESS_INFO, SC_MANAGER_ENUMERATE_SERVICE, SERVICE_STATE_ALL,
    };

    let manager = match OpenSCManagerW(None, None, SC_MANAGER_ENUMERATE_SERVICE) {
        Ok(handle) => handle,
        Err(_) => return None,
    };
    let result = (|| {
        let mut needed = 0u32;
        let mut returned = 0u32;
        let probe = EnumServicesStatusExW(
            manager,
            SC_ENUM_PROCESS_INFO,
            ENUM_SERVICE_TYPE(service_type),
            SERVICE_STATE_ALL,
            None,
            &mut needed,
            &mut returned,
            None,
            PCWSTR::null(),
        );
        if probe.is_ok() || needed == 0 || needed > 16 * 1024 * 1024 {
            return None;
        }
        let mut bytes = vec![0u8; needed as usize];
        let mut actual = 0u32;
        if EnumServicesStatusExW(
            manager,
            SC_ENUM_PROCESS_INFO,
            ENUM_SERVICE_TYPE(service_type),
            SERVICE_STATE_ALL,
            Some(&mut bytes),
            &mut actual,
            &mut returned,
            None,
            PCWSTR::null(),
        )
        .is_err()
        {
            return None;
        }
        let item_size = std::mem::size_of::<ENUM_SERVICE_STATUS_PROCESSW>();
        let array_bytes = (returned as usize).checked_mul(item_size)?;
        if array_bytes > bytes.len() || (actual != 0 && actual as usize > bytes.len()) {
            return None;
        }
        let base = bytes.as_ptr() as usize;
        let end = base.checked_add(bytes.len())?;
        let mut seen = HashSet::new();
        let mut observed = 0u32;
        let mut stopped = 0u32;
        for index in 0..returned as usize {
            let item = unsafe {
                std::ptr::read_unaligned(
                    bytes
                        .as_ptr()
                        .add(index * item_size)
                        .cast::<ENUM_SERVICE_STATUS_PROCESSW>(),
                )
            };
            let name_ptr = item.lpServiceName.0 as usize;
            if name_ptr < base || name_ptr >= end || !(name_ptr - base).is_multiple_of(2) {
                return None;
            }
            let max_units = ((end - name_ptr) / 2).min(256);
            let mut len = 0usize;
            while len < max_units && unsafe { *item.lpServiceName.0.add(len) } != 0 {
                len += 1;
            }
            if len == 0 || len == max_units {
                return None;
            }
            let name = String::from_utf16_lossy(unsafe {
                std::slice::from_raw_parts(item.lpServiceName.0, len)
            });
            if name.contains(['\t', '\r', '\n']) || !seen.insert(name.to_lowercase()) {
                return None;
            }
            let state = item.ServiceStatusProcess.dwCurrentState.0;
            if !(1..=7).contains(&state) {
                return None;
            }
            observed = observed.checked_add(1)?;
            if state == 1 {
                stopped = stopped.checked_add(1)?;
            }
        }
        Some((observed, stopped))
    })();
    let _ = CloseServiceHandle(manager);
    result
}

unsafe fn read_scm_status_snapshot_utf8(
    buffer: *mut u8,
    capacity: usize,
    service_type: u32,
) -> isize {
    use windows::core::PCWSTR;
    use windows::Win32::System::Services::{
        CloseServiceHandle, EnumServicesStatusExW, OpenSCManagerW, ENUM_SERVICE_STATUS_PROCESSW,
        ENUM_SERVICE_TYPE, SC_ENUM_PROCESS_INFO, SC_MANAGER_ENUMERATE_SERVICE, SERVICE_STATE_ALL,
    };

    let manager = match OpenSCManagerW(None, None, SC_MANAGER_ENUMERATE_SERVICE) {
        Ok(handle) => handle,
        Err(_) => return -1,
    };
    let result = (|| {
        let mut needed = 0u32;
        let mut returned = 0u32;
        let probe = EnumServicesStatusExW(
            manager,
            SC_ENUM_PROCESS_INFO,
            ENUM_SERVICE_TYPE(service_type),
            SERVICE_STATE_ALL,
            None,
            &mut needed,
            &mut returned,
            None,
            PCWSTR::null(),
        );
        if probe.is_ok() || needed == 0 || needed > 16 * 1024 * 1024 {
            return None;
        }
        let mut bytes = vec![0u8; needed as usize];
        let mut actual = 0u32;
        if EnumServicesStatusExW(
            manager,
            SC_ENUM_PROCESS_INFO,
            ENUM_SERVICE_TYPE(service_type),
            SERVICE_STATE_ALL,
            Some(&mut bytes),
            &mut actual,
            &mut returned,
            None,
            PCWSTR::null(),
        )
        .is_err()
        {
            return None;
        }
        let item_size = std::mem::size_of::<ENUM_SERVICE_STATUS_PROCESSW>();
        let array_bytes = (returned as usize).checked_mul(item_size)?;
        if array_bytes > bytes.len() || (actual != 0 && actual as usize > bytes.len()) {
            return None;
        }
        let base = bytes.as_ptr() as usize;
        let end = base.checked_add(bytes.len())?;
        let mut output = String::with_capacity(returned as usize * 32);
        for index in 0..returned as usize {
            let item = unsafe {
                std::ptr::read_unaligned(
                    bytes
                        .as_ptr()
                        .add(index * item_size)
                        .cast::<ENUM_SERVICE_STATUS_PROCESSW>(),
                )
            };
            let name_ptr = item.lpServiceName.0 as usize;
            if name_ptr < base || name_ptr >= end || !(name_ptr - base).is_multiple_of(2) {
                return None;
            }
            let max_units = ((end - name_ptr) / 2).min(256);
            let mut len = 0usize;
            while len < max_units && unsafe { *item.lpServiceName.0.add(len) } != 0 {
                len += 1;
            }
            if len == 0 || len == max_units {
                return None;
            }
            let name = String::from_utf16_lossy(unsafe {
                std::slice::from_raw_parts(item.lpServiceName.0, len)
            });
            if name.contains(['\t', '\r', '\n']) {
                return None;
            }
            output.push_str(&name);
            output.push('\t');
            output.push_str(&item.ServiceStatusProcess.dwCurrentState.0.to_string());
            output.push('\n');
        }
        Some(output)
    })();
    let _ = CloseServiceHandle(manager);
    let Some(output) = result else {
        return -1;
    };
    let required = output.len().saturating_add(1);
    if buffer.is_null() || capacity < required {
        return -(required as isize);
    }
    unsafe {
        std::ptr::copy_nonoverlapping(output.as_ptr(), buffer, output.len());
        *buffer.add(output.len()) = 0;
    }
    output.len() as isize
}

unsafe fn read_service_dependents_status_utf8(
    service_name: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    const ABI_ERROR: isize = -1;
    const MAX_SNAPSHOT_BYTES: usize = 4 * 1024 * 1024;

    use windows::Win32::System::Services::{
        CloseServiceHandle, EnumDependentServicesW, ENUM_SERVICE_STATUSW, SERVICE_ACTIVE,
        SERVICE_ENUMERATE_DEPENDENTS, SERVICE_STATUS,
    };

    if service_name.is_null() || (buffer.is_null() && capacity != 0) {
        return ABI_ERROR;
    }
    let mut name_len = 0usize;
    while name_len <= 256 && *service_name.add(name_len) != 0 {
        name_len += 1;
    }
    if name_len == 0 || name_len > 256 {
        return ABI_ERROR;
    }
    let Ok(name) = String::from_utf16(std::slice::from_raw_parts(service_name, name_len)) else {
        return ABI_ERROR;
    };
    if name.contains(['\0', '\t', '\r', '\n']) {
        return ABI_ERROR;
    }

    let service = match scm_open_service(service_name, SERVICE_ENUMERATE_DEPENDENTS) {
        Ok(handle) => handle,
        Err(_) => return ABI_ERROR,
    };

    let result = (|| {
        let mut output = String::new();
        let mut seen = std::collections::HashSet::new();
        {
            let state_filter = SERVICE_ACTIVE;
            let mut needed = 0u32;
            let mut returned = 0u32;
            let probe =
                EnumDependentServicesW(service, state_filter, None, 0, &mut needed, &mut returned);
            if probe.is_ok() {
                if needed != 0 || returned != 0 {
                    return None;
                }
                return Some(output);
            }
            if needed == 0 || needed as usize > MAX_SNAPSHOT_BYTES {
                return None;
            }
            let mut bytes = vec![0u8; needed as usize];
            let mut actual = 0u32;
            if EnumDependentServicesW(
                service,
                state_filter,
                Some(bytes.as_mut_ptr().cast::<ENUM_SERVICE_STATUSW>()),
                bytes.len() as u32,
                &mut actual,
                &mut returned,
            )
            .is_err()
            {
                return None;
            }
            let item_size = std::mem::size_of::<ENUM_SERVICE_STATUSW>();
            let array_bytes = (returned as usize).checked_mul(item_size)?;
            if array_bytes > bytes.len() || (actual != 0 && actual as usize > bytes.len()) {
                return None;
            }
            let base = bytes.as_ptr() as usize;
            let end = base.checked_add(bytes.len())?;
            for index in 0..returned as usize {
                let item = std::ptr::read_unaligned(
                    bytes
                        .as_ptr()
                        .add(index * item_size)
                        .cast::<ENUM_SERVICE_STATUSW>(),
                );
                let name_ptr = item.lpServiceName.0 as usize;
                if name_ptr < base || name_ptr >= end || !(name_ptr - base).is_multiple_of(2) {
                    return None;
                }
                let max_units = ((end - name_ptr) / 2).min(256);
                let mut len = 0usize;
                while len < max_units && *item.lpServiceName.0.add(len) != 0 {
                    len += 1;
                }
                if len == 0 || len == max_units {
                    return None;
                }
                let Ok(dependent_name) =
                    String::from_utf16(std::slice::from_raw_parts(item.lpServiceName.0, len))
                else {
                    return None;
                };
                let status: SERVICE_STATUS = item.ServiceStatus;
                let current_state = status.dwCurrentState.0;
                if dependent_name.contains(['\t', '\r', '\n'])
                    || !(1..=7).contains(&current_state)
                    || !seen.insert(dependent_name.to_ascii_lowercase())
                {
                    return None;
                }
                output.push_str(&dependent_name);
                output.push('\t');
                output.push_str(&current_state.to_string());
                output.push('\n');
            }
        }
        Some(output)
    })();

    let _ = CloseServiceHandle(service);
    let Some(output) = result else {
        return ABI_ERROR;
    };
    let required = output.len().saturating_add(1);
    if required == 0 || required > MAX_SNAPSHOT_BYTES || required > isize::MAX as usize {
        return ABI_ERROR;
    }
    // Positive values are required capacity, including the trailing NUL. A
    // negative value is always an error; this makes required capacity 1 for
    // an empty successful result unambiguous from every failure.
    if buffer.is_null() && capacity == 0 {
        return required as isize;
    }
    if buffer.is_null() {
        return ABI_ERROR;
    }
    // A buffer that turned out too small reports the exact capacity instead of
    // the plain error, so a caller that guessed a size can retry and keep the
    // native verdict rather than falling back.
    if capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(output.as_ptr(), buffer, output.len());
    *buffer.add(output.len()) = 0;
    output.len() as isize
}

/// Returns the modernizer's service verdicts as five tab-separated integers:
/// `lltdioManual`, `armouryPresent`, `armouryDisabled`, `vendorPresent`, `vendorTuned`.
/// A negative result other than a sizing answer means the managed reader must run.
///
/// # Safety
/// `buffer` must be null when `capacity` is zero, or writable for `capacity` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_modernizer_service_state_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let result = std::panic::catch_unwind(modernizer_services::state_text);
    match result {
        Ok(Some(text)) => write_text(&text, buffer, capacity),
        _ => -1,
    }
}

#[no_mangle]
/// # Safety
/// `buffer` must be null when `capacity` is zero, or writable for `capacity` bytes.
pub unsafe extern "C" fn spanky_get_service_status_snapshot_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    read_scm_status_snapshot_utf8(buffer, capacity, 0x00000030)
}

#[no_mangle]
/// Returns active dependent service records as `service_name\tstate\n`.
/// The size query (`buffer == null`, `capacity == 0`) returns the positive
/// required capacity, including the trailing NUL; successful writes return
/// the byte count excluding the NUL. Empty results therefore return `1` from
/// the size query and `0` from the write. Every negative result is an error,
/// including invalid input, incomplete enumeration, or a service-status
/// failure. This function only opens SCM/service handles for read access.
///
/// # Safety
/// `service_name` must point to a readable, NUL-terminated UTF-16 string of at
/// most 256 code units. `buffer` must be null when `capacity` is zero, or point
/// to writable storage of at least `capacity` bytes for the duration of the call.
pub unsafe extern "C" fn spanky_get_service_dependents_status_utf8(
    service_name: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    read_service_dependents_status_utf8(service_name, buffer, capacity)
}

#[no_mangle]
/// # Safety
/// `buffer` must be null when `capacity` is zero, or writable for `capacity` bytes.
pub unsafe extern "C" fn spanky_get_driver_status_snapshot_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    read_scm_status_snapshot_utf8(buffer, capacity, 0x0000000B)
}

/// Returns nine tab-separated inventory counts: services observed/stopped,
/// drivers observed/stopped, then PnP observed/present/disabled/absent/problems.
/// A negative result other than a sizing answer means the managed reader must run.
///
/// # Safety
/// `buffer` must be null when `capacity` is zero, or writable for `capacity` bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_inventory_health_counts_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let result = std::panic::catch_unwind(|| {
        let services = unsafe { read_scm_status_counts(0x00000030)? };
        let drivers = unsafe { read_scm_status_counts(0x0000000B)? };
        let pnp = unsafe { read_pnp_health_counts()? };
        Some(format!(
            "{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\n",
            services.0, services.1, drivers.0, drivers.1, pnp.0, pnp.1, pnp.2, pnp.3, pnp.4
        ))
    });
    match result {
        Ok(Some(text)) => unsafe { write_text(&text, buffer, capacity) },
        _ => -1,
    }
}

#[no_mangle]
/// Returns ready fixed-drive capacity snapshots as UTF-8 records.
///
/// Each record is `ROOT\\tAVAILABLE_BYTES\\tTOTAL_BYTES\\n`.
/// A null buffer with zero capacity returns the required positive size as a
/// negative value. Invalid arguments or an unavailable snapshot return `-1`.
///
/// # Safety
/// `buffer` must be null when `capacity` is zero, or point to writable storage
/// of at least `capacity` bytes for the duration of the call.
pub unsafe extern "C" fn spanky_get_fixed_volume_snapshot_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use std::fmt::Write;

    let mask = GetLogicalDrives();
    if mask == 0 {
        return -1;
    }

    let mut output = String::new();
    for index in 0..26u32 {
        if mask & (1u32 << index) == 0 {
            continue;
        }
        let letter = b'A' + index as u8;
        let root = [letter as u16, b':' as u16, b'\\' as u16, 0];
        let root_path = PCWSTR(root.as_ptr());
        if GetDriveTypeW(root_path) != 3 {
            continue;
        }
        let mut available = 0u64;
        let mut total = 0u64;
        if GetDiskFreeSpaceExW(root_path, Some(&mut available), Some(&mut total), None).is_err()
            || total == 0
            || available > total
        {
            continue;
        }
        let _ = writeln!(output, "{}:\t{}\t{}", letter as char, available, total);
    }

    if output.is_empty() {
        output.push('\n');
    }
    let bytes = output.as_bytes();
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() {
        if capacity != 0 {
            return -1;
        }
        return -(bytes.len() as isize);
    }
    if capacity < bytes.len() {
        return -(bytes.len() as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    bytes.len() as isize
}

#[no_mangle]
/// Returns physical disk records as UTF-8.
///
/// Each record is `INDEX\tMODEL\tBUS\tSTATUS\tBYTES\tFIRMWARE\tPNP\tPARTITION\n`.
/// The snapshot uses disk device interfaces and storage IOCTLs; volumes are not
/// used as a substitute. A missing native snapshot returns `-1`.
///
/// # Safety
/// `buffer` must be null when `capacity` is zero, or point to writable storage
/// of at least `capacity` bytes for the duration of the call.
pub unsafe extern "C" fn spanky_get_physical_disk_snapshot_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let output = enumerate_physical_disks();
    if output.is_empty() {
        return -1;
    }
    let bytes = output.as_bytes();
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() {
        return if capacity == 0 {
            -(bytes.len() as isize)
        } else {
            -1
        };
    }
    if capacity < bytes.len() {
        return -(bytes.len() as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    bytes.len() as isize
}

#[no_mangle]
/// Returns fixed-drive metadata and capacity as UTF-8 records.
///
/// Each record is `ROOT\tFILESYSTEM\tLABEL\tAVAILABLE_BYTES\tTOTAL_BYTES\n`.
/// Text fields are sanitized so the tab-delimited ABI remains unambiguous.
/// This is read-only and does not mount, modify, or lock volumes.
///
/// # Safety
/// `buffer` must be null when `capacity` is zero, or point to writable storage
/// of at least `capacity` bytes for the duration of the call.
pub unsafe extern "C" fn spanky_get_fixed_volume_metadata_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use std::fmt::Write;

    let mask = GetLogicalDrives();
    if mask == 0 {
        return -1;
    }
    let mut output = String::new();
    for index in 0..26u32 {
        if mask & (1u32 << index) == 0 {
            continue;
        }
        let letter = b'A' + index as u8;
        let root = [letter as u16, b':' as u16, b'\\' as u16, 0];
        let root_path = PCWSTR(root.as_ptr());
        if GetDriveTypeW(root_path) != 3 {
            continue;
        }
        let mut available = 0u64;
        let mut total = 0u64;
        if GetDiskFreeSpaceExW(root_path, Some(&mut available), Some(&mut total), None).is_err()
            || total == 0
            || available > total
        {
            continue;
        }
        let mut label = [0u16; 261];
        let mut filesystem = [0u16; 261];
        if GetVolumeInformationW(
            root_path,
            Some(&mut label),
            None,
            None,
            None,
            Some(&mut filesystem),
        )
        .is_err()
        {
            continue;
        }
        let label_len = label.iter().position(|x| *x == 0).unwrap_or(label.len());
        let filesystem_len = filesystem
            .iter()
            .position(|x| *x == 0)
            .unwrap_or(filesystem.len());
        let clean = |value: &[u16]| -> String {
            String::from_utf16_lossy(value)
                .replace(['\t', '\r', '\n'], " ")
                .trim()
                .to_string()
        };
        let _ = writeln!(
            output,
            "{}:\t{}\t{}\t{}\t{}",
            letter as char,
            clean(&filesystem[..filesystem_len]),
            clean(&label[..label_len]),
            available,
            total
        );
    }
    if output.is_empty() {
        output.push('\n');
    }
    let bytes = output.as_bytes();
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() {
        if capacity != 0 {
            return -1;
        }
        return -(bytes.len() as isize);
    }
    if capacity < bytes.len() {
        return -(bytes.len() as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    bytes.len() as isize
}

#[no_mangle]
/// Returns local network-adapter snapshots as UTF-8 records.
///
/// Each record is `FRIENDLY_NAME\tADAPTER_ID\tIF_TYPE\tOPER_STATUS\tTX_BPS\tMTU\tIPV4_INDEX\tIPV6_INDEX\n`.
/// A null buffer with zero capacity returns the required size as a negative
/// value. The snapshot is read-only and does not alter adapter configuration.
///
/// # Safety
/// `buffer` must be null when `capacity` is zero, or point to writable storage
/// of at least `capacity` bytes for the duration of the call.
pub unsafe extern "C" fn spanky_get_network_adapter_snapshot_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use std::ffi::CStr;
    use std::fmt::Write;

    let flags = GAA_FLAG_SKIP_ANYCAST
        | GAA_FLAG_SKIP_DNS_SERVER
        | GAA_FLAG_SKIP_MULTICAST
        | GAA_FLAG_SKIP_UNICAST;
    let mut required = 15 * 1024u32;
    let mut adapters = vec![0u8; required as usize];
    let mut result = GetAdaptersAddresses(
        0,
        flags,
        None,
        Some(adapters.as_mut_ptr().cast::<IP_ADAPTER_ADDRESSES_LH>()),
        &mut required,
    );
    if result == 111 {
        if required == 0 || required > 16 * 1024 * 1024 {
            return -1;
        }
        adapters = vec![0u8; required as usize];
        result = GetAdaptersAddresses(
            0,
            flags,
            None,
            Some(adapters.as_mut_ptr().cast::<IP_ADAPTER_ADDRESSES_LH>()),
            &mut required,
        );
    }
    if result != 0 {
        return -1;
    }

    let base = adapters.as_ptr() as usize;
    let end = match base.checked_add(adapters.len()) {
        Some(value) => value,
        None => return -1,
    };
    let mut current = if adapters.len() >= std::mem::size_of::<IP_ADAPTER_ADDRESSES_LH>() {
        base as *mut IP_ADAPTER_ADDRESSES_LH
    } else {
        std::ptr::null_mut()
    };
    let mut output = String::new();
    for _ in 0..256 {
        if current.is_null() {
            break;
        }
        let address = current as usize;
        let size = std::mem::size_of::<IP_ADAPTER_ADDRESSES_LH>();
        if address < base || address.checked_add(size).is_none_or(|value| value > end) {
            return -1;
        }
        let item = std::ptr::read_unaligned(current);
        let friendly = if item.FriendlyName.is_null() {
            String::new()
        } else {
            let mut length = 0usize;
            while length < 512 && *item.FriendlyName.0.add(length) != 0 {
                length += 1;
            }
            String::from_utf16_lossy(std::slice::from_raw_parts(item.FriendlyName.0, length))
        };
        let id = if item.AdapterName.is_null() {
            String::new()
        } else {
            CStr::from_ptr(item.AdapterName.0.cast())
                .to_string_lossy()
                .into_owned()
        };
        let clean = |value: String| value.replace(['\t', '\r', '\n'], " ");
        if !id.is_empty() {
            let _ = writeln!(
                output,
                "{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}",
                clean(friendly),
                clean(id),
                item.IfType,
                item.OperStatus.0,
                item.TransmitLinkSpeed,
                item.Mtu,
                unsafe { item.Anonymous1.Anonymous.IfIndex },
                item.Ipv6IfIndex
            );
        }
        current = item.Next;
    }
    if output.is_empty() {
        output.push('\n');
    }
    let bytes = output.as_bytes();
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() {
        if capacity != 0 {
            return -1;
        }
        return -(bytes.len() as isize);
    }
    if capacity < bytes.len() {
        return -(bytes.len() as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    bytes.len() as isize
}

/// Reads the optional CIM enrichment of one adapter from `root\\StandardCimv2`.
/// Records are `FULLDUPLEX\tRSS\tQUEUES\tRSC\n` where booleans are `-1` unknown,
/// `0` false, `1` true and `QUEUES` is a count or `-1` unknown.
///
/// # Safety
/// `description` and `name` must be readable, NUL-terminated UTF-16 strings.
/// `buffer` must be null when `capacity` is zero, or point to writable storage
/// of at least `capacity` bytes for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_net_adapter_cim_utf8(
    description: *const u16,
    name: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let mut output = match (
        read_bounded_utf16(description, 256),
        read_bounded_utf16(name, 256),
    ) {
        (Some(description), Some(name)) => match cim_read::net_adapter_cim_tsv(&description, &name)
        {
            Some(output) => output,
            None => return -1,
        },
        _ => return -1,
    };
    if output.is_empty() {
        output.push('\n');
    }
    let bytes = output.as_bytes();
    if buffer.is_null() {
        if capacity != 0 {
            return -1;
        }
        return -(bytes.len() as isize);
    }
    if capacity < bytes.len() {
        return -(bytes.len() as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    bytes.len() as isize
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
unsafe fn read_bounded_utf16_units(value: *const u16, limit: usize) -> Option<Vec<u16>> {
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
unsafe fn bounded_utf16_or_empty(value: *const u16, limit: usize) -> Option<String> {
    if value.is_null() {
        return Some(String::new());
    }
    let units = read_bounded_utf16_units(value, limit)?;
    Some(String::from_utf16_lossy(&units))
}

/// Two-step UTF-8 ABI: a null buffer with zero capacity reports the negative
/// required length, anything else copies when the caller supplied room.
unsafe fn emit_cim_rows(output: String, buffer: *mut u8, capacity: usize) -> isize {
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

#[no_mangle]
/// Reads the `root\default` SystemRestore records as UTF-8 TSV rows
/// `DESCRIPTION\tCREATION_UNIX_MS\n`; `-1` is a row whose timestamp could not
/// be parsed. Pure read: no restore point is created, removed or modified.
///
/// # Safety
/// `buffer` must be null when `capacity` is zero, or point to writable storage
/// of at least `capacity` bytes for the duration of the call.
pub unsafe extern "C" fn spanky_get_system_restore_records_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    match cim_read::system_restore_records_tsv() {
        Some(output) => emit_cim_rows(output, buffer, capacity),
        None => -1,
    }
}

#[no_mangle]
/// Reads the install state of the fixed optional-feature list as UTF-8 TSV rows
/// `NAME\tINSTALL_STATE\n`, where `-1` is an unreadable property. Pure read.
///
/// # Safety
/// `buffer` must be null when `capacity` is zero, or point to writable storage
/// of at least `capacity` bytes for the duration of the call.
pub unsafe extern "C" fn spanky_get_optional_feature_states_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    match cim_read::optional_feature_states_tsv() {
        Some(output) => emit_cim_rows(output, buffer, capacity),
        None => -1,
    }
}

#[no_mangle]
/// Reads the disabled `ms_tcpip6` / `ms_pacer` bindings as UTF-8 TSV rows
/// `NAME\tCOMPONENT_ID\n`; an empty result means nothing is disabled. Pure read.
///
/// # Safety
/// `buffer` must be null when `capacity` is zero, or point to writable storage
/// of at least `capacity` bytes for the duration of the call.
pub unsafe extern "C" fn spanky_get_disabled_bindings_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    match cim_read::disabled_binding_rows_tsv() {
        Some(output) => emit_cim_rows(output, buffer, capacity),
        None => -1,
    }
}

#[no_mangle]
/// Reads one adapter's link settings as a single UTF-8 TSV row
/// `MEDIA_CONNECT\tRSS\tRSC_IPV4\tRSC_IPV6\tSELECTIVE_SUSPEND`, where `-3` is a
/// rejected query, `-2` a class with no row and `-1` an unreadable property.
/// Pure read: no adapter, binding or driver is changed.
///
/// # Safety
/// `name` must be null or a UTF-16 string of at most 256 units. `buffer` must be
/// null when `capacity` is zero, or point to writable storage of at least
/// `capacity` bytes.
pub unsafe extern "C" fn spanky_get_nic_link_settings_utf8(
    name: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    match read_bounded_utf16(name, 256)
        .as_deref()
        .and_then(cim_read::nic_link_settings_tsv)
    {
        Some(output) => emit_cim_rows(output, buffer, capacity),
        None => -1,
    }
}

#[no_mangle]
/// Reads one adapter's `MediaConnectState`: `-4` when the read did not run,
/// `-3` a rejected query, `-2` no row, `-1` an unreadable property, otherwise
/// the provider state. Pure read, polled by the link wait after a restart.
///
/// # Safety
/// `name` must be null or a UTF-16 string of at most 256 units.
pub unsafe extern "C" fn spanky_get_nic_media_connect_state(name: *const u16) -> i32 {
    match read_bounded_utf16(name, 256).as_deref() {
        Some(name) => cim_read::nic_media_connect_state(name) as i32,
        None => cim_read::READ_UNAVAILABLE as i32,
    }
}

#[no_mangle]
/// Reads one adapter's advanced driver properties as UTF-8 TSV rows
/// `PATH\tDISPLAY_NAME\tDISPLAY_VALUE\tREGISTRY_KEYWORD\tREGISTRY_VALUES\t
/// VALID_DISPLAY_VALUES\tVALID_REGISTRY_VALUES\n`, where several values in one
/// property are separated by U+001F. `-1` means the read cannot be trusted at
/// all, so the caller must not treat it as an empty property set. Pure read: no
/// property, driver or adapter setting is written.
///
/// # Safety
/// `name` must be null or a UTF-16 string of at most 256 units. `buffer` must be
/// null when `capacity` is zero, or point to writable storage of at least
/// `capacity` bytes.
pub unsafe extern "C" fn spanky_get_nic_advanced_properties_utf8(
    name: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    match read_bounded_utf16(name, 256)
        .as_deref()
        .and_then(cim_read::nic_advanced_properties_tsv)
    {
        Some(output) => emit_cim_rows(output, buffer, capacity),
        None => -1,
    }
}

/// Memory Compression switch as reported by the PS_MMAgent provider:
/// `1` enabled, `0` disabled, `-1` the state could not be read.
#[no_mangle]
pub extern "C" fn spanky_get_memory_compression_state() -> i32 {
    match cim_read::memory_compression_state() {
        Some(true) => 1,
        Some(false) => 0,
        None => -1,
    }
}

/// Whether a CIM namespace answers a connect attempt: `1` available, `0` not
/// available, `-1` a namespace this build does not know. Only the namespaces
/// the Optimizer probes are accepted.
///
/// # Safety
/// `namespace` must be null or point to a UTF-16 string of at most 256 units.
#[no_mangle]
pub unsafe extern "C" fn spanky_is_cim_namespace_available(namespace: *const u16) -> i32 {
    let available = read_bounded_utf16(namespace, 256)
        .as_deref()
        .and_then(cim_read::namespace_available);
    match available {
        Some(true) => 1,
        Some(false) => 0,
        None => -1,
    }
}

/// Returns adapter data needed by MTU discovery and DNS inspection: IPv4
/// gateway, DNS servers and the IPv4 unicast addresses of every interface.
/// Records are
/// `NAME\tDESCRIPTION\tTYPE\tUP\tSPEED\tMTU\tIPV4_INDEX\tIPV6_INDEX\tGATEWAY\tDNS_CSV\tIPV6_UNICAST_COUNT\tIPV4_UNICAST_CSV\n`.
/// `GATEWAY` is the first IPv4 gateway the interface reports, with the unusable
/// `0.0.0.0` and `0.0.0.1` placeholders skipped. `DNS_CSV` keeps the order the
/// interface reports, so the managed display order and before/after comparisons
/// stay identical to the operating system.
///
/// # Safety
/// `buffer` must be null when `capacity` is zero, or point to writable storage
/// of at least `capacity` bytes for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_mtu_adapter_snapshot_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use std::fmt::Write;
    use windows::Win32::NetworkManagement::IpHelper::{
        IP_ADAPTER_DNS_SERVER_ADDRESS_XP, IP_ADAPTER_GATEWAY_ADDRESS_LH,
    };
    use windows::Win32::Networking::WinSock::{SOCKADDR, SOCKADDR_IN, SOCKADDR_IN6};

    let flags = GAA_FLAG_SKIP_ANYCAST | GAA_FLAG_SKIP_MULTICAST | GAA_FLAG_INCLUDE_GATEWAYS;
    let mut required = 15 * 1024u32;
    let mut adapters = vec![0u8; required as usize];
    let mut result = GetAdaptersAddresses(
        0,
        flags,
        None,
        Some(adapters.as_mut_ptr().cast::<IP_ADAPTER_ADDRESSES_LH>()),
        &mut required,
    );
    if result == 111 {
        if required == 0 || required > 16 * 1024 * 1024 {
            return -1;
        }
        adapters = vec![0u8; required as usize];
        result = GetAdaptersAddresses(
            0,
            flags,
            None,
            Some(adapters.as_mut_ptr().cast::<IP_ADAPTER_ADDRESSES_LH>()),
            &mut required,
        );
    }
    if result != 0 {
        return -1;
    }

    let base = adapters.as_ptr() as usize;
    let Some(end) = base.checked_add(adapters.len()) else {
        return -1;
    };
    let within = |ptr: *const u8, length: usize| {
        let address = ptr as usize;
        address >= base && address.checked_add(length).is_some_and(|v| v <= end)
    };
    let mut current = if adapters.len() >= std::mem::size_of::<IP_ADAPTER_ADDRESSES_LH>() {
        base as *mut IP_ADAPTER_ADDRESSES_LH
    } else {
        std::ptr::null_mut()
    };
    let mut output = String::new();
    for _ in 0..256 {
        if current.is_null() {
            break;
        }
        let address = current as usize;
        if address < base
            || address
                .checked_add(std::mem::size_of::<IP_ADAPTER_ADDRESSES_LH>())
                .is_none_or(|v| v > end)
        {
            return -1;
        }
        let item = std::ptr::read_unaligned(current);
        let read_wide = |ptr: windows::core::PWSTR| -> String {
            if ptr.is_null() || !within(ptr.0.cast(), 2) {
                return String::new();
            }
            let mut length = 0usize;
            while length < 512 && within(ptr.0.add(length).cast(), 2) && *ptr.0.add(length) != 0 {
                length += 1;
            }
            String::from_utf16_lossy(std::slice::from_raw_parts(ptr.0, length))
        };
        let name = read_wide(item.FriendlyName);
        let description = read_wide(item.Description);
        let clean = |value: String| value.replace(['\t', '\r', '\n'], " ");

        let mut gateway = String::new();
        let mut gateway_found = false;
        let mut gw = item.FirstGatewayAddress;
        for _ in 0..64 {
            if gw.is_null() {
                break;
            }
            let ga = gw as usize;
            if ga < base
                || ga
                    .checked_add(std::mem::size_of::<IP_ADAPTER_GATEWAY_ADDRESS_LH>())
                    .is_none_or(|v| v > end)
            {
                return -1;
            }
            let entry = std::ptr::read_unaligned(gw);
            if !entry.Address.lpSockaddr.is_null()
                && entry.Address.iSockaddrLength as usize >= std::mem::size_of::<SOCKADDR_IN>()
                && within(
                    entry.Address.lpSockaddr.cast(),
                    std::mem::size_of::<SOCKADDR_IN>(),
                )
                && (*entry.Address.lpSockaddr).sa_family.0 == 2
            {
                let sin = std::ptr::read_unaligned(entry.Address.lpSockaddr.cast::<SOCKADDR_IN>());
                let bytes = sin.sin_addr.S_un.S_addr.to_ne_bytes();
                if bytes != [0, 0, 0, 0] && bytes != [0, 0, 0, 1] {
                    let _ = write!(
                        gateway,
                        "{}.{}.{}.{}",
                        bytes[0], bytes[1], bytes[2], bytes[3]
                    );
                    gateway_found = true;
                    break;
                }
            }
            gw = entry.Next;
        }
        if !gw.is_null() && !gateway_found {
            return -1;
        }

        let mut dns = Vec::new();
        let mut dns_ptr = item.FirstDnsServerAddress;
        for _ in 0..64 {
            if dns_ptr.is_null() {
                break;
            }
            let da = dns_ptr as usize;
            if da < base
                || da
                    .checked_add(std::mem::size_of::<IP_ADAPTER_DNS_SERVER_ADDRESS_XP>())
                    .is_none_or(|v| v > end)
            {
                return -1;
            }
            let entry = std::ptr::read_unaligned(dns_ptr);
            if !entry.Address.lpSockaddr.is_null()
                && entry.Address.iSockaddrLength >= std::mem::size_of::<SOCKADDR>() as i32
                && within(
                    entry.Address.lpSockaddr.cast(),
                    std::mem::size_of::<SOCKADDR>(),
                )
            {
                let family = (*entry.Address.lpSockaddr).sa_family.0;
                if family == 2
                    && entry.Address.iSockaddrLength as usize >= std::mem::size_of::<SOCKADDR_IN>()
                    && within(
                        entry.Address.lpSockaddr.cast(),
                        std::mem::size_of::<SOCKADDR_IN>(),
                    )
                {
                    let sin =
                        std::ptr::read_unaligned(entry.Address.lpSockaddr.cast::<SOCKADDR_IN>());
                    let b = sin.sin_addr.S_un.S_addr.to_ne_bytes();
                    if b != [0, 0, 0, 0] {
                        dns.push(format!("{}.{}.{}.{}", b[0], b[1], b[2], b[3]));
                    }
                } else if family == 23
                    && entry.Address.iSockaddrLength as usize >= std::mem::size_of::<SOCKADDR_IN6>()
                    && within(
                        entry.Address.lpSockaddr.cast(),
                        std::mem::size_of::<SOCKADDR_IN6>(),
                    )
                {
                    let sin6 =
                        std::ptr::read_unaligned(entry.Address.lpSockaddr.cast::<SOCKADDR_IN6>());
                    let bytes = sin6.sin6_addr.u.Byte;
                    if bytes != [0; 16] {
                        // .NET never renders the zone id for DNS servers, so
                        // sin6_scope_id stays out of the string for parity.
                        dns.push(std::net::Ipv6Addr::from(bytes).to_string());
                    }
                }
            }
            dns_ptr = entry.Next;
        }
        if !dns_ptr.is_null() {
            return -1;
        }
        // The list stays in the order the interface reports it, so the managed
        // display order and every before/after fingerprint comparison match the
        // operating system instead of a re-sorted copy of it.

        let mut ipv6_unicast_count = 0u32;
        let mut ipv4_unicast = String::new();
        let mut unicast = item.FirstUnicastAddress;
        for _ in 0..256 {
            if unicast.is_null() {
                break;
            }
            let ua = unicast as usize;
            if ua < base
                || ua
                    .checked_add(std::mem::size_of::<IP_ADAPTER_UNICAST_ADDRESS_LH>())
                    .is_none_or(|v| v > end)
            {
                return -1;
            }
            let entry = std::ptr::read_unaligned(unicast);
            if !entry.Address.lpSockaddr.is_null()
                && entry.Address.iSockaddrLength as usize >= std::mem::size_of::<SOCKADDR_IN>()
                && within(
                    entry.Address.lpSockaddr.cast(),
                    std::mem::size_of::<SOCKADDR_IN>(),
                )
                && (*entry.Address.lpSockaddr).sa_family.0 == 2
            {
                let sin = std::ptr::read_unaligned(entry.Address.lpSockaddr.cast::<SOCKADDR_IN>());
                let bytes = sin.sin_addr.S_un.S_addr.to_ne_bytes();
                if bytes != [0, 0, 0, 0] {
                    if !ipv4_unicast.is_empty() {
                        ipv4_unicast.push(',');
                    }
                    let _ = write!(
                        ipv4_unicast,
                        "{}.{}.{}.{}",
                        bytes[0], bytes[1], bytes[2], bytes[3]
                    );
                }
            }
            if !entry.Address.lpSockaddr.is_null()
                && entry.Address.iSockaddrLength as usize >= std::mem::size_of::<SOCKADDR_IN6>()
                && within(
                    entry.Address.lpSockaddr.cast(),
                    std::mem::size_of::<SOCKADDR_IN6>(),
                )
                && (*entry.Address.lpSockaddr).sa_family.0 == 23
            {
                let sin6 =
                    std::ptr::read_unaligned(entry.Address.lpSockaddr.cast::<SOCKADDR_IN6>());
                if sin6.sin6_addr.u.Byte != [0; 16] {
                    ipv6_unicast_count = ipv6_unicast_count.saturating_add(1);
                }
            }
            unicast = entry.Next;
        }
        if !unicast.is_null() {
            return -1;
        }
        let mut id_bytes = Vec::new();
        if !item.AdapterName.is_null() && within(item.AdapterName.0.cast(), 1) {
            for index in 0..4096usize {
                let ptr = item.AdapterName.0.cast::<u8>().add(index);
                if !within(ptr, 1) {
                    return -1;
                }
                let byte = *ptr;
                if byte == 0 {
                    break;
                }
                id_bytes.push(byte);
                if index == 4095 {
                    return -1;
                }
            }
        }
        let id = String::from_utf8_lossy(&id_bytes).into_owned();
        if !id.is_empty() {
            let _ = writeln!(
                output,
                "{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}\t{}",
                clean(name),
                clean(description),
                item.IfType,
                u8::from(item.OperStatus.0 == 1),
                item.TransmitLinkSpeed,
                item.Mtu,
                item.Anonymous1.Anonymous.IfIndex,
                item.Ipv6IfIndex,
                gateway,
                dns.join(","),
                ipv6_unicast_count,
                ipv4_unicast
            );
        }
        current = item.Next;
    }
    if !current.is_null() {
        return -1;
    }
    if output.is_empty() {
        output.push('\n');
    }
    let bytes = output.as_bytes();
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() {
        return if capacity == 0 {
            -(bytes.len() as isize)
        } else {
            -1
        };
    }
    if capacity < bytes.len() {
        return -(bytes.len() as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    bytes.len() as isize
}

/// Reads one IP interface MTU for the specified family and interface index.
///
/// # Safety
/// `mtu` must point to one writable `u32`.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_get_interface_mtus(
    interface_index: u32,
    family: u16,
    mtu: *mut u32,
) -> i32 {
    if interface_index == 0 || !(family == 2 || family == 23) || mtu.is_null() {
        return 0;
    }
    let mut row = MIB_IPINTERFACE_ROW {
        Family: windows::Win32::Networking::WinSock::ADDRESS_FAMILY(family),
        InterfaceIndex: interface_index,
        ..Default::default()
    };
    if GetIpInterfaceEntry(&mut row).0 != 0
        || !(576..=9000).contains(&row.NlMtu)
        || (family == 23 && row.NlMtu < 1280)
    {
        return 0;
    }
    *mtu = row.NlMtu;
    1
}

/// Sends one ICMP echo; returns 0 for no verdict, 1 for loss and 2 for success with RTT in milliseconds.
/// # Safety
/// `target` must be NUL-terminated UTF-16 and `round_trip_ms` must be writable.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_icmp_echo(
    target: *const u16,
    timeout_ms: u32,
    round_trip_ms: *mut u32,
) -> i32 {
    if round_trip_ms.is_null() {
        return 0;
    }
    let Some(target) = read_bounded_utf16(target, 1023) else {
        return 0;
    };
    let result = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
        icmp_echo::echo(&target, timeout_ms)
    }))
    .ok()
    .flatten();
    let Some((success, rtt)) = result else {
        *round_trip_ms = 0;
        return 0;
    };
    *round_trip_ms = if success { rtt } else { 0 };
    if success {
        2
    } else {
        1
    }
}

/// Exchanges one UDP DNS datagram; 0 falls back, 1 returns bytes and 2 reports transport failure.
/// # Safety
/// `address` must be NUL-terminated UTF-16, `request` and `response` must match
/// their lengths, and the output pointers must be writable.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_dns_udp_query(
    address: *const u16,
    port: u16,
    request: *const u8,
    request_length: usize,
    timeout_ms: u32,
    response: *mut u8,
    response_capacity: usize,
    response_length: *mut usize,
    elapsed_us: *mut u64,
) -> i32 {
    if response_length.is_null() || elapsed_us.is_null() {
        return 0;
    }
    *response_length = 0;
    *elapsed_us = 0;
    if request.is_null()
        || response.is_null()
        || !(12..=512).contains(&request_length)
        || response_capacity < 65_507
        || response_capacity > isize::MAX as usize
        || port == 0
        || !(1..=5000).contains(&timeout_ms)
    {
        return 0;
    }
    let Some(address) = read_bounded_utf16(address, 63) else {
        return 0;
    };
    let request = std::slice::from_raw_parts(request, request_length);
    let response = std::slice::from_raw_parts_mut(response, response_capacity);
    let outcome = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
        dns_udp::query(&address, port, request, timeout_ms, response)
    }))
    .ok()
    .flatten();
    let Some(outcome) = outcome else {
        return 0;
    };
    match outcome {
        dns_udp::Outcome::Received {
            len,
            elapsed_us: elapsed,
        } => {
            *response_length = len;
            *elapsed_us = elapsed;
            1
        }
        dns_udp::Outcome::Failed {
            elapsed_us: elapsed,
        } => {
            *elapsed_us = elapsed;
            2
        }
    }
}

/// Sends one bounded IPv4 ICMP echo with the Don't Fragment flag.
/// Returns 1 only for a successful echo reply, otherwise 0.
///
/// # Safety
/// This function has no pointer arguments.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_ipv4_df_echo(
    destination_address: u32,
    payload_bytes: u16,
    timeout_ms: u32,
) -> i32 {
    use windows::Win32::NetworkManagement::IpHelper::{
        IcmpCloseHandle, IcmpCreateFile, IcmpSendEcho, ICMP_ECHO_REPLY, IP_FLAG_DF,
        IP_OPTION_INFORMATION, IP_SUCCESS,
    };

    if destination_address == 0
        || !(548..=1472).contains(&payload_bytes)
        || !(1..=5000).contains(&timeout_ms)
    {
        return 0;
    }

    let Ok(handle) = IcmpCreateFile() else {
        return 0;
    };
    let payload = vec![0u8; payload_bytes as usize];
    let reply_size = std::mem::size_of::<ICMP_ECHO_REPLY>() + payload_bytes as usize;
    let words = reply_size.div_ceil(std::mem::size_of::<usize>());
    let mut reply_storage = vec![0usize; words];
    let reply = reply_storage.as_mut_ptr().cast::<ICMP_ECHO_REPLY>();
    let options = IP_OPTION_INFORMATION {
        Ttl: 64,
        Flags: IP_FLAG_DF as u8,
        ..Default::default()
    };
    let sent = IcmpSendEcho(
        handle,
        destination_address,
        payload.as_ptr().cast(),
        payload_bytes,
        Some(&options),
        reply.cast(),
        reply_size as u32,
        timeout_ms,
    );
    let success = sent > 0 && (*reply).Status == IP_SUCCESS;
    let _ = IcmpCloseHandle(handle);
    i32::from(success)
}

/// Applies one interface MTU, using only the selected IP family and index.
/// This mutating ABI is deliberately narrow; callers must preserve snapshot,
/// authorization, read-back, and rollback policy around it.
///
/// # Safety
/// This function has no pointer arguments; the caller must authorize the network mutation.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_set_interface_mtu(
    interface_index: u32,
    family: u16,
    mtu: u32,
) -> i32 {
    if interface_index == 0
        || !(family == 2 || family == 23)
        || !(576..=9000).contains(&mtu)
        || (family == 23 && mtu < 1280)
    {
        return 0;
    }
    let mut row = MIB_IPINTERFACE_ROW {
        Family: windows::Win32::Networking::WinSock::ADDRESS_FAMILY(family),
        InterfaceIndex: interface_index,
        ..Default::default()
    };
    if GetIpInterfaceEntry(&mut row).0 != 0 {
        return 0;
    }
    row.NlMtu = mtu;
    if family == 2 {
        // GetIpInterfaceEntry reports the dead IPv4 site prefix as 64, which
        // SetIpInterfaceEntry rejects as an invalid parameter (87), so the
        // round-tripped row could never be written back. The field is
        // unsupported for IPv4 and the documented value for a set is zero.
        row.SitePrefixLength = 0;
    }
    if SetIpInterfaceEntry(&mut row).0 == 0 {
        1
    } else {
        0
    }
}

/// Returns the current process table as UTF-8 records.
///
/// Each record is `PROCESS_NAME\tPID\tWORKING_SET_BYTES\tCPU_100NS_TICKS\n`.
/// A null buffer with zero capacity returns the required size as a negative value.
/// `include_counters` controls whether the per-process counters are queried; the
/// fields remain present and are zero when it is false. Mode 5 additionally
/// emits private bytes and omits entries whose CPU or private counter is unreadable.
/// Mode 6 has mode 3's record shape but skips the system-wide thread enumeration,
/// so its thread-count field is always zero. Mode 7 adds previous CPU ticks through
/// an explicit history handle. Mode 8 additionally resolves adaptive name reuse in
/// the same pass and marks it in status bit 2.
///
/// # Safety
/// `buffer` must be null for a size query, or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_process_snapshot_utf8(
    buffer: *mut u8,
    capacity: usize,
    include_counters: i32,
) -> isize {
    unsafe { write_process_snapshot(buffer, capacity, include_counters, None, None, None) }
}

const TOP_WORKING_SET_COUNT: usize = 30;

struct TopWorkingSetProcess {
    name_start: usize,
    name_length: usize,
    pid: u32,
    working_set: u64,
    index: usize,
}

fn process_image_stem(units: &[u16]) -> &[u16] {
    let stem_end = units
        .iter()
        .rposition(|&unit| unit == u16::from(b'.'))
        .filter(|&index| index > 0)
        .unwrap_or(units.len());
    &units[..stem_end]
}

#[derive(Clone, Copy)]
pub(crate) struct AdaptiveProcessSnapshotPolicy {
    pub(crate) comparable_window: bool,
    pub(crate) refresh_names: bool,
    pub(crate) foreground_pid: u32,
}

struct ProcessCounterRow<'a> {
    pid: u32,
    name: &'a str,
    working_set: u64,
    cpu_ticks: u64,
    thread_count: u32,
    memory_read: bool,
    cpu_read: bool,
    creation_time: Option<u64>,
}

#[allow(clippy::too_many_arguments)]
fn append_process_counter_row(
    output: &mut String,
    include_counters: i32,
    row: ProcessCounterRow<'_>,
    history: &mut Option<&mut crate::process_cpu_history::ProcessCpuHistory>,
    adaptive: Option<AdaptiveProcessSnapshotPolicy>,
    load_summary: Option<&mut crate::adaptive_process_load::AdaptiveProcessLoadAccumulator>,
) -> bool {
    use std::fmt::Write;

    let status = (u32::from(row.memory_read)) | (u32::from(row.cpu_read) << 1);
    if include_counters == 8 {
        let policy = adaptive.expect("mode 8 requires an adaptive policy");
        let cpu_known = row.cpu_read && row.cpu_ticks <= i64::MAX as u64;
        let (name_source, previous_ticks) = history
            .as_deref()
            .expect("mode 8 requires a history handle")
            .adaptive_source(
                row.pid,
                policy.comparable_window,
                policy.refresh_names,
                policy.foreground_pid,
                cpu_known,
                row.cpu_ticks,
                row.creation_time,
            );
        let name_reused = matches!(
            name_source,
            crate::process_cpu_history::AdaptiveNameSource::Previous(_)
        );
        let effective_name = history
            .as_deref()
            .expect("mode 8 requires a history handle")
            .adaptive_name(name_source, row.name);
        let status = status | (u32::from(name_reused) << 2);
        if let Some(accumulator) = load_summary {
            let (Ok(pid), Ok(working_set), Ok(thread_count)) = (
                i32::try_from(row.pid),
                i64::try_from(row.working_set),
                i32::try_from(row.thread_count),
            ) else {
                return false;
            };
            if accumulator
                .push(crate::adaptive_process_load::AdaptiveProcessLoadRow {
                    name: effective_name,
                    pid,
                    working_set,
                    cpu_ticks: row.cpu_ticks,
                    thread_count,
                    status,
                    previous_ticks,
                })
                .is_err()
            {
                return false;
            }
        } else {
            let _ = writeln!(
                output,
                "{}\t{}\t{}\t{}\t{}\t{}\t{}",
                effective_name,
                row.pid,
                row.working_set,
                row.cpu_ticks,
                row.thread_count,
                status,
                previous_ticks
            );
        }
        if let Some(history) = history.as_deref_mut() {
            if cpu_known {
                history.stage_adaptive_source(
                    row.pid,
                    row.name,
                    name_source,
                    row.cpu_ticks,
                    row.creation_time,
                );
            } else {
                history.stage_unreadable();
            }
        }
    } else if include_counters == 7 {
        let previous_ticks = if row.cpu_read {
            history
                .as_deref()
                .and_then(|history| {
                    history.previous_cpu_ticks(row.pid, row.name, row.creation_time)
                })
                .unwrap_or(-1)
        } else {
            -1
        };
        let _ = writeln!(
            output,
            "{}\t{}\t{}\t{}\t{}\t{}\t{}",
            row.name,
            row.pid,
            row.working_set,
            row.cpu_ticks,
            row.thread_count,
            status,
            previous_ticks
        );
        if let Some(history) = history.as_deref_mut() {
            if row.cpu_read {
                history.stage(row.pid, row.name, row.cpu_ticks, row.creation_time);
            } else {
                history.stage_unreadable();
            }
        }
    } else {
        let _ = writeln!(
            output,
            "{}\t{}\t{}\t{}\t{}\t{}",
            row.name, row.pid, row.working_set, row.cpu_ticks, row.thread_count, status
        );
    }
    true
}

fn finish_process_snapshot(
    buffer: *mut u8,
    capacity: usize,
    include_counters: i32,
    output: String,
    history: Option<&mut crate::process_cpu_history::ProcessCpuHistory>,
    load_summary: Option<&mut crate::adaptive_process_load::AdaptiveProcessLoadAccumulator>,
) -> isize {
    if matches!(include_counters, 7 | 8) {
        if let Some(history) = history {
            if !history.finish_prepare() {
                return -1;
            }
        }
    }
    let summary;
    let bytes = if let Some(accumulator) = load_summary {
        if accumulator.is_empty() {
            return -1;
        }
        summary = match accumulator.write_summary() {
            Ok(bytes) => bytes,
            Err(()) => return -1,
        };
        summary.as_slice()
    } else {
        output.as_bytes()
    };
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() {
        return -(bytes.len() as isize);
    }
    if capacity < bytes.len() {
        return -(bytes.len() as isize);
    }
    // SAFETY: the caller supplied a writable buffer with the reported capacity.
    unsafe {
        std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    }
    bytes.len() as isize
}

pub(crate) unsafe fn write_process_snapshot(
    buffer: *mut u8,
    capacity: usize,
    include_counters: i32,
    mut history: Option<&mut crate::process_cpu_history::ProcessCpuHistory>,
    adaptive: Option<AdaptiveProcessSnapshotPolicy>,
    mut load_summary: Option<&mut crate::adaptive_process_load::AdaptiveProcessLoadAccumulator>,
) -> isize {
    use std::fmt::Write;
    if buffer.is_null() && capacity != 0 {
        return -1;
    }
    if load_summary.is_some() && include_counters != 8 {
        return -1;
    }
    if include_counters == 8 {
        let Some(history) = history.as_deref_mut() else {
            return -1;
        };
        if adaptive.is_none() {
            return -1;
        }
        history.begin_prepare();
    } else if include_counters == 7 {
        let Some(history) = history.as_deref_mut() else {
            return -1;
        };
        history.begin_prepare();
    }
    let system_rows = if matches!(include_counters, 3 | 6 | 7 | 8) {
        query_system_process_snapshot()
    } else {
        None
    };
    let mut output = match (&system_rows, &load_summary) {
        (Some(snapshot), None) => String::with_capacity(snapshot.rows.len().saturating_mul(48)),
        _ => String::new(),
    };
    if let Some(snapshot) = system_rows {
        for row in &snapshot.rows {
            let cpu_read = row.creation_time != 0;
            let name = &snapshot.names[row.name_start..row.name_start + row.name_len];
            if !append_process_counter_row(
                &mut output,
                include_counters,
                ProcessCounterRow {
                    pid: row.pid,
                    name,
                    working_set: row.working_set,
                    cpu_ticks: row.cpu_ticks,
                    thread_count: row.thread_count,
                    memory_read: true,
                    cpu_read,
                    creation_time: (row.creation_time != 0).then_some(row.creation_time),
                },
                &mut history,
                adaptive,
                load_summary.as_deref_mut(),
            ) {
                return -1;
            }
        }
        return finish_process_snapshot(
            buffer,
            capacity,
            include_counters,
            output,
            history,
            load_summary,
        );
    }
    let Ok(snapshot) = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0) else {
        return -1;
    };
    let system_counters = if matches!(include_counters, 2 | 4) {
        query_system_process_counters()
    } else {
        None
    };
    let thread_counts = if matches!(include_counters, 3 | 8) && system_counters.is_none() {
        let thread_snapshot = match CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD, 0) {
            Ok(snapshot) => snapshot,
            Err(_) => {
                let _ = CloseHandle(snapshot);
                return -1;
            }
        };
        let mut counts = std::collections::HashMap::<u32, u32>::new();
        let mut thread = THREADENTRY32 {
            dwSize: std::mem::size_of::<THREADENTRY32>() as u32,
            ..Default::default()
        };
        let mut has_thread = Thread32First(thread_snapshot, &mut thread).is_ok();
        while has_thread {
            let count = counts.entry(thread.th32OwnerProcessID).or_default();
            *count = count.saturating_add(1);
            has_thread = Thread32Next(thread_snapshot, &mut thread).is_ok();
        }
        let _ = CloseHandle(thread_snapshot);
        Some(counts)
    } else {
        None
    };
    let mut top_entries: Vec<TopWorkingSetProcess> = Vec::new();
    let mut top_names: Vec<u16> = Vec::new();
    let mut top_candidate_index = 0usize;
    if include_counters == 4 {
        top_entries.reserve(TOP_WORKING_SET_COUNT);
        top_names.reserve(1024);
    }
    let mut entry = PROCESSENTRY32W {
        dwSize: std::mem::size_of::<PROCESSENTRY32W>() as u32,
        ..Default::default()
    };
    let mut has_entry = Process32FirstW(snapshot, &mut entry).is_ok();
    while has_entry {
        let pid = entry.th32ProcessID;
        if pid != 0 {
            let end = entry
                .szExeFile
                .iter()
                .position(|&value| value == 0)
                .unwrap_or(entry.szExeFile.len());
            let name_units = process_image_stem(&entry.szExeFile[..end]);
            let owned_name = if include_counters == 4 {
                String::new()
            } else {
                String::from_utf16_lossy(name_units)
            };
            let name = owned_name.as_str();
            let (mut working_set, mut cpu_ticks, mut private_bytes, mut creation_time) =
                (0u64, 0u64, 0u64, None::<u64>);
            let (mut memory_read, mut cpu_read, mut private_read) = (false, false, false);
            if include_counters != 0 {
                memory_read = if let Some(counters) = system_counters.as_ref() {
                    counters
                        .get(&pid)
                        .map(|value| {
                            working_set = value.working_set;
                            true
                        })
                        .unwrap_or(false)
                } else {
                    false
                };
                // Activity consumes only the working set. Its system-wide
                // snapshot already supplies that value, so avoid opening a
                // process handle solely to collect unused CPU ticks.
                if (include_counters != 2 && include_counters != 4) || !memory_read {
                    if let Ok(handle) = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid) {
                        if !memory_read {
                            let mut counters = PROCESS_MEMORY_COUNTERS {
                                cb: std::mem::size_of::<PROCESS_MEMORY_COUNTERS>() as u32,
                                ..Default::default()
                            };
                            memory_read = GetProcessMemoryInfo(
                                handle,
                                &mut counters,
                                std::mem::size_of::<PROCESS_MEMORY_COUNTERS>() as u32,
                            )
                            .is_ok();
                            if memory_read {
                                working_set = counters.WorkingSetSize as u64;
                                private_bytes = counters.PagefileUsage as u64;
                                private_read = true;
                            }
                        }
                        if include_counters == 5 && !private_read {
                            let mut counters = PROCESS_MEMORY_COUNTERS {
                                cb: std::mem::size_of::<PROCESS_MEMORY_COUNTERS>() as u32,
                                ..Default::default()
                            };
                            private_read = GetProcessMemoryInfo(
                                handle,
                                &mut counters,
                                std::mem::size_of::<PROCESS_MEMORY_COUNTERS>() as u32,
                            )
                            .is_ok();
                            if private_read {
                                private_bytes = counters.PagefileUsage as u64;
                                if !memory_read {
                                    working_set = counters.WorkingSetSize as u64;
                                    memory_read = true;
                                }
                            }
                        }
                        if include_counters != 2 && include_counters != 4 {
                            let (mut creation, mut exit, mut kernel, mut user) = (
                                windows::Win32::Foundation::FILETIME::default(),
                                windows::Win32::Foundation::FILETIME::default(),
                                windows::Win32::Foundation::FILETIME::default(),
                                windows::Win32::Foundation::FILETIME::default(),
                            );
                            if GetProcessTimes(
                                handle,
                                &mut creation,
                                &mut exit,
                                &mut kernel,
                                &mut user,
                            )
                            .is_ok()
                            {
                                cpu_read = true;
                                let ticks = |time: windows::Win32::Foundation::FILETIME| {
                                    (u64::from(time.dwHighDateTime) << 32)
                                        | u64::from(time.dwLowDateTime)
                                };
                                creation_time = Some(ticks(creation));
                                cpu_ticks = ticks(kernel).saturating_add(ticks(user));
                            }
                        }
                        let _ = CloseHandle(handle);
                    }
                }
                if include_counters == 2 && !memory_read {
                    has_entry = Process32NextW(snapshot, &mut entry).is_ok();
                    continue;
                }
                if include_counters == 4 && !memory_read {
                    has_entry = Process32NextW(snapshot, &mut entry).is_ok();
                    continue;
                }
                if include_counters == 5 && (!private_read || !cpu_read) {
                    has_entry = Process32NextW(snapshot, &mut entry).is_ok();
                    continue;
                }
            }
            if include_counters == 4 {
                let index = top_candidate_index;
                top_candidate_index += 1;
                let insert_at = top_entries.partition_point(|entry| {
                    entry.working_set > working_set
                        || (entry.working_set == working_set && entry.index < index)
                });
                if top_entries.len() < TOP_WORKING_SET_COUNT || insert_at < TOP_WORKING_SET_COUNT {
                    if top_entries.len() == TOP_WORKING_SET_COUNT {
                        top_entries.pop();
                    }
                    let name_start = top_names.len();
                    top_names.extend_from_slice(name_units);
                    top_entries.insert(
                        insert_at,
                        TopWorkingSetProcess {
                            name_start,
                            name_length: name_units.len(),
                            pid,
                            working_set,
                            index,
                        },
                    );
                }
            } else if matches!(include_counters, 3 | 6 | 7 | 8) {
                let thread_count = if matches!(include_counters, 3 | 8) {
                    thread_counts
                        .as_ref()
                        .and_then(|counts| counts.get(&pid))
                        .copied()
                        .unwrap_or(0)
                } else {
                    0
                };
                if !append_process_counter_row(
                    &mut output,
                    include_counters,
                    ProcessCounterRow {
                        pid,
                        name,
                        working_set,
                        cpu_ticks,
                        thread_count,
                        memory_read,
                        cpu_read,
                        creation_time,
                    },
                    &mut history,
                    adaptive,
                    load_summary.as_deref_mut(),
                ) {
                    let _ = CloseHandle(snapshot);
                    return -1;
                }
            } else if include_counters == 5 {
                let _ = writeln!(
                    output,
                    "{}\t{}\t{}\t{}\t{}\t{}",
                    name, pid, private_bytes, cpu_ticks, working_set, 3u32
                );
            } else {
                let _ = writeln!(output, "{}\t{}\t{}\t{}", name, pid, working_set, cpu_ticks);
            }
        }
        has_entry = Process32NextW(snapshot, &mut entry).is_ok();
    }
    if include_counters == 4 {
        for entry in top_entries {
            let name = String::from_utf16_lossy(
                &top_names[entry.name_start..entry.name_start + entry.name_length],
            );
            let _ = writeln!(output, "{}\t{}\t{}\t0", name, entry.pid, entry.working_set);
        }
    }
    let _ = CloseHandle(snapshot);
    finish_process_snapshot(
        buffer,
        capacity,
        include_counters,
        output,
        history,
        load_summary,
    )
}

/// Trims working sets in one native process-table pass, excluding newline-delimited UTF-8 names.
/// Returns 1 when the snapshot was processed (individual inaccessible processes are skipped), else 0.
/// # Safety
/// `protected_names` must point to `name_length` readable bytes.
/// Returns matching process identities as UTF-8 `name\tpid\n` records.
/// A null buffer/zero capacity returns the required size as a negative value.
/// # Safety
/// `names` must point to `name_length` readable UTF-8 bytes; output buffer must be writable.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_named_process_ids_utf8(
    buffer: *mut u8,
    capacity: usize,
    names: *const u8,
    name_length: usize,
) -> isize {
    use std::fmt::Write;
    if (buffer.is_null() && capacity != 0)
        || names.is_null()
        || name_length == 0
        || name_length > 1024 * 1024
    {
        return -1;
    }
    let Ok(names) = std::str::from_utf8(std::slice::from_raw_parts(names, name_length)) else {
        return -1;
    };
    let wanted: std::collections::HashSet<String> = names
        .split('\n')
        .filter(|name| !name.is_empty())
        .map(str::to_lowercase)
        .collect();
    if wanted.is_empty() {
        return -1;
    }
    let mut output = String::new();
    let mut probe = String::with_capacity(48);
    let Some(()) = visit_system_process_information(|entry| {
        let pid = entry.UniqueProcessId.0 as usize;
        if pid == 0 || pid > u32::MAX as usize {
            return;
        }
        let name_length = (entry.ImageName.Length / 2) as usize;
        if name_length == 0 {
            return;
        }
        // SAFETY: the query helper validated the UTF-16 buffer for this entry.
        let units = unsafe { std::slice::from_raw_parts(entry.ImageName.Buffer.0, name_length) };
        let full_name = String::from_utf16_lossy(units);
        let name = full_name
            .rsplit_once('.')
            .map(|(stem, _)| stem)
            .filter(|stem| !stem.is_empty())
            .unwrap_or(&full_name);
        probe.clear();
        probe.extend(name.chars().flat_map(char::to_lowercase));
        if wanted.contains(probe.as_str()) {
            let _ = writeln!(output, "{}\t{}", clean_field(name.to_string()), pid as u32);
        }
    }) else {
        return -1;
    };
    if output.is_empty() {
        output.push('\n');
    }
    let bytes = output.as_bytes();
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() {
        return if capacity == 0 {
            -(bytes.len() as isize)
        } else {
            -1
        };
    }
    if capacity < bytes.len() {
        return -(bytes.len() as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    bytes.len() as isize
}

/// Aggregates one process snapshot for a newline-separated, case-insensitive
/// set of executable names. Each output record is
/// `PROCESS_NAME\tCOUNT\tWORKING_SET_BYTES\tCPU_100NS_TICKS`.
/// The process table is sampled once in NativeCore; callers do not need to
/// materialize or open managed process wrappers for the requested names.
///
/// # Safety
/// `names` must point to `name_capacity` readable UTF-8 bytes, and `buffer`
/// must be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_named_process_aggregate_utf8(
    buffer: *mut u8,
    capacity: usize,
    names: *const u8,
    name_capacity: usize,
    include_counters: i32,
) -> isize {
    use std::collections::{HashMap, HashSet};
    use std::fmt::Write;
    use std::str;

    if names.is_null() || name_capacity == 0 || name_capacity > 1024 * 1024 {
        return -1;
    }
    let Ok(name_bytes) = str::from_utf8(std::slice::from_raw_parts(names, name_capacity)) else {
        return -1;
    };
    let wanted: HashSet<String> = name_bytes
        .split('\n')
        .map(str::trim)
        .filter(|name| !name.is_empty() && !name.contains(['\r', '\t']))
        .map(str::to_ascii_lowercase)
        .collect();
    if wanted.is_empty() {
        return 0;
    }

    let mut aggregates: HashMap<String, (u64, u64, u64)> = HashMap::new();
    if include_counters != 0 {
        // Mode 6 is mode 3 without the system-wide thread enumeration. The
        // aggregate reports presence, working set and CPU time only, so the thread
        // column it would have produced was parsed away by every consumer.
        let Some(snapshot) = render_process_snapshot(6) else {
            return -1;
        };
        let Ok(text) = str::from_utf8(&snapshot) else {
            return -1;
        };
        for line in text.lines() {
            let mut fields = line.split('\t');
            let Some(name) = fields.next() else { continue };
            let Some(_pid) = fields.next() else { continue };
            let Some(working_set) = fields.next().and_then(|value| value.parse::<u64>().ok())
            else {
                continue;
            };
            let Some(cpu_ticks) = fields.next().and_then(|value| value.parse::<u64>().ok()) else {
                continue;
            };
            let key = name.to_ascii_lowercase();
            if !wanted.contains(&key) {
                continue;
            }
            let entry = aggregates.entry(key).or_insert((0, 0, 0));
            entry.0 = entry.0.saturating_add(1);
            entry.1 = entry.1.saturating_add(working_set);
            entry.2 = entry.2.saturating_add(cpu_ticks);
        }
    } else {
        let Some(()) = visit_system_process_information(|entry| {
            let pid = entry.UniqueProcessId.0 as usize;
            if pid == 0 || pid > u32::MAX as usize {
                return;
            }
            let name_length = (entry.ImageName.Length / 2) as usize;
            if name_length == 0 {
                return;
            }
            // SAFETY: the query helper validated the UTF-16 buffer for this entry.
            let units =
                unsafe { std::slice::from_raw_parts(entry.ImageName.Buffer.0, name_length) };
            let name = clean_field(String::from_utf16_lossy(process_image_stem(units)));
            let key = name.to_ascii_lowercase();
            if wanted.contains(&key) {
                let entry = aggregates.entry(key).or_insert((0, 0, 0));
                entry.0 = entry.0.saturating_add(1);
            }
        }) else {
            return -1;
        };
    }

    let mut output = String::new();
    for (name, (count, working_set, cpu_ticks)) in aggregates {
        let _ = writeln!(output, "{name}\t{count}\t{working_set}\t{cpu_ticks}");
    }
    let bytes = output.as_bytes();
    if buffer.is_null() {
        return -(bytes.len() as isize);
    }
    if capacity < bytes.len() {
        return -(bytes.len() as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    bytes.len() as isize
}

/// Renders the process table straight into a buffer and remembers the last
/// accepted length. A size query is not a cheap metadata call here: rendering
/// the table is what discovers its length, so the null-buffer pass enumerates
/// every process, thread and working set only to throw the rows away.
fn render_process_snapshot(mode: i32) -> Option<Vec<u8>> {
    const MAX_SNAPSHOT_BYTES: usize = 16 * 1024 * 1024;
    static LAST_SNAPSHOT_BYTES: std::sync::atomic::AtomicUsize =
        std::sync::atomic::AtomicUsize::new(0);
    let mut snapshot_size = LAST_SNAPSHOT_BYTES
        .load(std::sync::atomic::Ordering::Relaxed)
        .clamp(256 * 1024, MAX_SNAPSHOT_BYTES);
    // Processes appear and vanish faster than one enumeration takes, so the
    // guess is routinely smaller than the list the fill pass renders. Retrying
    // at the size the fill pass demanded keeps a busy machine from turning a
    // perfectly readable process list into no verdict.
    for _ in 0..4 {
        let mut candidate = vec![0u8; snapshot_size];
        let written = unsafe {
            spanky_get_process_snapshot_utf8(candidate.as_mut_ptr(), candidate.len(), mode)
        };
        // A zero-length table is no verdict, same as the old size query.
        if written > 0 && written as usize <= candidate.len() {
            candidate.truncate(written as usize);
            LAST_SNAPSHOT_BYTES.store(
                written as usize + 4096,
                std::sync::atomic::Ordering::Relaxed,
            );
            return Some(candidate);
        }
        let Some(needed) = (written < 0 && written != isize::MIN).then_some(written.unsigned_abs())
        else {
            break;
        };
        if needed > MAX_SNAPSHOT_BYTES {
            break;
        }
        snapshot_size = needed;
    }
    None
}

#[derive(Clone, Copy)]
struct SystemProcessCounters {
    working_set: u64,
}

struct SystemProcessSnapshotRow {
    pid: u32,
    name_start: usize,
    name_len: usize,
    working_set: u64,
    thread_count: u32,
    cpu_ticks: u64,
    creation_time: u64,
}

struct SystemProcessSnapshot {
    rows: Vec<SystemProcessSnapshotRow>,
    names: String,
}

fn push_utf16_lossy(dst: &mut String, units: &[u16]) {
    if units.iter().all(|&u| u < 0x80) {
        dst.reserve(units.len());
        for &u in units {
            dst.push(u as u8 as char);
        }
        return;
    }
    for decoded in char::decode_utf16(units.iter().copied()) {
        dst.push(decoded.unwrap_or(char::REPLACEMENT_CHARACTER));
    }
}

// Reserved1 carries CreateTime/UserTime/KernelTime; the layout is validated at runtime.
fn system_process_timing(entry: &SYSTEM_PROCESS_INFORMATION) -> Option<(u64, u64, u64)> {
    let read = |start: usize| {
        let bytes = entry
            .Reserved1
            .get(start..start.checked_add(8)?)?
            .try_into()
            .ok()?;
        Some(i64::from_le_bytes(bytes))
    };
    let creation = read(24)?;
    let user = read(32)?;
    let kernel = read(40)?;
    if creation <= 0 || user < 0 || kernel < 0 {
        return None;
    }
    Some((creation as u64, user as u64, kernel as u64))
}

fn system_process_timing_is_current(snapshot: Option<(u64, u64, u64)>) -> bool {
    use windows::Win32::Foundation::FILETIME;
    use windows::Win32::System::Threading::{GetCurrentProcess, GetProcessTimes};

    let Some((snapshot_creation, snapshot_user, snapshot_kernel)) = snapshot else {
        return false;
    };
    let (mut creation, mut exit, mut kernel, mut user) = (
        FILETIME::default(),
        FILETIME::default(),
        FILETIME::default(),
        FILETIME::default(),
    );
    if unsafe {
        GetProcessTimes(
            GetCurrentProcess(),
            &mut creation,
            &mut exit,
            &mut kernel,
            &mut user,
        )
    }
    .is_err()
    {
        return false;
    }
    let ticks =
        |time: FILETIME| (u64::from(time.dwHighDateTime) << 32) | u64::from(time.dwLowDateTime);
    ticks(creation) == snapshot_creation
        && ticks(user) >= snapshot_user
        && ticks(kernel) >= snapshot_kernel
}

// Presence-only queries avoid rendering the full Toolhelp table to TSV.
fn visit_system_process_information<F>(mut visit: F) -> Option<()>
where
    F: FnMut(&SYSTEM_PROCESS_INFORMATION),
{
    use windows::Wdk::System::SystemInformation::{
        NtQuerySystemInformation, SystemProcessInformation,
    };
    use windows::Win32::Foundation::NTSTATUS;

    static BUFFER_BYTES: std::sync::atomic::AtomicUsize =
        std::sync::atomic::AtomicUsize::new(256 * 1024);
    let mut bytes = BUFFER_BYTES
        .load(std::sync::atomic::Ordering::Relaxed)
        .clamp(64 * 1024, 64 * 1024 * 1024);
    loop {
        if bytes > 64 * 1024 * 1024 {
            return None;
        }
        let mut buffer = vec![
            std::mem::MaybeUninit::<u64>::uninit();
            bytes.div_ceil(std::mem::size_of::<u64>())
        ];
        let mut returned = 0u32;
        // SAFETY: NtQuerySystemInformation initializes the returned prefix; only that prefix is read below.
        let status = unsafe {
            NtQuerySystemInformation(
                SystemProcessInformation,
                buffer.as_mut_ptr().cast(),
                (buffer.len() * std::mem::size_of::<u64>()) as u32,
                &mut returned,
            )
        };
        if status == NTSTATUS(0xC0000004u32 as i32) {
            let required = (returned as usize).max(bytes.saturating_mul(2));
            BUFFER_BYTES.fetch_max(required, std::sync::atomic::Ordering::Relaxed);
            bytes = required;
            continue;
        }
        if status.0 < 0 || returned as usize > buffer.len() * 8 {
            return None;
        }

        let base = buffer.as_ptr().cast::<u8>();
        let length = returned as usize;
        let mut offset = 0usize;
        loop {
            let remaining = length.checked_sub(offset)?;
            if remaining < std::mem::size_of::<SYSTEM_PROCESS_INFORMATION>() {
                return None;
            }
            let entry = unsafe { &*base.add(offset).cast::<SYSTEM_PROCESS_INFORMATION>() };
            let name_in_buffer = if entry.ImageName.Length == 0 {
                true
            } else if entry.ImageName.Buffer.is_null() {
                false
            } else {
                let start = entry.ImageName.Buffer.0 as usize;
                let end = start.checked_add(entry.ImageName.Length as usize)?;
                let buffer_end = (base as usize).checked_add(length)?;
                entry.ImageName.Buffer.0.is_aligned() && start >= base as usize && end <= buffer_end
            };
            if entry.ImageName.Length % 2 != 0 || !name_in_buffer {
                return None;
            }
            visit(entry);
            let next = entry.NextEntryOffset as usize;
            if next == 0 {
                return Some(());
            }
            if next < std::mem::size_of::<SYSTEM_PROCESS_INFORMATION>()
                || next > remaining
                || !next.is_multiple_of(8)
            {
                return None;
            }
            offset = offset.checked_add(next)?;
        }
    }
}

fn query_system_process_snapshot() -> Option<SystemProcessSnapshot> {
    let mut rows = Vec::with_capacity(256);
    let mut names = String::with_capacity(6144);
    let current_pid = std::process::id();
    let mut current_timing = None;
    let mut valid = true;
    visit_system_process_information(|entry| {
        if !valid {
            return;
        }
        let pid = entry.UniqueProcessId.0 as usize;
        if pid == 0 {
            return;
        }
        if pid > u32::MAX as usize {
            valid = false;
            return;
        }
        let Some(timing) = system_process_timing(entry) else {
            valid = false;
            return;
        };
        let pid = pid as u32;
        if pid == current_pid {
            current_timing = Some(timing);
        }
        let name_length = (entry.ImageName.Length / 2) as usize;
        if name_length == 0 {
            valid = false;
            return;
        }
        // SAFETY: the query helper validated the UTF-16 buffer for this entry.
        let units = unsafe { std::slice::from_raw_parts(entry.ImageName.Buffer.0, name_length) };
        let stem = process_image_stem(units);
        let name_start = names.len();
        push_utf16_lossy(&mut names, stem);
        let name_len = names.len() - name_start;
        if name_len == 0 {
            valid = false;
            return;
        }
        let (creation, user, kernel) = timing;
        rows.push(SystemProcessSnapshotRow {
            pid,
            name_start,
            name_len,
            working_set: entry.WorkingSetSize as u64,
            thread_count: entry.NumberOfThreads,
            cpu_ticks: user.saturating_add(kernel),
            creation_time: creation,
        });
    })?;
    if !valid || !system_process_timing_is_current(current_timing) {
        return None;
    }
    Some(SystemProcessSnapshot { rows, names })
}

// SystemProcessInformation exposes resident working-set and thread counters in
// one read-only kernel snapshot, avoiding per-process access restrictions.
fn query_system_process_counters() -> Option<std::collections::HashMap<u32, SystemProcessCounters>>
{
    let mut result = std::collections::HashMap::with_capacity(256);
    visit_system_process_information(|entry| {
        let pid = entry.UniqueProcessId.0 as usize;
        if pid > 0 && pid <= u32::MAX as usize {
            result.insert(
                pid as u32,
                SystemProcessCounters {
                    working_set: entry.WorkingSetSize as u64,
                },
            );
        }
    })?;
    Some(result)
}

/// Reads local printer queues and their current job counts without changing
/// spooler state. Returns 1 only when both output values are valid.
///
/// # Safety
/// `local_queues` and `pending_jobs` must point to writable, aligned `i32`
/// storage for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_try_read_local_printer_usage(
    local_queues: *mut i32,
    pending_jobs: *mut i32,
) -> i32 {
    if local_queues.is_null() || pending_jobs.is_null() {
        return 0;
    }
    const MAX_BYTES: u32 = 4 * 1024 * 1024;
    // EnumPrintersW reports the sizing request as ERROR_INSUFFICIENT_BUFFER,
    // and the binding hands it back in the 0x8007xxxx form.
    const ERROR_INSUFFICIENT_BUFFER: u32 = 122;
    let mut needed = 0u32;
    let mut returned = 0u32;
    let first = EnumPrintersW(
        PRINTER_ENUM_LOCAL,
        PCWSTR::null(),
        2,
        None,
        &mut needed,
        &mut returned,
    );
    if first.is_ok() && needed == 0 {
        *local_queues = 0;
        *pending_jobs = 0;
        return 1;
    }
    if first.is_ok()
        || first
            .as_ref()
            .err()
            .is_none_or(|error| event_log::win32_code(error) != ERROR_INSUFFICIENT_BUFFER)
        || needed == 0
        || needed > MAX_BYTES
    {
        return 0;
    }
    let stride = std::mem::size_of::<PRINTER_INFO_2W>();
    let capacity = (needed as usize).div_ceil(stride);
    let mut records = vec![PRINTER_INFO_2W::default(); capacity];
    let bytes =
        std::slice::from_raw_parts_mut(records.as_mut_ptr().cast::<u8>(), records.len() * stride);
    needed = 0;
    returned = 0;
    if EnumPrintersW(
        PRINTER_ENUM_LOCAL,
        PCWSTR::null(),
        2,
        Some(bytes),
        &mut needed,
        &mut returned,
    )
    .is_err()
        || returned as usize > records.len()
        || returned > i32::MAX as u32
    {
        return 0;
    }
    let mut jobs = 0i64;
    for record in &records[..returned as usize] {
        jobs = jobs.saturating_add(record.cJobs as i64);
        if jobs > i32::MAX as i64 {
            return 0;
        }
    }
    *local_queues = returned as i32;
    *pending_jobs = jobs as i32;
    1
}

/// Writes a NUL-terminated UTF-8 device list.
///
/// # Safety
/// When `buffer` is non-null and `capacity` is nonzero, it must point to
/// at least `capacity` writable bytes. The memory must remain valid for the
/// duration of the call. Null or zero capacity is treated as a size query.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_present_devices_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(text) = enumerate_devices(PresentDeviceFilter::All) else {
        return -1;
    };
    let bytes = text.as_bytes();
    let required = bytes.len() + 1;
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

/// Writes a conservative USB/HID candidate superset as NUL-terminated UTF-8.
/// The managed caller still applies the complete OrdinalIgnoreCase rule.
///
/// # Safety
/// When `buffer` is non-null and `capacity` is nonzero, it must point to
/// at least `capacity` writable bytes. The memory must remain valid for the
/// duration of the call. Null or zero capacity is treated as a size query.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_usb_hid_device_candidates_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(text) = enumerate_devices(PresentDeviceFilter::UsbHidCandidates) else {
        return -1;
    };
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

/// Writes the number of USB/HID instances carrying power settings and the
/// number with at least one enabled setting. Returns `1` for a complete
/// snapshot, `0` for no verdict, and leaves outputs untouched on failure.
///
/// # Safety
/// Both pointers must be aligned and writable for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_usb_hid_power_counts(
    total: *mut u32,
    enabled: *mut u32,
) -> i32 {
    if total.is_null() || enabled.is_null() || !total.is_aligned() || !enabled.is_aligned() {
        return 0;
    }
    let Some((total_value, enabled_value)) = usb_power::counts() else {
        return 0;
    };
    *total = total_value;
    *enabled = enabled_value;
    1
}

/// Writes disconnected USB/HID instance IDs as UTF-8, one per line.
///
/// # Safety
/// When `buffer` is non-null and `capacity` is nonzero, it must point to at
/// least `capacity` writable bytes for the duration of this call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_disconnected_usb_hid_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(text) = enumerate_disconnected_usb_hid() else {
        return -1;
    };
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

/// Writes registered event-log channel paths as UTF-8, one path per line, in
/// the order `wevtutil.exe el` prints them.
///
/// A negative return value reports the required capacity; `-1` means no
/// verdict, so a caller must keep the result unknown rather than empty.
///
/// # Safety
/// When `buffer` is non-null and `capacity` is nonzero, it must point to at
/// least `capacity` writable bytes for the duration of this call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_event_log_channels_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(text) = event_log::enumerate_channel_paths() else {
        return -1;
    };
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

#[doc = "# Safety\n`buffer` must be null when `capacity` is zero, or writable for `capacity` bytes."]
#[no_mangle]
pub unsafe extern "C" fn spanky_get_windows_update_errors_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let result = std::panic::catch_unwind(|| unsafe {
        event_log::read_windows_update_errors()
            .map(|(count, message)| format!("{count}\n{message}"))
    });
    match result {
        Ok(Some(text)) => unsafe { write_text(&text, buffer, capacity) },
        _ => -1,
    }
}

/// Clears one event-log channel, which is the whole of what
/// `wevtutil.exe cl <channel>` does with no `/bu:` backup file.
///
/// Returns `0` when the log service cleared the channel, any other Win32 code
/// when it refused, and `-1` when the name cannot be a channel path, so the
/// caller keeps its own verdict instead of counting a refusal as cleared.
///
/// # Safety
/// `channel` must be a UTF-16 string of at most 32767 units or null.
#[no_mangle]
pub unsafe extern "C" fn spanky_clear_event_log(channel: *const u16) -> i32 {
    let Some(name) = read_bounded_utf16(channel, 32_767) else {
        return event_log::NO_VERDICT;
    };
    event_log::clear_channel(&name)
}

/// Writes disconnected PnP instance paths as UTF-8, one path per line. An empty
/// or null `class` walks every SetupAPI class; otherwise the class name (such
/// as `USB`) selects the devices, which is what `pnputil /enum-devices
/// /disconnected [/class X]` reports.
///
/// A negative return value reports the required capacity; `-1` means no
/// verdict, so a caller must keep the result unknown rather than empty.
///
/// # Safety
/// `class` must be null or a NUL-terminated UTF-16 string of at most 63 units.
/// When `buffer` is non-null and `capacity` is nonzero, it must point to at
/// least `capacity` writable bytes for the duration of this call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_disconnected_devices_utf8(
    class: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    // A marshalled null arrives as an empty string, so an empty class means the
    // unfiltered walk instead of a rejected argument.
    let class = if class.is_null() {
        String::new()
    } else {
        let mut length = 0usize;
        while length <= 63 && *class.add(length) != 0 {
            length += 1;
        }
        if length > 63 {
            return -1;
        }
        String::from_utf16_lossy(std::slice::from_raw_parts(class, length))
    };
    let Some(text) = disconnected_devices(if class.is_empty() {
        None
    } else {
        Some(class.as_str())
    }) else {
        return -1;
    };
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

#[no_mangle]
/// Writes the present read-only driver inventory as UTF-8 tab-delimited rows.
/// A negative return value reports the required capacity.
///
/// `cancel` is an optional pointer to an `i32` flag, checked once per device. A
/// walk stopped by it answers `-1` — no verdict — because a prefix of the device
/// list must never be published as the complete inventory.
///
/// # Safety
/// `buffer` must be null for a size query or point to `capacity` writable bytes,
/// and `cancel` must be null or point to a readable `i32` for the call duration.
pub unsafe extern "C" fn spanky_get_driver_inventory_utf8(
    cancel: *const i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(text) = enumerate_driver_inventory(cancel) else {
        return -1;
    };
    let bytes = text.as_bytes();
    let required = bytes.len().saturating_add(1);
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() {
        return -(required as isize);
    }
    if capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

#[no_mangle]
/// Writes the same read-only driver inventory rows as
/// `spanky_get_driver_inventory_utf8`, limited to one SetupAPI device class
/// (`Display`, `DiskDrive`, …). An empty or null class enumerates every present
/// device. `-1` means no verdict: a class too long to be a class name, an
/// unknown class, or a failed enumeration. A negative size answer reports the
/// exact capacity required.
///
/// # Safety
/// `class` must be null or a UTF-16 string of at most 63 units. `buffer` must be
/// null for a size query or point to `capacity` writable bytes.
pub unsafe extern "C" fn spanky_get_device_inventory_utf8(
    class: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    // A marshalled null arrives as an empty string, so an empty class means the
    // unfiltered walk instead of being rejected as a malformed argument.
    let class = if class.is_null() {
        String::new()
    } else {
        let mut length = 0usize;
        while length <= 63 && *class.add(length) != 0 {
            length += 1;
        }
        if length > 63 {
            return -1;
        }
        String::from_utf16_lossy(std::slice::from_raw_parts(class, length))
    };
    let text = match driver_inventory(
        if class.is_empty() {
            None
        } else {
            Some(class.as_str())
        },
        std::ptr::null(),
    ) {
        Some(text) => text,
        None => return -1,
    };
    let bytes = text.as_bytes();
    let required = bytes.len().saturating_add(1);
    if bytes.len() > isize::MAX as usize {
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

#[no_mangle]
/// Groups an installed package by its package name, answering the ordinal of
/// the managed `DebloatCategory`: 0 Microsoft extras, 1 media, 2 gaming,
/// 3 communication, 4 tools, 5 third party.
///
/// `-1` means no verdict - a null, empty or over-long name - and the caller
/// keeps its own reading, which answers the same way for those names. `System`
/// is never answered here: that label is the protection verdict, and protection
/// is not a property of a name.
///
/// # Safety
/// `name` must be null or point to readable NUL-terminated UTF-16.
pub unsafe extern "C" fn spanky_classify_installed_app(name: *const u16) -> i32 {
    match read_bounded_utf16(name, 32_767) {
        Some(text) => grouping::package_category(&text),
        None => -1,
    }
}

/// Field bits accepted by `spanky_read_service_registry_utf8`.
const SERVICE_FIELD_IMAGE_PATH: u32 = 0x1;
const SERVICE_FIELD_TYPE: u32 = 0x2;
const SERVICE_FIELD_START: u32 = 0x4;
const SERVICE_FIELD_ENUM_COUNT: u32 = 0x8;
const SERVICE_FIELD_SERVICE_DLL: u32 = 0x10;
const SERVICE_FIELDS_ALLOWED: u32 = SERVICE_FIELD_IMAGE_PATH
    | SERVICE_FIELD_TYPE
    | SERVICE_FIELD_START
    | SERVICE_FIELD_ENUM_COUNT
    | SERVICE_FIELD_SERVICE_DLL;

/// Reads one string value, keeping "absent" and "present but empty" apart. The
/// driver-inventory helper collapses both to an empty string, which is fine for
/// a display column and wrong for a safety policy that treats a missing
/// `ImagePath` differently from a blank one.
unsafe fn reg_value_string(key: HKEY, name: PCWSTR, scratch: &mut Vec<u8>) -> Option<String> {
    if scratch.is_empty() {
        scratch.resize(1024, 0);
    }
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = scratch.len() as u32;
    let mut read = RegQueryValueExW(
        key,
        name,
        None,
        Some(&mut kind),
        Some(scratch.as_mut_ptr()),
        Some(&mut bytes),
    );
    if read != ERROR_SUCCESS {
        let mut needed = 0u32;
        if RegQueryValueExW(key, name, None, Some(&mut kind), None, Some(&mut needed))
            != ERROR_SUCCESS
            || needed > 64 * 1024
            || !needed.is_multiple_of(2)
        {
            return None;
        }
        scratch.resize(needed.max(2) as usize, 0);
        bytes = needed;
        read = RegQueryValueExW(
            key,
            name,
            None,
            Some(&mut kind),
            Some(scratch.as_mut_ptr()),
            Some(&mut bytes),
        );
        if read != ERROR_SUCCESS {
            return None;
        }
    }
    if kind != REG_SZ && kind != REG_EXPAND_SZ {
        return None;
    }
    let taken = (bytes as usize).min(scratch.len());
    if !taken.is_multiple_of(2) {
        return None;
    }
    // A zero-length REG_SZ is a present-but-empty value, not a missing one.
    if taken == 0 {
        return Some(String::new());
    }
    let units: Vec<u16> = scratch[..taken]
        .as_chunks::<2>()
        .0
        .iter()
        .map(|&pair| u16::from_le_bytes(pair))
        .take_while(|&unit| unit != 0)
        .collect();
    Some(clean_field(String::from_utf16_lossy(&units)))
}

unsafe fn reg_value_dword(key: HKEY, name: PCWSTR) -> Option<u32> {
    let mut kind = REG_VALUE_TYPE::default();
    let mut value = 0u32;
    let mut size = std::mem::size_of::<u32>() as u32;
    if RegQueryValueExW(
        key,
        name,
        None,
        Some(&mut kind),
        Some((&mut value as *mut u32).cast()),
        Some(&mut size),
    ) != ERROR_SUCCESS
        || kind != REG_DWORD
        || size != std::mem::size_of::<u32>() as u32
    {
        return None;
    }
    Some(value)
}

/// Encodes a string cell so absent, empty and a literal leading sigil stay
/// distinguishable on the wire: `-` absent, `~` present but empty, `^` escapes a
/// value that itself begins with a sigil.
fn service_string_cell(value: Option<String>) -> String {
    match value {
        None => "-".to_string(),
        Some(text) if text.is_empty() => "~".to_string(),
        Some(text) if text.starts_with(['-', '~', '^']) => format!("^{text}"),
        Some(text) => text,
    }
}

fn service_dword_cell(value: Option<u32>) -> String {
    match value {
        None => "-".to_string(),
        Some(number) => number.to_string(),
    }
}

/// Reads the requested configuration values of one service key as a single
/// six-column UTF-8 row: the echoed name, `ImagePath`, `Type`, `Start`,
/// `Enum\Count` and `Parameters\ServiceDll`. Only the fields named by `fields`
/// are queried, so a caller that wants `Start` pays one key open and one value
/// read instead of a managed `RegistryKey` chain. `-1` means no verdict and the
/// caller must fall back to managed reading.
///
/// # Safety
/// `service` must be null or a UTF-16 string of at most 255 units. `buffer` must
/// be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_service_registry_utf8(
    service: *const u16,
    fields: u32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use std::fmt::Write;
    use windows::Win32::System::Registry::{RegOpenKeyExW, HKEY_LOCAL_MACHINE};

    if service.is_null() || fields == 0 || fields & !SERVICE_FIELDS_ALLOWED != 0 {
        return -1;
    }
    // The name is concatenated into a registry path, so the separator and the
    // wildcard characters are refused before the open. A space is a legal part
    // of many real service key names, so only control characters are rejected.
    let mut units: Vec<u16> = Vec::with_capacity(64);
    let mut index = 0usize;
    loop {
        let unit = *service.add(index);
        if unit == 0 {
            break;
        }
        if index >= 255
            || unit < 0x20
            || unit == 0x7f
            || matches!(
                unit,
                0x5C | 0x2F | 0x3A | 0x2A | 0x3F | 0x22 | 0x3C | 0x3E | 0x7C
            )
        {
            return -1;
        }
        units.push(unit);
        index += 1;
    }
    if units.is_empty() || units.iter().all(|x| *x == 0x2E) || *units.last().unwrap() == 0x20 {
        return -1;
    }
    let name = String::from_utf16_lossy(&units);
    let mut path = "SYSTEM\\CurrentControlSet\\Services\\".to_string();
    path.push_str(&name);
    let wide_path: Vec<u16> = path.encode_utf16().chain(std::iter::once(0)).collect();

    let mut key = HKEY::default();
    if RegOpenKeyExW(
        HKEY_LOCAL_MACHINE,
        PCWSTR(wide_path.as_ptr()),
        Some(0),
        KEY_READ,
        &mut key,
    )
    .is_err()
    {
        return -1;
    }

    let mut scratch = Vec::new();
    let mut image = None;
    let mut kind = None;
    let mut start = None;
    let mut enum_count = None;
    let mut dll = None;
    if fields & SERVICE_FIELD_IMAGE_PATH != 0 {
        image = reg_value_string(
            key,
            PCWSTR(windows::core::w!("ImagePath").as_ptr()),
            &mut scratch,
        );
    }
    if fields & SERVICE_FIELD_TYPE != 0 {
        kind = reg_value_dword(key, PCWSTR(windows::core::w!("Type").as_ptr()));
    }
    if fields & SERVICE_FIELD_START != 0 {
        start = reg_value_dword(key, PCWSTR(windows::core::w!("Start").as_ptr()));
    }
    if fields & SERVICE_FIELD_ENUM_COUNT != 0 {
        let wide_child: Vec<u16> = "Enum".encode_utf16().chain(std::iter::once(0)).collect();
        let mut sub = HKEY::default();
        if RegOpenKeyExW(
            key,
            PCWSTR(wide_child.as_ptr()),
            Some(0),
            KEY_READ,
            &mut sub,
        )
        .is_ok()
        {
            enum_count = reg_value_dword(sub, PCWSTR(windows::core::w!("Count").as_ptr()));
            let _ = RegCloseKey(sub);
        }
    }
    if fields & SERVICE_FIELD_SERVICE_DLL != 0 {
        let wide_child: Vec<u16> = "Parameters"
            .encode_utf16()
            .chain(std::iter::once(0))
            .collect();
        let mut sub = HKEY::default();
        if RegOpenKeyExW(
            key,
            PCWSTR(wide_child.as_ptr()),
            Some(0),
            KEY_READ,
            &mut sub,
        )
        .is_ok()
        {
            dll = reg_value_string(
                sub,
                PCWSTR(windows::core::w!("ServiceDll").as_ptr()),
                &mut scratch,
            );
            let _ = RegCloseKey(sub);
        }
    }
    let _ = RegCloseKey(key);

    let mut output = String::with_capacity(256);
    let _ = writeln!(
        output,
        "{name}\t{}\t{}\t{}\t{}\t{}",
        service_string_cell(image),
        service_dword_cell(kind),
        service_dword_cell(start),
        service_dword_cell(enum_count),
        service_string_cell(dll)
    );
    let bytes = output.as_bytes();
    let required = bytes.len().saturating_add(1);
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Returns service rows; null/zero capacity sizes and `-1` means inconclusive.
///
/// # Safety
/// A non-null, nonzero-capacity buffer must be writable for its stated length.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_service_catalog_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let text = match std::panic::catch_unwind(service_catalog::read_catalog) {
        Ok(Some(text)) => text,
        _ => return -1,
    };
    let bytes = text.as_bytes();
    let Some(required) = bytes.len().checked_add(1) else {
        return -1;
    };
    if required > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity == 0 {
        return required as isize;
    }
    if capacity < required {
        return -(required as isize);
    }
    // SAFETY: the caller guarantees `capacity` writable bytes at `buffer`, and
    // the branch above proves that `required`, including the terminator, fits.
    unsafe {
        std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
        *buffer.add(bytes.len()) = 0;
    }
    bytes.len() as isize
}

/// Returns raw `name\timagePath\n` rows for services whose registry `Start` is 2.
///
/// `-1` means no complete verdict; another negative value is the exact required
/// buffer size including its terminator. Image paths stay unexpanded so the
/// managed caller can apply the same filters and expansion as before.
///
/// # Safety
/// `buffer` must be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_auto_service_rows_utf8(
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    std::panic::catch_unwind(|| {
        // SAFETY: the caller satisfies the pointer and buffer contract above.
        let Some(text) = service_catalog::read_auto_services() else {
            return -1;
        };
        unsafe { write_text(&text, buffer, capacity) }
    })
    .unwrap_or(-1)
}

/// Writes a UTF-8 PnP coverage list: instance-id, present flag and problem
/// code per line. A negative return value reports the required capacity.
///
/// # Safety
/// When `buffer` is non-null and `capacity` is nonzero, it must point to at
/// least `capacity` writable bytes for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_pnp_coverage_utf8(buffer: *mut u8, capacity: usize) -> isize {
    let text = enumerate_pnp_coverage();
    let bytes = text.as_bytes();
    let required = bytes.len() + 1;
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

/// Changes only an explicitly allowlisted Intel USB Bluetooth device node.
/// `enable` is 0 to disable and 1 to enable; all other values are rejected.
/// Returns 1 on success and otherwise the Configuration Manager status code.
///
/// # Safety
/// `instance_id` must be a readable, NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_set_intel_bluetooth_device_state(
    instance_id: *const u16,
    enable: u32,
) -> i32 {
    if instance_id.is_null() || enable > 1 {
        return -1;
    }
    let mut length = 0usize;
    while length < 256 && *instance_id.add(length) != 0 {
        length += 1;
    }
    if !(28..256).contains(&length) {
        return -1;
    }
    let id = String::from_utf16_lossy(std::slice::from_raw_parts(instance_id, length));
    if !is_allowed_intel_bluetooth_id(&id) {
        return -1;
    }

    let Ok(set) =
        SetupDiGetClassDevsW(None, PCWSTR::null(), None, DIGCF_PRESENT | DIGCF_ALLCLASSES)
    else {
        return -2;
    };
    let mut found = None;
    let mut index = 0u32;
    let mut buffer = vec![0u16; 1024];
    let mut scratch = Vec::new();
    loop {
        let mut data = SP_DEVINFO_DATA {
            cbSize: std::mem::size_of::<SP_DEVINFO_DATA>() as u32,
            ..Default::default()
        };
        if SetupDiEnumDeviceInfo(set, index, &mut data).is_err() {
            break;
        }
        if SetupDiGetDeviceInstanceIdW(set, &data, Some(&mut buffer), None).is_ok() {
            let end = buffer
                .iter()
                .position(|ch| *ch == 0)
                .unwrap_or(buffer.len());
            let candidate = String::from_utf16_lossy(&buffer[..end]);
            if candidate.eq_ignore_ascii_case(&id)
                && property_into(set, &data, SPDRP_CLASS, &mut scratch)
                    .eq_ignore_ascii_case("Bluetooth")
                && property_into(set, &data, SPDRP_MFG, &mut scratch)
                    .to_ascii_lowercase()
                    .contains("intel")
            {
                if found.is_some() {
                    let _ = SetupDiDestroyDeviceInfoList(set);
                    return -3;
                }
                found = Some(data.DevInst);
            }
        }
        index += 1;
    }
    let _ = SetupDiDestroyDeviceInfoList(set);
    let Some(devinst) = found else {
        return -4;
    };
    let result = if enable == 1 {
        CM_Enable_DevNode(devinst, 0)
    } else {
        CM_Disable_DevNode(devinst, 0)
    };
    if result.0 == 0 {
        1
    } else {
        result.0 as i32
    }
}

/// Removes an explicitly identified disconnected USB/HID phantom devnode.
/// Returns 1 on success, 0 if the devnode is not a disconnected USB/HID node,
/// or the Configuration Manager status code on failure.
///
/// # Safety
/// `instance_id` must point to a readable NUL-terminated UTF-16 string of at
/// most 255 code units.
#[no_mangle]
pub unsafe extern "C" fn spanky_remove_disconnected_usb_hid_device(instance_id: *const u16) -> i32 {
    if instance_id.is_null() {
        return -1;
    }
    let mut length = 0usize;
    while length < 256 && *instance_id.add(length) != 0 {
        length += 1;
    }
    if !(5..256).contains(&length) {
        return -1;
    }
    let id = String::from_utf16_lossy(std::slice::from_raw_parts(instance_id, length));
    let upper = id.to_ascii_uppercase();
    if !(upper.starts_with("USB\\") || upper.starts_with("HID\\"))
        || id.chars().any(|ch| ch.is_control() || ch == '"')
    {
        return -1;
    }
    let Some(current_disconnected) = enumerate_disconnected_usb_hid() else {
        return -1;
    };
    if !current_disconnected
        .lines()
        .any(|candidate| candidate.eq_ignore_ascii_case(&id))
    {
        return 0;
    }
    let wide: Vec<u16> = id.encode_utf16().chain(std::iter::once(0)).collect();
    let mut devinst = 0u32;
    let located = CM_Locate_DevNodeW(
        &mut devinst,
        PCWSTR(wide.as_ptr()),
        CM_LOCATE_DEVNODE_PHANTOM,
    );
    if located.0 != 0 {
        return located.0 as i32;
    }
    let mut status = CM_DEVNODE_STATUS_FLAGS::default();
    let mut problem = CM_PROB::default();
    let status_result = CM_Get_DevNode_Status(&mut status, &mut problem, devinst, 0);
    if status_result.0 != 0 {
        return status_result.0 as i32;
    }
    if !status.contains(DN_DEVICE_DISCONNECTED) {
        return 0;
    }
    let removed = CM_Uninstall_DevNode(devinst, 0);
    if removed.0 == 0 {
        1
    } else {
        removed.0 as i32
    }
}

fn is_allowed_intel_bluetooth_id(id: &str) -> bool {
    const PREFIX: &str = "USB\\VID_8087&PID_";
    if id.len() >= 256
        || !id
            .get(..PREFIX.len())
            .is_some_and(|p| p.eq_ignore_ascii_case(PREFIX))
    {
        return false;
    }
    let Some(pid) = id.get(PREFIX.len()..PREFIX.len() + 4) else {
        return false;
    };
    id.as_bytes().get(PREFIX.len() + 4) == Some(&b'\\')
        && pid.bytes().all(|b| b.is_ascii_hexdigit())
        && !id.chars().any(char::is_control)
        && !id.contains('"')
}

/// Reads every value of one registry key as `name\tkind\tdata` rows.
///
/// `hive` selects `0` = HKLM, `1` = HKCU, `2` = HKU, `3` = HKCR; `view` selects
/// `0` = process default, `1` = 64-bit, `2` = 32-bit, which is how the managed
/// `RegistryHive`/`RegistryView` pairs are passed. `REG_EXPAND_SZ` data is
/// returned unexpanded, matching `RegistryValueOptions.DoNotExpandEnvironmentNames`
/// that every caller here uses.
///
/// `-1` means no verdict: a bad or empty path, an unopenable key, an enumeration
/// that stopped early or a limit that was hit. An existing key with no values
/// returns an empty row set, which is a real answer and not a fallback.
///
/// # Safety
/// `subkey` must be a valid NUL-terminated UTF-16 string. When `buffer` is
/// non-null and `capacity` is nonzero, it must point to at least `capacity`
/// writable bytes for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_registry_key_values_utf8(
    hive: i32,
    view: u32,
    subkey: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use windows::Win32::System::Registry::{
        HKEY_CLASSES_ROOT, HKEY_CURRENT_USER, HKEY_LOCAL_MACHINE, HKEY_USERS,
    };

    if subkey.is_null() {
        return -1;
    }
    // A registry path has no wildcard semantics, so only characters that would
    // break the row grammar or the API itself are refused. Control characters
    // are illegal in key names; a value name is escaped separately.
    let mut units: Vec<u16> = Vec::with_capacity(128);
    let mut index = 0usize;
    loop {
        let unit = *subkey.add(index);
        if unit == 0 {
            break;
        }
        if index >= 32_767 || unit < 0x20 || unit == 0x7f {
            return -1;
        }
        units.push(unit);
        index += 1;
    }
    if units.is_empty() || units.iter().all(|unit| *unit == 0x2E) {
        return -1;
    }
    let base = match hive {
        0 => HKEY_LOCAL_MACHINE,
        1 => HKEY_CURRENT_USER,
        2 => HKEY_USERS,
        3 => HKEY_CLASSES_ROOT,
        _ => return -1,
    };
    let Some(rows) = reg_values::read_key_rows(base, view, &String::from_utf16_lossy(&units))
    else {
        return -1;
    };
    let bytes = rows.as_bytes();
    let required = bytes.len().saturating_add(1);
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Reads the current user's AppX inventory as eight escaped TSV columns.
///
/// `-1` means no verdict, including cancellation or an incomplete enumeration;
/// the caller must keep its managed reader rather than publish a partial list.
///
/// # Safety
/// `cancel` must be null or point to a readable `i32`, and `buffer` must be null
/// for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_installed_app_rows_utf8(
    include_details: i32,
    cancel: *const i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(rows) = appx_inventory::read_rows(include_details != 0, cancel) else {
        return -1;
    };
    emit_cim_rows(rows, buffer, capacity)
}

/// Finds one exact package identity for the current user or all users.
///
/// A lone dash is a confirmed absence. `-1` is no verdict and keeps the caller's
/// managed lookup in charge, which is required before a privileged mutation.
///
/// # Safety
/// `full_name` must point to readable NUL-terminated UTF-16, and `buffer` must
/// be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_find_installed_package_utf8(
    full_name: *const u16,
    all_users: i32,
    include_details: i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(full_name) = read_bounded_utf16(full_name, 32_767) else {
        return -1;
    };
    let Some(row) = appx_inventory::find_package(&full_name, all_users != 0, include_details != 0)
    else {
        return -1;
    };
    emit_cim_rows(row, buffer, capacity)
}

/// Resolves a package logo path, including absolute package paths and scale variants.
///
/// # Safety
/// `root` must point to a readable non-empty NUL-terminated UTF-16 string.
/// `relative` may point to an empty NUL-terminated UTF-16 string, and `buffer`
/// must be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_resolve_installed_app_logo_utf8(
    root: *const u16,
    relative: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let (Some(root), Some(relative)) = (
        read_bounded_utf16(root, 32_767),
        bounded_utf16_or_empty(relative, 32_767),
    ) else {
        return -1;
    };
    emit_cim_rows(appx_inventory::logo_row(&root, &relative), buffer, capacity)
}

#[no_mangle]
/// Reads one registry value through a single key open and one query.
///
/// The row is a `kind` and a data cell separated by a tab, encoded exactly the
/// way `spanky_read_registry_key_values_utf8` encodes the third column of its
/// rows, so one decoder serves both exports. A row that is a single dash means
/// the key opened and the value is genuinely absent, which a caller may act on.
/// `-1` means no verdict at all: a refused or missing key, a type whose stored
/// length contradicts it, or an argument that cannot name a registry path, and
/// the caller keeps its own reader. A null or too-small buffer answers with the
/// exact negative capacity, as the sibling exports do.
///
/// `hive` is 0 HKLM, 1 HKCU, 2 HKU, 3 HKCR. `view` is 0 default, 1 64-bit,
/// 2 32-bit. An empty `name` selects the default value of the key.
///
/// # Safety
/// `subkey` and `name` must point to readable NUL-terminated UTF-16 strings, and
/// `buffer` must be null for a size query or point to `capacity` writable bytes
/// for the duration of the call.
pub unsafe extern "C" fn spanky_read_registry_value_utf8(
    hive: i32,
    view: u32,
    subkey: *const u16,
    name: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use windows::Win32::System::Registry::{
        HKEY_CLASSES_ROOT, HKEY_CURRENT_USER, HKEY_LOCAL_MACHINE, HKEY_USERS,
    };

    let base = match hive {
        0 => HKEY_LOCAL_MACHINE,
        1 => HKEY_CURRENT_USER,
        2 => HKEY_USERS,
        3 => HKEY_CLASSES_ROOT,
        _ => return -1,
    };
    // Registry paths and value names carry no wildcard semantics, so only the
    // characters the API itself refuses, or that would break the row grammar,
    // are rejected up front rather than reported as an absent value.
    let read_wide = |value: *const u16, limit: usize, is_name: bool| -> Option<String> {
        if value.is_null() {
            return None;
        }
        let mut units: Vec<u16> = Vec::with_capacity(64);
        let mut index = 0usize;
        loop {
            let unit = *value.add(index);
            if unit == 0 {
                break;
            }
            if index >= limit || unit < 0x20 || unit == 0x7f {
                return None;
            }
            units.push(unit);
            index += 1;
        }
        if units.is_empty() {
            return is_name.then(String::new);
        }
        if !is_name && units.iter().all(|unit| *unit == 0x2e) {
            return None;
        }
        Some(String::from_utf16_lossy(&units))
    };
    let path = match read_wide(subkey, 32_767, false) {
        Some(text) => text,
        None => return -1,
    };
    let value_name = match read_wide(name, 16_383, true) {
        Some(text) => text,
        None => return -1,
    };
    let row = match reg_values::read_value_row(base, view, &path, &value_name) {
        Some(text) => text,
        None => return -1,
    };
    let bytes = row.as_bytes();
    let required = bytes.len().saturating_add(1);
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Reads selected registry values through one key open.
///
/// `names` is a newline-delimited list of non-empty value names. The payload
/// starts with `present\t<count>` or `absent\t<count>`; a present key then carries
/// one `kind\tdata` row per name in request order, and `-` proves a missing value.
/// A missing key is a confirmed absence; `-1` is no verdict and keeps the caller's
/// managed reader in charge. A null or too-small buffer returns the exact negative
/// capacity, including the terminating NUL.
///
/// # Safety
/// `subkey` and `names` must point to readable NUL-terminated UTF-16 strings, and
/// `buffer` must be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_registry_values_utf8(
    hive: i32,
    view: u32,
    subkey: *const u16,
    names: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    use windows::Win32::System::Registry::{
        HKEY_CLASSES_ROOT, HKEY_CURRENT_USER, HKEY_LOCAL_MACHINE, HKEY_USERS,
    };

    let base = match hive {
        0 => HKEY_LOCAL_MACHINE,
        1 => HKEY_CURRENT_USER,
        2 => HKEY_USERS,
        3 => HKEY_CLASSES_ROOT,
        _ => return -1,
    };
    let Some(path) = read_bounded_utf16(subkey, 32_767) else {
        return -1;
    };
    if path.is_empty()
        || path.chars().any(|ch| ch < ' ' || ch == '\u{7f}')
        || path.chars().all(|ch| ch == '.')
    {
        return -1;
    }
    let Some(list) = read_bounded_utf16(names, 32_767) else {
        return -1;
    };
    let names: Vec<String> = list.split('\n').map(str::to_owned).collect();
    if names.len() > 64
        || names.iter().any(|name| {
            name.is_empty()
                || name.len() > 16_383
                || name.chars().any(|ch| ch < ' ' || ch == '\u{7f}')
        })
    {
        return -1;
    }
    let Some(rows) = reg_values::read_value_rows(base, view, &path, &names) else {
        return -1;
    };
    let bytes = rows.as_bytes();
    let required = bytes.len().saturating_add(1);
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Answers whether every registered current-user tray icon has `IsPromoted = 1`.
///
/// Returns `1` for all promoted, `0` for a missing root, an unopenable icon key
/// or an unpromoted icon, and `-1` when cancellation, an unexpected registry
/// value or an incomplete enumeration leaves the caller without a safe verdict.
///
/// # Safety
/// `cancel` must be null or point to a readable `i32` for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_tray_icons_all_promoted(cancel: *const i32) -> i32 {
    match tray_icons::all_promoted(cancel) {
        Some(true) => 1,
        Some(false) => 0,
        None => -1,
    }
}

/// Přečte existující audio endpointy FxProperties jako TSV s označením rootu;
/// `-1` znamená, že není spolehlivý verdikt.
///
/// # Safety
/// `cancel` musí být null nebo ukazovat na čitelné `i32`; `buffer` musí být null
/// pro dotaz na velikost nebo ukazovat na `capacity` zapisovatelných bajtů po celou dobu volání.
#[no_mangle]
pub unsafe extern "C" fn spanky_audio_endpoint_ids_utf8(
    cancel: *const i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(rows) = audio_endpoints::endpoint_ids(cancel) else {
        return -1;
    };
    let bytes = rows.as_bytes();
    let required = bytes.len().saturating_add(1);
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Expands one shell indirect string (`@{…?ms-resource://…}`, `@%SystemRoot%…`)
/// into the text the shell would display, as NUL-terminated UTF-8.
///
/// The deployment service caches a package display name in the registry: store
/// apps get the literal text there, system apps get the indirect grammar which
/// only the shell can resolve. This answers the second form without marshalling
/// a package object and walking its resource map.
///
/// `-1` means no verdict and the caller keeps its own reading: the string is not
/// in the indirect grammar, the shell refused it, the resolved text would have
/// been truncated, or the arguments cannot name a string. A null or too-small
/// buffer answers with the exact negative capacity, as the sibling exports do.
///
/// # Safety
/// `source` must point to readable NUL-terminated UTF-16 and `buffer` must be
/// null for a size query or point to `capacity` writable bytes for the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_resolve_indirect_string_utf8(
    source: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(text) = read_bounded_utf16(source, 32_767) else {
        return -1;
    };
    let Some(resolved) = shell_text::resolve(&text) else {
        return -1;
    };
    let bytes = resolved.as_bytes();
    let required = bytes.len().saturating_add(1);
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Reads the whole local Task Scheduler tree as `path\tenabled\tstartup\tcommand`
/// rows in one pass.
///
/// `enrich` nonzero also fetches each task XML and reports whether the task has
/// a boot or logon trigger plus the raw (still HTML-encoded) `<Command>` body;
/// zero skips the XML entirely, which is what the periodic poll uses. The caller
/// decodes and environment-expands the command so entity handling stays in one
/// place. `cancel` is an optional pointer to an `i32` flag.
///
/// `-1` means no verdict, so the caller keeps its managed walk: a partial task
/// list must never be published as the complete set.
///
/// # Safety
/// `buffer` must be null or point to at least `capacity` writable bytes, and
/// `cancel` must be null or point to a readable `i32` for the call duration.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_task_inventory_utf8(
    enrich: i32,
    cancel: *const i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(rows) = tasks::read_inventory(enrich != 0, cancel) else {
        return -1;
    };
    let bytes = rows.as_bytes();
    let required = bytes.len().saturating_add(1);
    if bytes.len() > isize::MAX as usize {
        return -1;
    }
    if buffer.is_null() || capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Reads `CompanyName`, `ProductVersion` and `FileVersion` of one executable as
/// a single tab-separated UTF-8 row.
///
/// `-1` means the file could not be reached, so the caller keeps its own
/// missing-file behaviour. A file that exists without a usable version resource
/// returns three `-` cells, which every caller already maps to "unknown".
///
/// # Safety
/// `path` must be a valid NUL-terminated UTF-16 string. When `buffer` is
/// non-null and `capacity` is nonzero, it must point to at least `capacity`
/// writable bytes for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn spanky_get_version_info_utf8(
    path: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    if path.is_null() {
        return -1;
    }
    // Tabs are legal in file names, so they survive here and are escaped in the
    // output; every other control character cannot reach an API path anyway.
    let mut units: Vec<u16> = Vec::with_capacity(128);
    let mut index = 0usize;
    loop {
        let unit = *path.add(index);
        if unit == 0 {
            break;
        }
        if index >= 32_767 || (unit < 0x20 && unit != 0x09) || unit == 0x7f {
            return -1;
        }
        units.push(unit);
        index += 1;
    }
    let mut text = String::from_utf16_lossy(&units);
    if text.is_empty() {
        return -1;
    }
    text = text.replace('/', &dir_walk::SEPARATOR.to_string());
    while text.ends_with(dir_walk::SEPARATOR) && text.len() > 3 {
        text.pop();
    }
    if !is_rooted_path(&text) {
        return -1;
    }
    // The extended prefix only helps paths that are already normalised: it
    // disables parsing, so a relative segment would be looked up literally and
    // answer a different file than the managed reader would.
    if text.len() > 259
        && !text.starts_with(dir_walk::EXTENDED_PREFIX)
        && !text.split(dir_walk::SEPARATOR).any(|part| part == "..")
    {
        text = format!("{}{}", dir_walk::EXTENDED_PREFIX, text);
    }

    let (company, product, file) = match ver_info::read(&text) {
        ver_info::VersionInfo::Unreachable => return -1,
        ver_info::VersionInfo::Silent => (None, None, None),
        ver_info::VersionInfo::Present {
            company,
            product_version,
            file_version,
        } => (company, product_version, file_version),
    };

    use std::fmt::Write;
    let mut row = String::with_capacity(128);
    let _ = writeln!(
        row,
        "{}\t{}\t{}",
        reg_values::cell(company),
        reg_values::cell(product),
        reg_values::cell(file)
    );
    let bytes = row.as_bytes();
    let required = bytes.len().saturating_add(1);
    if buffer.is_null() || capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Writes NUL-terminated UTF-8 into the caller's buffer the way the text
/// exports of this batch do: a too-small or null buffer answers the exact
/// negative capacity, a completed write answers the byte count it placed.
/// An empty answer is a verdict of its own, distinct from the `-1` no verdict,
/// and only reachable when the caller brought room for the terminator.
unsafe fn write_text(text: &str, buffer: *mut u8, capacity: usize) -> isize {
    let bytes = text.as_bytes();
    let required = bytes.len().saturating_add(1);
    if buffer.is_null() || capacity < required {
        return -(required as isize);
    }
    std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len());
    *buffer.add(bytes.len()) = 0;
    bytes.len() as isize
}

/// Names one power-setting value the way the state list shows it, as
/// NUL-terminated UTF-8. `has_value` is zero for a setting the active plan does
/// not carry, which is not the same answer as a zero value.
///
/// `-1` means no verdict and the caller keeps its own wording: the identifier is
/// missing, too long to be one, or a setting this table does not know.
///
/// # Safety
/// `id` must be null or point to readable NUL-terminated UTF-16, and `buffer`
/// must be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_format_power_value_utf8(
    id: *const u16,
    value: i32,
    has_value: i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(id) = read_bounded_utf16(id, 127) else {
        return -1;
    };
    match labels::power_value(&id, (has_value != 0).then_some(value)) {
        Some(text) => write_text(&text, buffer, capacity),
        None => -1,
    }
}

/// Names one interrupt affinity policy, as NUL-terminated UTF-8. `has_value` is
/// zero for a device that sets no policy at all, which the list labels with the
/// Windows default rather than with a number.
///
/// # Safety
/// `buffer` must be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_format_interrupt_policy_utf8(
    policy: i32,
    has_value: i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    write_text(
        &labels::interrupt_policy((has_value != 0).then_some(policy)),
        buffer,
        capacity,
    )
}

/// Groups a device for the interrupt-affinity list, as NUL-terminated UTF-8.
/// Only devices whose affinity is worth reading carry a group, so an empty
/// answer is the verdict "this device is not in the list" - the caller must not
/// read it as a missing one, which is `-1`.
///
/// A text with no terminator inside its bound is `-1`: the marshaller always
/// supplies one, so that answer means the caller handed over something the
/// device registry cannot hold and the rule must not guess about.
///
/// # Safety
/// `class` and `name` must be null or point to readable NUL-terminated UTF-16,
/// and `buffer` must be null for a size query or point to `capacity` writable
/// bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_classify_interrupt_device_utf8(
    class: *const u16,
    name: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let class = bounded_utf16_or_empty(class, 4_095);
    let name = bounded_utf16_or_empty(name, 65_535);
    let Some(class) = class else { return -1 };
    let Some(name) = name else { return -1 };
    write_text(
        grouping::interrupt_category(&class, &name),
        buffer,
        capacity,
    )
}

/// Answers the `bcdedit` question the `sys.hypervisor` tweak asks: is the
/// hypervisor launch type switched off on a line of its own.
///
/// `1` is off, `0` is not off, and `-1` is no verdict - the text is missing,
/// too long to be tool output, or carries a character the two regular
/// expression engines could read differently, in which case the caller keeps
/// its own rule.
///
/// # Safety
/// `text` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_bcd_hypervisor_off(text: *const u16) -> i32 {
    let Some(units) = read_bounded_utf16_units(text, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(tool_output::hypervisor_launch_off(&units))
}

/// Answers the repair-diagnostics question about a BCD timer override: the
/// dynamic-tick line switched on, or the platform-clock line carrying any of
/// its four values.
///
/// # Safety
/// `text` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_bcd_timer_override(text: *const u16) -> i32 {
    let Some(units) = read_bounded_utf16_units(text, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(tool_output::bcd_timer_override(&units))
}

/// Answers the `netsh` question about an IPv6 transition or privacy component
/// having been disabled on the same line it names itself.
///
/// # Safety
/// `text` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_ipv6_transition_disabled(text: *const u16) -> i32 {
    let Some(units) = read_bounded_utf16_units(text, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(tool_output::ipv6_transition_disabled(&units))
}

/// Reads the Google Drive file identifiers a Guru3D thread links, as one
/// identifier per newline-terminated UTF-8 row.
///
/// An empty answer is the verdict "this page links no Drive file", which is
/// what the managed scan answers for a page without the link prefix.
///
/// # Safety
/// `html` must point to readable NUL-terminated UTF-16, and `buffer` must be
/// null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_google_drive_file_ids_utf8(
    html: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(units) = read_bounded_utf16_units(html, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    match tool_output::google_drive_file_ids(&units) {
        Some(rows) => write_text(&rows, buffer, capacity),
        None => -1,
    }
}

/// Names the CPU architecture the way the profile table shows it, as
/// NUL-terminated UTF-8, out of the processor name and the vendor string WMI
/// reported.
///
/// `-1` means no verdict and the caller keeps its own rule: a missing or
/// oversized text, or one whose character classes the two engines could answer
/// differently.
///
/// # Safety
/// `cpu` and `vendor` must point to readable NUL-terminated UTF-16, and
/// `buffer` must be null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_cpu_architecture_utf8(
    cpu: *const u16,
    vendor: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(cpu) = read_bounded_utf16_units(cpu, 4_095) else {
        return -1;
    };
    let Some(vendor) = read_bounded_utf16_units(vendor, 255) else {
        return -1;
    };
    match tool_output::cpu_architecture(&cpu, &vendor) {
        Some(label) => write_text(label, buffer, capacity),
        None => -1,
    }
}

/// Cleans the message a PowerShell host wrote with its streams redirected: the
/// CLIXML envelope decoded to the text the UI shows, as NUL-terminated UTF-8.
///
/// An empty answer is the verdict "this message leaves nothing to show", which
/// is what the managed pipeline answers for blank or fully escaped text. `-1`
/// means no verdict and the caller keeps its own pipeline: a missing or
/// oversized message, one carrying a character the case or digit models could
/// read differently, an entity body the managed parser would accept as
/// whitespace, or a decode that would hand back NUL.
///
/// # Safety
/// `text` must point to readable NUL-terminated UTF-16, and `buffer` must be
/// null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_clean_powershell_message_utf8(
    text: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(units) = read_bounded_utf16_units(text, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    match clixml::clean_powershell_message(&units) {
        Some(message) => write_text(&message, buffer, capacity),
        None => -1,
    }
}

// SAFETY: The caller provides a readable terminated UTF-16 input and writable output buffer.
#[no_mangle]
pub(crate) unsafe extern "C" fn spanky_normalize_nvidia_version_utf8(
    raw: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(units) = read_bounded_utf16_units(raw, 4_095) else {
        return -1;
    };
    match tool_output::normalize_nvidia_version(&units) {
        Some(version) => write_text(&version, buffer, capacity),
        None => -1,
    }
}

#[no_mangle]
pub(crate) extern "C" fn spanky_gpu_version_newer(
    c0: i32,
    c1: i32,
    c2: i32,
    c3: i32,
    i0: i32,
    i1: i32,
    i2: i32,
    i3: i32,
) -> i32 {
    i32::from((c0, c1, c2, c3) > (i0, i1, i2, i3))
}

// SAFETY: The caller provides a readable terminated UTF-16 input and writable output buffer.
#[no_mangle]
pub(crate) unsafe extern "C" fn spanky_make_absolute_guru3d_utf8(
    href: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(units) = read_bounded_utf16_units(href, 4_095) else {
        return -1;
    };
    match tool_output::make_absolute_guru3d(&units) {
        Some(url) => write_text(&url, buffer, capacity),
        None => -1,
    }
}

/// Collapses every run of characters a cache file name cannot carry into one
/// underscore, as NUL-terminated UTF-8 - the release-source half of a cached
/// driver package name.
///
/// # Safety
/// `source` must point to readable NUL-terminated UTF-16, and `buffer` must be
/// null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_sanitize_release_source_utf8(
    source: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(units) = read_bounded_utf16_units(source, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    write_text(
        &tool_output::sanitize_release_source(&units),
        buffer,
        capacity,
    )
}

/// Reads the direct executable target a Windows Run entry names, after the
/// environment block has been substituted and the `.exe` boundary found, as
/// NUL-terminated UTF-8.
///
/// An empty answer is the verdict "this command names no direct executable",
/// which is what the managed scan returns as null for a relative or shell
/// wrapper command. `-1` means no verdict and the caller keeps its own scan.
/// The path-shaped guards that follow - fully qualified, an `.exe` extension,
/// no UNC - stay with the caller either way.
///
/// # Safety
/// `command` must point to readable NUL-terminated UTF-16, and `buffer` must be
/// null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_startup_executable_utf8(
    command: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(units) = read_bounded_utf16_units(command, 32_767) else {
        return -1;
    };
    match startup_command::executable_candidate(&units) {
        Some(Some(candidate)) => write_text(&candidate, buffer, capacity),
        Some(None) => write_text("", buffer, capacity),
        None => -1,
    }
}

/// Reads the first Task Scheduler `Command` element as managed-compatible UTF-8.
/// `-1` means no verdict, so the caller keeps its managed file read.
///
/// # Safety
/// `path` must point to readable NUL-terminated UTF-16, and `buffer` must be null
/// for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_task_command_utf8(
    path: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    std::panic::catch_unwind(|| {
        let Some(units) = read_bounded_utf16_units(path, 32_767) else {
            return -1;
        };
        let Some(command) = task_command::read_command(&units) else {
            return -1;
        };
        unsafe { write_text(&command, buffer, capacity) }
    })
    .unwrap_or(-1)
}

/// Reads what one text rule captured out of tool or application output, as
/// NUL-terminated UTF-8: the digit `fsutil` wrote, or the three fields of a
/// `powercfg` argument the app itself wrote, tab-separated on one row.
///
/// An empty answer is the verdict "this text holds no such capture", which is
/// what the managed match returns as no match at all. `-1` means no verdict and
/// the caller keeps its own rule: a missing or oversized text, an unknown `rule`
/// number, or a text whose character classes the two engines could answer
/// differently.
///
/// The rule numbers are the managed facade's `ToolTextCapture` constants:
/// `1` is `\bNTFS\s+DisableDeleteNotify\s*=\s*([01])\b` and `2` is
/// `DisableLastAccess\s*=\s*(\d+)`. What comes back is the captured text, never
/// a parsed number - `int.TryParse` stays with the caller, so an oversized run
/// stays as unknown there as it is here.
///
/// # Safety
/// `text` must point to readable NUL-terminated UTF-16, and `buffer` must be
/// null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_tool_text_capture_utf8(
    text: *const u16,
    rule: u32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(units) = read_bounded_utf16_units(text, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let answer = match rule {
        tool_output::CAPTURE_TRIM_NOTIFY => tool_output::ntfs_trim_notify(&units),
        tool_output::CAPTURE_LAST_ACCESS => {
            tool_output::label_digits(&units, "disablelastaccess", tool_output::EQUALS)
        }
        _ => return -1,
    };
    match answer {
        Some(capture) => write_text(&capture, buffer, capacity),
        None => -1,
    }
}

/// Reads the subgroup, setting and value of a `/setacvalueindex` argument the
/// app wrote for `powercfg`, as one tab-separated UTF-8 row.
///
/// An empty answer is the verdict "this is not such an argument", which is what
/// the managed match answers for anything else; `-1` means no verdict and the
/// caller keeps its own rule.
///
/// # Safety
/// `args` must point to readable NUL-terminated UTF-16, and `buffer` must be
/// null for a size query or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_read_set_ac_value_args_utf8(
    args: *const u16,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let Some(units) = read_bounded_utf16_units(args, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    match tool_output::set_ac_value_args(&units) {
        Some(row) => write_text(&row, buffer, capacity),
        None => -1,
    }
}

/// Answers the privileged launch contract for an executable path: `1` for a
/// name on the approved list, `0` for one that is certainly not, `-1` where the
/// managed list has to decide because the name is not pure ASCII.
///
/// # Safety
/// `file` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_privileged_executable_allowed(file: *const u16) -> i32 {
    let Some(units) = read_bounded_utf16_units(file, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(privileged_gate::executable_allowed(&units))
}

/// Answers the privileged launch contract for one executable's arguments: `1`
/// for arguments inside the approved shape, `0` for ones outside it, `-1` for
/// no verdict, which the caller must treat as its own refusal rule.
///
/// # Safety
/// `executable` and `arguments` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_privileged_arguments_allowed(
    executable: *const u16,
    arguments: *const u16,
) -> i32 {
    let Some(executable) = read_bounded_utf16_units(executable, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let Some(arguments) = read_bounded_utf16_units(arguments, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(privileged_gate::arguments_allowed(&executable, &arguments))
}

/// Answers `WindowsDefaultGuardService.IsExpectedKind`: the registry value kind
/// a guarded name is understood as, or `-1` for a name outside the table.
///
/// # Safety
/// `name` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_default_guard_expected_kind(name: *const u16) -> i32 {
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    default_guard::expected_kind(&name).unwrap_or(-1)
}

/// Answers `RestoresByRemovingValue`: `1` when the restore deletes the value so
/// Windows restores its own default, `0` when it writes a number back.
///
/// # Safety
/// `name` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_default_guard_restores_by_removing(name: *const u16) -> i32 {
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(default_guard::restores_by_removing(&name))
}

/// Answers `NeedsAdministrator` for a guard group identifier.
///
/// # Safety
/// `group` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_default_guard_needs_administrator(group: *const u16) -> i32 {
    let Some(group) = read_bounded_utf16_units(group, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(default_guard::needs_administrator(&group))
}

/// Answers `ShouldRestore`. `kind` is the registry value kind, or `-1` when the
/// caller has no kind; `value` is the invariant-culture text of the observed
/// value, and a null pointer is an absent value rather than an unreadable one.
///
/// # Safety
/// `name` must point to readable NUL-terminated UTF-16, and `value` must be
/// null or point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_default_guard_should_restore(
    name: *const u16,
    kind: i32,
    value: *const u16,
) -> i32 {
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let text = if value.is_null() {
        None
    } else {
        match read_bounded_utf16_units(value, TOOL_OUTPUT_LIMIT) {
            Some(units) => Some(units),
            None => return -1,
        }
    };
    verdict(default_guard::should_restore(&name, kind, text.as_deref()))
}

/// Answers whether a worker action may only run in an elevated worker process:
/// `1` for a privileged action, `0` for a name the list certainly does not
/// carry, `-1` for a name that is not pure ASCII, where the managed list keeps
/// deciding as it did before the lists moved.
///
/// # Safety
/// `action` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_worker_action_requires_elevation(action: *const u16) -> i32 {
    let Some(action) = read_bounded_utf16_units(action, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(worker_actions::requires_elevation(&action))
}

/// Answers whether the worker host dispatches `action` at all: `1` for a
/// handled action, `0` for one it certainly does not dispatch, `-1` for a name
/// that is not pure ASCII, which the managed list decides as it did before.
///
/// # Safety
/// `action` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_worker_action_is_handled(action: *const u16) -> i32 {
    let Some(action) = read_bounded_utf16_units(action, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(worker_actions::is_handled(&action))
}

/// Answers whether the AI resource manager must keep its hands off a service
/// identity: `1` for critical, `0` for a name that is not, `-1` for a name
/// outside the ASCII branch the managed rule takes for it.
///
/// # Safety
/// `name` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_service_is_critical(name: *const u16) -> i32 {
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(critical_service::service_is_critical(&name))
}

/// Validates an extracted archive tree without following reparse points.
///
/// # Safety
/// `root` must point to a readable NUL-terminated UTF-16 path.
#[no_mangle]
pub unsafe extern "C" fn spanky_validate_extracted_archive_tree(root: *const u16) -> i32 {
    let Some(path) = rooted_extended_path(root) else {
        return -1;
    };
    match std::panic::catch_unwind(|| archive_tree::validate(&path)) {
        Ok(Some(verdict)) => verdict,
        _ => -1,
    }
}

/// Answers whether every segment of an already normalised archive member is a
/// path Windows may extract under the destination: `1` for safe, `0` for the
/// rejection the managed rule throws for, `-1` for text the core does not
/// judge, which includes a name outside ASCII and the three reserved superscript
/// digits. The managed rule names the offending segment in its exception, so it
/// still walks the segments to build that message; this answer is what lets a
/// member through without the walk.
///
/// # Safety
/// `entry` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_archive_entry_parts_are_safe(entry: *const u16) -> i32 {
    let Some(entry) = read_bounded_utf16_units(entry, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(entry_guard::archive_entry_parts_are_safe(&entry))
}

/// Answers whether every line of a `tar -tvf` listing names an ordinary file or
/// a directory: `1` when it does, `0` for a link, device, FIFO or an unlisted
/// type, and `-1` only for a listing the reader could not take in whole. An
/// empty listing is vacuously plain; the managed rule throws for it before it
/// asks.
///
/// # Safety
/// `listing` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_archive_listing_types_are_plain(listing: *const u16) -> i32 {
    let Some(listing) = read_bounded_utf16_units(listing, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(Some(entry_guard::archive_listing_types_are_plain(&listing)))
}

/// Answers whether `name` is a Windows service identity the start-type
/// transaction may write a receipt for: `1` for an allowed name of at most
/// eighty units, `0` for anything the managed validator rejects, `-1` only for
/// text that could not be read.
///
/// # Safety
/// `name` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_service_start_name_is_valid(name: *const u16) -> i32 {
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(Some(name_rules::service_start_name_is_valid(&name)))
}

/// Answers whether `path` is a scheduled task folder the scheduler may be
/// pointed at: `1` for an absolute folder with no doubled separator and no
/// `.` or `..` segment, `0` for anything the managed validator rejects, `-1`
/// only for text that could not be read.
///
/// # Safety
/// `path` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_task_path_is_valid(path: *const u16) -> i32 {
    let Some(path) = read_bounded_utf16_units(path, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(Some(name_rules::task_path_is_valid(&path)))
}

/// Answers whether `url` is under the project's own GitHub release path, which
/// is the only origin the updater will download an installer from: `1` for the
/// official prefix compared ignore-case, `0` otherwise - a unit outside ASCII in
/// the prefix position is `0`, which is what the managed comparer answers too -
/// and `-1` only for text that could not be read.
///
/// # Safety
/// `url` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_release_installer_url_is_official(url: *const u16) -> i32 {
    let Some(url) = read_bounded_utf16_units(url, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(Some(release_guard::installer_url_is_official(&url)))
}

/// Answers whether `commit` is a canonical forty-digit git object id, which is
/// the only upstream source the tweak importer accepts: `1` for a full id, `0`
/// for a shorter, longer or non-hexadecimal text, `-1` only for text that could
/// not be read.
///
/// # Safety
/// `commit` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_git_commit_is_canonical(commit: *const u16) -> i32 {
    let Some(commit) = read_bounded_utf16_units(commit, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(Some(release_guard::git_commit_is_canonical(&commit)))
}

/// Answers whether `instance_id` names a device on one of the two buses whose
/// disconnected members the app may remove: `1` for `USB\` or `HID\` in any
/// ASCII case, `0` for anything the managed pattern refuses - a shorter id, a
/// missing separator, a unit outside ASCII in a letter position - and `-1` only
/// for text that could not be read. Whether the device is really disconnected
/// is a fresh inventory read and stays with the caller.
///
/// # Safety
/// `instance_id` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_device_instance_id_is_bus_enumeration(
    instance_id: *const u16,
) -> i32 {
    let Some(instance_id) = read_bounded_utf16_units(instance_id, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(Some(name_rules::instance_id_is_bus_enumeration(
        &instance_id,
    )))
}

/// Answers the three text conjuncts of an update manifest that has to be
/// verified before its asset is downloaded and run: `1` when the algorithm is
/// the GitHub asset checksum, the signature carries something and the digest is
/// sixty-four hexadecimal units, `0` for a manifest the managed rule refuses,
/// `-1` for text that could not be read. The official release binding that makes
/// the fourth conjunct asks `Uri` how a URL is built and stays with the caller.
///
/// # Safety
/// `algorithm`, `signature` and `digest` must point to readable NUL-terminated
/// UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_github_asset_manifest_is_verifiable(
    algorithm: *const u16,
    signature: *const u16,
    digest: *const u16,
) -> i32 {
    let Some(algorithm) = read_bounded_utf16_units(algorithm, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let Some(signature) = read_bounded_utf16_units(signature, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let Some(digest) = read_bounded_utf16_units(digest, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(release_guard::github_asset_manifest_is_verifiable(
        &algorithm, &signature, &digest,
    ))
}

/// Answers `LauncherProcessMatcher.StartupMatches` for one startup entry: `1`
/// when the entry is the launcher's own and its enabled state may be written,
/// `0` for an entry the managed rule leaves alone, and `-1` for an entry whose
/// match cannot be settled here - a launcher or process name outside ASCII, or
/// a name list the reader could not take in whole. `process_names` is the
/// launcher's own list, one name to a LF-separated line.
///
/// # Safety
/// Every pointer must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_launcher_startup_matches(
    launcher: *const u16,
    process_names: *const u16,
    entry_name: *const u16,
    command: *const u16,
) -> i32 {
    let Some(launcher) = read_bounded_utf16_units(launcher, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let Some(process_names) = read_bounded_utf16_units(process_names, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let Some(entry_name) = read_bounded_utf16_units(entry_name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let Some(command) = read_bounded_utf16_units(command, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(launcher_names::startup_matches(
        &launcher,
        &process_names,
        &entry_name,
        &command,
    ))
}

/// Answers `GpuDriverService.IsExostenzaCompatible`: `1` for a GeForce RTX card
/// the helper may be offered to, `0` for any other vendor or model - an
/// accented device name is `0`, not a refusal, because neither engine folds it
/// onto the ASCII needles - and `-1` only for text that could not be read.
///
/// # Safety
/// `vendor` and `name` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_gpu_supports_exostenza(
    vendor: *const u16,
    name: *const u16,
) -> i32 {
    let Some(vendor) = read_bounded_utf16_units(vendor, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(Some(tool_output::gpu_supports_exostenza(&vendor, &name)))
}

/// Answers whether `name` is one of the cache directories the temporary sweep
/// must never delete: `1` for a protected store, `0` for an ordinary folder it
/// may clean, `-1` for a name holding a unit at or above U+007F, whose case the
/// managed comparison decides on its own. The caller hands over the name it has
/// already taken out of the path, so path grammar stays managed.
///
/// # Safety
/// `name` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_temp_cache_directory_is_protected(name: *const u16) -> i32 {
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(protected_names::cache_directory_is_protected(&name))
}

/// Answers whether `name` is a component the running build has retired, which
/// is the text half of the catalog's version-aware discovery: `1` for a retired
/// identity, `0` for one it still offers, `-1` for a name outside ASCII. The
/// `build >= 26100` gate belongs to the caller and is not part of this answer.
///
/// # Safety
/// `name` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_service_component_is_retired(name: *const u16) -> i32 {
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(protected_names::retired_component_matches(&name))
}

/// Answers whether `name` is one of the two directory names the startup cleanup
/// may treat as its own old data root: `1` for a recognised name, `0` for any
/// other text, `-1` for a name outside ASCII. This is only the name test - the
/// reparse point and the emptiness check that make the delete safe stay with
/// the directory itself.
///
/// # Safety
/// `name` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_legacy_root_name_is_recognized(name: *const u16) -> i32 {
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(protected_names::legacy_root_name_is_recognized(&name))
}

/// Answers `TaskSafetyService.Classify` as the tier the caller casts to its
/// enum: `2` for a task that must stay enabled, `1` for maintenance the user
/// may stop only by replacing it, `0` for everything else, `-1` only when the
/// text could not be read. The reason strings that go with a tier are the
/// caller's, and a non-ASCII path is answered rather than declined because no
/// ASCII prefix matches it in either engine.
///
/// # Safety
/// `path` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_task_path_safety_level(path: *const u16) -> i32 {
    let Some(path) = read_bounded_utf16_units(path, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    safety_tiers::task_path_level(&path)
}

/// Answers `ServiceSafetyService.Classify`, suffix rule included: `2` for a
/// service whose stop takes down the session, `1` for one tied to a feature or
/// to hardware, `0` for a name neither table holds, `-1` only for unreadable
/// text. A per-user instance name is graded by its base name here exactly as
/// the managed rule strips it first.
///
/// # Safety
/// `name` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_service_name_safety_level(name: *const u16) -> i32 {
    let Some(name) = read_bounded_utf16_units(name, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    safety_tiers::service_name_level(&name)
}

/// Answers `AiAutomaticMutationGuard.IsProtectedManualSection`: `1` when the
/// section is one of the four the user reserved or the group names Explorer,
/// `0` for any other text, `-1` for text that could not be read. Whether the
/// tweak is tuner-owned at all is the other half of the caller's rule.
///
/// # Safety
/// `section` and `group` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_tweak_section_is_manual(
    section: *const u16,
    group: *const u16,
) -> i32 {
    let Some(section) = read_bounded_utf16_units(section, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    let Some(group) = read_bounded_utf16_units(group, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(safety_tiers::section_is_manual_only(&section, &group))
}

/// Answers `AiAutomaticMutationGuard.IsAiOwnedMutation`: `1` for an id the
/// automatic tuner owns, `0` for any other id, `-1` for unreadable text.
///
/// # Safety
/// `id` must point to readable NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_tweak_id_is_owned(id: *const u16) -> i32 {
    let Some(id) = read_bounded_utf16_units(id, TOOL_OUTPUT_LIMIT) else {
        return -1;
    };
    verdict(safety_tiers::id_is_ai_owned(&id))
}

/// Turns a yes/no rule into the verdict the ABI answers with, keeping the
/// absence of a verdict distinct from a `0`.
fn verdict(answer: Option<bool>) -> i32 {
    match answer {
        Some(true) => 1,
        Some(false) => 0,
        None => -1,
    }
}

#[cfg(test)]
mod text_argument_tests {
    use super::{bounded_utf16_or_empty, is_valid_logical_cpu_name, push_utf16_lossy};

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
