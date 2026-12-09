use std::ffi::c_void;
use std::ptr::null_mut;

use windows::core::PCWSTR;
use windows::Win32::Devices::HumanInterfaceDevice::{
    HidD_FreePreparsedData, HidD_GetInputReport, HidD_GetPreparsedData, HidD_SetFeature,
    HidP_GetCaps, HIDP_CAPS, PHIDP_PREPARSED_DATA,
};
use windows::Win32::Foundation::{ERROR_SUCCESS, GetLastError, HANDLE};
use windows::Win32::Graphics::Printing::{EnumPrintersW, PRINTER_ENUM_LOCAL, PRINTER_INFO_2W};
use windows::Win32::System::ProcessStatus::{EnumPageFilesW, ENUM_PAGE_FILE_INFORMATION};
use windows::Win32::System::Registry::{
    RegCloseKey, RegQueryValueExW, HKEY, KEY_READ, REG_DWORD, REG_EXPAND_SZ, REG_SZ, REG_VALUE_TYPE,
};
use windows::Win32::System::SystemInformation::{
    GetSystemInfo, GlobalMemoryStatusEx, MEMORYSTATUSEX, SYSTEM_INFO,
};
use windows::Win32::UI::Input::KeyboardAndMouse::{GetLastInputInfo, LASTINPUTINFO};

use crate::{authenticode, event_log, file_meta, log_tail, nvml, read_bounded_utf16, wmi_events};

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
    0x000D9300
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

pub(crate) unsafe fn read_registry_string(key: HKEY, name: PCWSTR, allow_dword: bool) -> Option<String> {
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

#[cfg(test)]
mod tests;
