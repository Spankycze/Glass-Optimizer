//! Windows system probes behind `RustNativeCore`: the Lian Li tachometer, NVML,
//! WMI event subscription, Authenticode, log and file reads, memory and pagefile
//! state, NTFS behaviour, system identity and session, process counters, and the
//! power and printer readings.
//!
//! Split along its seams: hardware sensors in `sensors`, the WMI subscription in
//! `events`, signature checks in `signing`, log and file reads in `files`, memory
//! and pagefile values in `memory`, this-process and foreground counters in
//! `process`, and system identity, session, power and printer values in
//! `machine`. The registry readers both `memory` and `machine` need stay here.
//! Every export and its ABI stays unchanged.

mod events;
mod files;
mod machine;
mod memory;
mod process;
mod sensors;
mod signing;

use windows::core::PCWSTR;
use windows::Win32::Foundation::ERROR_SUCCESS;
use windows::Win32::System::Registry::{
    RegQueryValueExW, HKEY, REG_DWORD, REG_EXPAND_SZ, REG_SZ, REG_VALUE_TYPE,
};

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

pub(crate) unsafe fn read_registry_string(
    key: HKEY,
    name: PCWSTR,
    allow_dword: bool,
) -> Option<String> {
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

#[cfg(test)]
mod tests;
