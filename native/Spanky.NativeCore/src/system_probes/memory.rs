//! Memory and pagefile state: physical totals, NTFS behaviour values, the memory
//! registry snapshot and the installed pagefile usage.

use std::ffi::c_void;

use windows::core::PCWSTR;
use windows::Win32::Foundation::ERROR_SUCCESS;
use windows::Win32::System::ProcessStatus::{EnumPageFilesW, ENUM_PAGE_FILE_INFORMATION};
use windows::Win32::System::Registry::{
    RegCloseKey, RegQueryValueExW, HKEY, KEY_READ, REG_DWORD, REG_VALUE_TYPE,
};
use windows::Win32::System::SystemInformation::{
    GetSystemInfo, GlobalMemoryStatusEx, MEMORYSTATUSEX, SYSTEM_INFO,
};

use super::read_registry_dword;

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

pub(super) struct PagefileUsageBuffer {
    pub(super) entries: Vec<String>,
    pub(super) page_size: u64,
}

pub(super) unsafe extern "system" fn pagefile_usage_callback(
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

#[no_mangle]
pub(super) unsafe extern "C" fn spanky_try_read_physical_memory(
    total: *mut u64,
    available: *mut u64,
) -> i32 {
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
