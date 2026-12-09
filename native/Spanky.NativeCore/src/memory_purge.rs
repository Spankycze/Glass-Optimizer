//! Nativní pročištění Windows file-system cache a standby listu pro `GTweakMemoryPurgeService`.

use std::ffi::c_void;
use std::mem::size_of;
use std::panic::catch_unwind;

use windows::core::PCWSTR;
use windows::Win32::Foundation::{CloseHandle, GetLastError, HANDLE, LUID};
use windows::Win32::Security::{
    AdjustTokenPrivileges, LookupPrivilegeValueW, LUID_AND_ATTRIBUTES, SE_PRIVILEGE_ENABLED,
    TOKEN_ADJUST_PRIVILEGES, TOKEN_PRIVILEGES, TOKEN_QUERY,
};
use windows::Win32::System::Threading::{GetCurrentProcess, OpenProcessToken};

const SYSTEM_FILE_CACHE_INFORMATION: i32 = 0x15;
const SYSTEM_MEMORY_LIST_INFORMATION: i32 = 0x50;
const MEMORY_PURGE_STANDBY_LIST: i32 = 4;

#[repr(C)]
#[derive(Clone, Copy, Default)]
struct SystemFileCacheInfo {
    current_size: usize,
    peak_size: usize,
    page_fault_count: usize,
    minimum_working_set: usize,
    maximum_working_set: usize,
    u1: usize,
    u2: usize,
    u3: usize,
    u4: usize,
}

#[link(name = "ntdll")]
unsafe extern "system" {
    fn NtSetSystemInformation(
        system_information_class: i32,
        system_information: *const c_void,
        system_information_length: u32,
    ) -> u32;
}

struct OwnedHandle(HANDLE);

impl Drop for OwnedHandle {
    fn drop(&mut self) {
        if !self.0.is_invalid() {
            // SAFETY: Struktura vlastní platný handle z `OpenProcessToken`.
            let _ = unsafe { CloseHandle(self.0) };
        }
    }
}

fn enable_privilege(name_utf16_nul: &[u16]) -> Result<(), u32> {
    let mut token = HANDLE::default();
    // SAFETY: `GetCurrentProcess` vrací pseudo-handle a `token` je platný výstupní ukazatel.
    if unsafe {
        OpenProcessToken(
            GetCurrentProcess(),
            TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY,
            &mut token,
        )
    }
    .is_err()
    {
        return Err(unsafe { GetLastError().0 });
    }
    let token = OwnedHandle(token);

    let mut luid = LUID::default();
    // SAFETY: `name_utf16_nul` je nulou ukončený UTF-16 řetězec.
    if unsafe { LookupPrivilegeValueW(PCWSTR::null(), PCWSTR(name_utf16_nul.as_ptr()), &mut luid) }
        .is_err()
    {
        return Err(unsafe { GetLastError().0 });
    }

    let state = TOKEN_PRIVILEGES {
        PrivilegeCount: 1,
        Privileges: [LUID_AND_ATTRIBUTES {
            Luid: luid,
            Attributes: SE_PRIVILEGE_ENABLED,
        }],
    };
    // SAFETY: `token.0` je platný otevřený token a `state` je platná 1-prvková `TOKEN_PRIVILEGES`.
    if unsafe { AdjustTokenPrivileges(token.0, false, Some(&state), 0, None, None) }.is_err() {
        return Err(unsafe { GetLastError().0 });
    }
    Ok(())
}

fn write_out(out_stage: *mut i32, out_code: *mut u32, stage: i32, code: u32) {
    if !out_stage.is_null() {
        // SAFETY: Volající předal platný ukazatel na i32 (C# `out int`).
        unsafe {
            *out_stage = stage;
        }
    }
    if !out_code.is_null() {
        // SAFETY: Volající předal platný ukazatel na u32 (C# `out uint`).
        unsafe {
            *out_code = code;
        }
    }
}

fn purge_memory_caches_impl(out_stage: *mut i32, out_code: *mut u32) -> i32 {
    write_out(out_stage, out_code, 0, 0);

    const SE_INCREASE_QUOTA: &[u16] = &[
        b'S' as u16,
        b'e' as u16,
        b'I' as u16,
        b'n' as u16,
        b'c' as u16,
        b'r' as u16,
        b'e' as u16,
        b'a' as u16,
        b's' as u16,
        b'e' as u16,
        b'Q' as u16,
        b'u' as u16,
        b'o' as u16,
        b't' as u16,
        b'a' as u16,
        b'P' as u16,
        b'r' as u16,
        b'i' as u16,
        b'v' as u16,
        b'i' as u16,
        b'l' as u16,
        b'e' as u16,
        b'g' as u16,
        b'e' as u16,
        0,
    ];
    const SE_PROFILE_SINGLE_PROCESS: &[u16] = &[
        b'S' as u16,
        b'e' as u16,
        b'P' as u16,
        b'r' as u16,
        b'o' as u16,
        b'f' as u16,
        b'i' as u16,
        b'l' as u16,
        b'e' as u16,
        b'S' as u16,
        b'i' as u16,
        b'n' as u16,
        b'g' as u16,
        b'l' as u16,
        b'e' as u16,
        b'P' as u16,
        b'r' as u16,
        b'o' as u16,
        b'c' as u16,
        b'e' as u16,
        b's' as u16,
        b's' as u16,
        b'P' as u16,
        b'r' as u16,
        b'i' as u16,
        b'v' as u16,
        b'i' as u16,
        b'l' as u16,
        b'e' as u16,
        b'g' as u16,
        b'e' as u16,
        0,
    ];

    if let Err(err) = enable_privilege(SE_INCREASE_QUOTA) {
        write_out(out_stage, out_code, 1, err);
        return 0;
    }

    let info = SystemFileCacheInfo {
        minimum_working_set: usize::MAX,
        maximum_working_set: usize::MAX,
        ..SystemFileCacheInfo::default()
    };
    // SAFETY: `info` je zarovnaná `#[repr(C)]` struktura s přesnou velikostí pro `SystemFileCacheInformation`.
    let status = unsafe {
        NtSetSystemInformation(
            SYSTEM_FILE_CACHE_INFORMATION,
            (&raw const info).cast::<c_void>(),
            size_of::<SystemFileCacheInfo>() as u32,
        )
    };
    if status != 0 {
        write_out(out_stage, out_code, 2, status);
        return 0;
    }

    if let Err(err) = enable_privilege(SE_PROFILE_SINGLE_PROCESS) {
        write_out(out_stage, out_code, 3, err);
        return 0;
    }

    let cmd = MEMORY_PURGE_STANDBY_LIST;
    // SAFETY: `cmd` je 4-bajtový `i32` na zásobníku s přesnou délkou `size_of::<i32>()`.
    let status = unsafe {
        NtSetSystemInformation(
            SYSTEM_MEMORY_LIST_INFORMATION,
            (&raw const cmd).cast::<c_void>(),
            size_of::<i32>() as u32,
        )
    };
    if status != 0 {
        write_out(out_stage, out_code, 4, status);
        return 0;
    }

    1
}

#[no_mangle]
pub extern "C" fn spanky_purge_memory_caches(out_stage: *mut i32, out_code: *mut u32) -> i32 {
    catch_unwind(|| purge_memory_caches_impl(out_stage, out_code)).unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn system_file_cache_info_matches_pointer_width_layout() {
        assert_eq!(size_of::<SystemFileCacheInfo>(), 9 * size_of::<usize>());
    }
}
