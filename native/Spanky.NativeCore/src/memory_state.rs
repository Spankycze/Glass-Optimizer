use windows::core::{w, PCWSTR};
use windows::Win32::Foundation::{ERROR_SUCCESS, WIN32_ERROR};
use windows::Win32::System::Registry::{
    RegCloseKey, RegOpenKeyExW, RegQueryValueExW, RegSetValueExW, HKEY, HKEY_LOCAL_MACHINE,
    KEY_QUERY_VALUE, KEY_READ, KEY_SET_VALUE, REG_DWORD, REG_MULTI_SZ, REG_SAM_FLAGS,
    REG_VALUE_TYPE,
};
use windows::Win32::System::SystemInformation::{GlobalMemoryStatusEx, MEMORYSTATUSEX};

const MEMORY_MANAGEMENT_SUBKEY: PCWSTR =
    w!(r"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management");
const PRIORITY_CONTROL_SUBKEY: PCWSTR = w!(r"SYSTEM\CurrentControlSet\Control\PriorityControl");

const VAL_LARGE_SYSTEM_CACHE: PCWSTR = w!("LargeSystemCache");
const VAL_DISABLE_PAGING_EXECUTIVE: PCWSTR = w!("DisablePagingExecutive");
const VAL_AUTOMATIC_MANAGED_PAGEFILE: PCWSTR = w!("AutomaticManagedPagefile");
const VAL_PAGING_FILES: PCWSTR = w!("PagingFiles");
const VAL_WIN32_PRIORITY_SEPARATION: PCWSTR = w!("Win32PrioritySeparation");

const MAX_MULTI_SZ_BYTES: u32 = 64 * 1024;

#[repr(C)]
#[derive(Clone, Copy, Default, Debug, PartialEq, Eq)]
pub struct MemoryManagementSnapshot {
    pub total_phys_bytes: u64,
    pub avail_phys_bytes: u64,
    pub large_system_cache: i32,
    pub disable_paging_executive: i32,
    pub win32_priority_separation: i32,
    pub automatic_managed_pagefile: i32,
    pub has_large_system_cache: u8,
    pub has_disable_paging_executive: u8,
    pub has_win32_priority_separation: u8,
    pub has_automatic_managed_pagefile: u8,
    pub _reserved: u32,
}

struct RegKeyGuard(HKEY);

impl RegKeyGuard {
    fn open(root: HKEY, subkey: PCWSTR, access: REG_SAM_FLAGS) -> Result<Self, WIN32_ERROR> {
        let mut handle = HKEY::default();
        // SAFETY: `subkey` is a static NUL-terminated UTF-16 string and `handle` is valid out storage.
        let status = unsafe { RegOpenKeyExW(root, subkey, Some(0), access, &mut handle) };
        if status == ERROR_SUCCESS {
            Ok(Self(handle))
        } else {
            Err(status)
        }
    }

    fn raw(&self) -> HKEY {
        self.0
    }
}

impl Drop for RegKeyGuard {
    fn drop(&mut self) {
        if !self.0.is_invalid() {
            // SAFETY: The guard exclusively owns this registry handle and closes it once.
            unsafe {
                let _ = RegCloseKey(self.0);
            }
        }
    }
}

fn read_dword(key: HKEY, name: PCWSTR) -> Option<i32> {
    let mut value = 0u32;
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = std::mem::size_of::<u32>() as u32;
    // SAFETY: `value` is 4-byte aligned writable storage matching `bytes`.
    let status = unsafe {
        RegQueryValueExW(
            key,
            name,
            None,
            Some(&mut kind),
            Some((&mut value as *mut u32).cast::<u8>()),
            Some(&mut bytes),
        )
    };
    if status == ERROR_SUCCESS && kind == REG_DWORD && bytes == std::mem::size_of::<u32>() as u32 {
        Some(value as i32)
    } else {
        None
    }
}

fn parse_multi_sz_units(units: &[u16]) -> String {
    let mut out = String::new();
    for segment in units.split(|&u| u == 0) {
        if segment.is_empty() {
            continue;
        }
        let text = String::from_utf16_lossy(segment);
        let trimmed = text.trim();
        if trimmed.is_empty() {
            continue;
        }
        if !out.is_empty() {
            out.push('\n');
        }
        out.push_str(trimmed);
    }
    out
}

fn read_multi_sz(key: HKEY, name: PCWSTR) -> Option<String> {
    let mut kind = REG_VALUE_TYPE::default();
    let mut bytes = 0u32;
    // SAFETY: Querying required byte length with null data pointer.
    let status =
        unsafe { RegQueryValueExW(key, name, None, Some(&mut kind), None, Some(&mut bytes)) };
    if status != ERROR_SUCCESS || kind != REG_MULTI_SZ || bytes == 0 || bytes > MAX_MULTI_SZ_BYTES {
        return None;
    }

    let unit_count = (bytes as usize).div_ceil(2);
    let mut units = vec![0u16; unit_count];
    let mut read_bytes = (unit_count * 2) as u32;
    // SAFETY: `units` is a naturally aligned `Vec<u16>` whose byte length is `read_bytes`.
    let status = unsafe {
        RegQueryValueExW(
            key,
            name,
            None,
            Some(&mut kind),
            Some(units.as_mut_ptr().cast::<u8>()),
            Some(&mut read_bytes),
        )
    };
    if status != ERROR_SUCCESS || kind != REG_MULTI_SZ {
        return None;
    }
    let filled_units = (read_bytes as usize / 2).min(units.len());
    Some(parse_multi_sz_units(&units[..filled_units]))
}

#[inline]
unsafe fn write_out_i32(out: *mut i32, value: i32) {
    if !out.is_null() {
        *out = value;
    }
}

#[inline]
unsafe fn write_out_usize(out: *mut usize, value: usize) {
    if !out.is_null() {
        *out = value;
    }
}

/// Reads the read-only `Memory Management` and `PriorityControl` registry snapshot along with
/// physical RAM totals (`GlobalMemoryStatusEx`) and optional `PagingFiles` (`REG_MULTI_SZ`, `\n`-joined UTF-8).
///
/// Returns `1` on success, `0` on Win32 read failure, `-1` on invalid arguments.
///
/// # Safety
/// `out_snapshot` must be a valid writable pointer. `paging_files_utf8` may be null if
/// `paging_files_capacity == 0`; otherwise it must point to at least `paging_files_capacity` writable bytes.
/// `out_paging_files_len` may be null or writable.
#[no_mangle]
pub unsafe extern "C" fn spanky_memory_state_read_snapshot(
    out_snapshot: *mut MemoryManagementSnapshot,
    paging_files_utf8: *mut u8,
    paging_files_capacity: usize,
    out_paging_files_len: *mut usize,
) -> i32 {
    std::panic::catch_unwind(|| {
        write_out_usize(out_paging_files_len, 0);
        if out_snapshot.is_null() || (paging_files_utf8.is_null() && paging_files_capacity > 0) {
            return -1;
        }
        *out_snapshot = MemoryManagementSnapshot::default();

        let Ok(mem_key) = RegKeyGuard::open(HKEY_LOCAL_MACHINE, MEMORY_MANAGEMENT_SUBKEY, KEY_READ)
        else {
            return 0;
        };

        let large_cache = read_dword(mem_key.raw(), VAL_LARGE_SYSTEM_CACHE);
        let disable_paging_exec = read_dword(mem_key.raw(), VAL_DISABLE_PAGING_EXECUTIVE);
        let auto_pagefile = read_dword(mem_key.raw(), VAL_AUTOMATIC_MANAGED_PAGEFILE);
        let paging_files = read_multi_sz(mem_key.raw(), VAL_PAGING_FILES).unwrap_or_default();
        drop(mem_key);

        let Ok(prio_key) = RegKeyGuard::open(HKEY_LOCAL_MACHINE, PRIORITY_CONTROL_SUBKEY, KEY_READ)
        else {
            return 0;
        };
        let priority_sep = read_dword(prio_key.raw(), VAL_WIN32_PRIORITY_SEPARATION);
        drop(prio_key);

        let mut mem_status = MEMORYSTATUSEX {
            dwLength: std::mem::size_of::<MEMORYSTATUSEX>() as u32,
            ..Default::default()
        };
        // SAFETY: `mem_status.dwLength` is initialized to the exact struct size.
        if GlobalMemoryStatusEx(&mut mem_status).is_err()
            || mem_status.ullTotalPhys == 0
            || mem_status.ullAvailPhys > mem_status.ullTotalPhys
        {
            return 0;
        }

        let (Some(large_cache_val), Some(priority_sep_val)) = (large_cache, priority_sep) else {
            return 0;
        };

        *out_snapshot = MemoryManagementSnapshot {
            total_phys_bytes: mem_status.ullTotalPhys,
            avail_phys_bytes: mem_status.ullAvailPhys,
            large_system_cache: large_cache_val,
            disable_paging_executive: disable_paging_exec.unwrap_or(0),
            win32_priority_separation: priority_sep_val,
            automatic_managed_pagefile: auto_pagefile.unwrap_or(0),
            has_large_system_cache: 1,
            has_disable_paging_executive: u8::from(disable_paging_exec.is_some()),
            has_win32_priority_separation: 1,
            has_automatic_managed_pagefile: u8::from(auto_pagefile.is_some()),
            _reserved: 0,
        };

        let pf_bytes = paging_files.as_bytes();
        write_out_usize(out_paging_files_len, pf_bytes.len());
        if !paging_files_utf8.is_null() && paging_files_capacity > 0 && !pf_bytes.is_empty() {
            let to_copy = pf_bytes.len().min(paging_files_capacity);
            std::ptr::copy_nonoverlapping(pf_bytes.as_ptr(), paging_files_utf8, to_copy);
        }

        1
    })
    .unwrap_or(-1)
}

/// Writes `LargeSystemCache` (`REG_DWORD`) under `HKLM\...\Memory Management` and verifies read-back.
/// Returns `1` if write + read-back matched `value`, `2` if read-back mismatched (writes `*out_readback`),
/// `0` on Win32 registry error (writes `*out_error`), `-1` on invalid arguments.
///
/// # Safety
/// `out_readback` and `out_error` must be null or valid writable pointers.
#[no_mangle]
pub unsafe extern "C" fn spanky_memory_state_set_large_system_cache(
    value: i32,
    out_readback: *mut i32,
    out_error: *mut i32,
) -> i32 {
    std::panic::catch_unwind(|| {
        write_out_i32(out_readback, -1);
        write_out_i32(out_error, 0);
        if value < 0 {
            return -1;
        }

        let key = match RegKeyGuard::open(
            HKEY_LOCAL_MACHINE,
            MEMORY_MANAGEMENT_SUBKEY,
            KEY_SET_VALUE | KEY_QUERY_VALUE,
        ) {
            Ok(k) => k,
            Err(status) => {
                write_out_i32(out_error, status.0 as i32);
                return 0;
            }
        };

        let bytes = (value as u32).to_le_bytes();
        let status = RegSetValueExW(
            key.raw(),
            VAL_LARGE_SYSTEM_CACHE,
            Some(0),
            REG_DWORD,
            Some(&bytes),
        );
        if status != ERROR_SUCCESS {
            write_out_i32(out_error, status.0 as i32);
            return 0;
        }

        let readback = read_dword(key.raw(), VAL_LARGE_SYSTEM_CACHE).unwrap_or(-1);
        write_out_i32(out_readback, readback);
        if readback == value {
            1
        } else {
            2
        }
    })
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn snapshot_struct_layout_is_stable() {
        assert_eq!(std::mem::size_of::<MemoryManagementSnapshot>(), 40);
        assert_eq!(std::mem::align_of::<MemoryManagementSnapshot>(), 8);
    }

    #[test]
    fn parse_multi_sz_handles_empty_single_multiple_and_whitespace() {
        assert_eq!(parse_multi_sz_units(&[]), "");
        assert_eq!(parse_multi_sz_units(&[0, 0]), "");

        let single: Vec<u16> = "?:\\pagefile.sys\0\0".encode_utf16().collect();
        assert_eq!(parse_multi_sz_units(&single), "?:\\pagefile.sys");

        let multi: Vec<u16> = " C:\\pagefile.sys 0 0 \0\0D:\\pagefile.sys 1024 4096\0\0"
            .encode_utf16()
            .collect();
        assert_eq!(
            parse_multi_sz_units(&multi),
            "C:\\pagefile.sys 0 0\nD:\\pagefile.sys 1024 4096"
        );
    }

    #[test]
    fn exports_reject_null_and_invalid_arguments_without_mutating() {
        let mut len = 99usize;
        assert_eq!(
            unsafe {
                spanky_memory_state_read_snapshot(
                    std::ptr::null_mut(),
                    std::ptr::null_mut(),
                    0,
                    &mut len,
                )
            },
            -1
        );
        assert_eq!(len, 0);

        let mut snap = MemoryManagementSnapshot::default();
        assert_eq!(
            unsafe {
                spanky_memory_state_read_snapshot(&mut snap, std::ptr::null_mut(), 16, &mut len)
            },
            -1
        );

        let mut readback = 0;
        let mut err = 77;
        assert_eq!(
            unsafe { spanky_memory_state_set_large_system_cache(-1, &mut readback, &mut err) },
            -1
        );
        assert_eq!(readback, -1);
        assert_eq!(err, 0);
    }

    #[test]
    fn live_read_only_snapshot_returns_valid_physical_memory_totals() {
        let mut snap = MemoryManagementSnapshot::default();
        let mut buf = [0u8; 1024];
        let mut len = 0usize;
        let rc = unsafe {
            spanky_memory_state_read_snapshot(&mut snap, buf.as_mut_ptr(), buf.len(), &mut len)
        };
        assert_eq!(rc, 1);
        assert!(snap.total_phys_bytes > 0);
        assert!(snap.avail_phys_bytes <= snap.total_phys_bytes);
        assert_eq!(snap.has_large_system_cache, 1);
        assert_eq!(snap.has_win32_priority_separation, 1);
        if snap.has_automatic_managed_pagefile == 1 {
            assert!(snap.automatic_managed_pagefile == 0 || snap.automatic_managed_pagefile == 1);
        }
    }
}
