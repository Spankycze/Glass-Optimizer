use std::ffi::c_void;

use windows::core::{PCWSTR, PWSTR};
use windows::Win32::Foundation::{CloseHandle, GetLastError, HANDLE};
use windows::Win32::Security::{
    DuplicateTokenEx, SecurityImpersonation, TokenPrimary, TOKEN_ASSIGN_PRIMARY,
    TOKEN_DUPLICATE, TOKEN_QUERY,
};
use windows::Win32::System::Diagnostics::ToolHelp::{
    CreateToolhelp32Snapshot, Process32FirstW, Process32NextW, PROCESSENTRY32W,
    TH32CS_SNAPPROCESS,
};
use windows::Win32::System::Threading::{
    GetCurrentProcessId, OpenProcess, OpenProcessToken, CREATE_NO_WINDOW,
    PROCESS_QUERY_LIMITED_INFORMATION,
};

use crate::read_bounded_utf16_units;

const MAX_PATH_UNITS: usize = 32767;
const MAXIMUM_ALLOWED: u32 = 0x0200_0000;
const LOGON_WITH_PROFILE: u32 = 0x0000_0001;
const ERROR_NOT_FOUND: i32 = 1168;

#[repr(C)]
struct RawStartupInfoW {
    cb: u32,
    lp_reserved: *mut u16,
    lp_desktop: *mut u16,
    lp_title: *mut u16,
    dw_x: u32,
    dw_y: u32,
    dw_x_size: u32,
    dw_y_size: u32,
    dw_x_count_chars: u32,
    dw_y_count_chars: u32,
    dw_fill_attribute: u32,
    dw_flags: u32,
    w_show_window: u16,
    cb_reserved2: u16,
    lp_reserved2: *mut u8,
    h_std_input: isize,
    h_std_output: isize,
    h_std_error: isize,
}

#[repr(C)]
struct RawProcessInformation {
    h_process: isize,
    h_thread: isize,
    dw_process_id: u32,
    dw_thread_id: u32,
}

#[link(name = "kernel32")]
extern "system" {
    fn ProcessIdToSessionId(process_id: u32, session_id: *mut u32) -> i32;
}

#[link(name = "advapi32")]
extern "system" {
    fn CreateProcessWithTokenW(
        h_token: isize,
        dw_logon_flags: u32,
        lp_application_name: *const u16,
        lp_command_line: *mut u16,
        dw_creation_flags: u32,
        lp_environment: *const c_void,
        lp_current_directory: *const u16,
        lp_startup_info: *const RawStartupInfoW,
        lp_process_information: *mut RawProcessInformation,
    ) -> i32;
}

struct HandleGuard(HANDLE);

impl HandleGuard {
    fn new(handle: HANDLE) -> Self {
        Self(handle)
    }

    fn raw(&self) -> HANDLE {
        self.0
    }
}

impl Drop for HandleGuard {
    fn drop(&mut self) {
        if !self.0.is_invalid() {
            // SAFETY: The guard exclusively owns this kernel handle.
            let _ = unsafe { CloseHandle(self.0) };
        }
    }
}

fn last_win32_error() -> i32 {
    // SAFETY: GetLastError reads thread-local error state with no pointer preconditions.
    unsafe { GetLastError().0 as i32 }
}

fn is_explorer_name(exe_name: &[u16]) -> bool {
    const TARGET: &[u8] = b"explorer.exe";
    let len = exe_name
        .iter()
        .position(|&unit| unit == 0)
        .unwrap_or(exe_name.len());
    if len != TARGET.len() {
        return false;
    }
    exe_name[..len]
        .iter()
        .zip(TARGET.iter())
        .all(|(&unit, &expected)| unit < 128 && (unit as u8).to_ascii_lowercase() == expected)
}

fn find_explorer_pid_in_session(target_session: u32) -> Result<Option<u32>, i32> {
    // SAFETY: TH32CS_SNAPPROCESS requires no process id.
    let snapshot = match unsafe { CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0) } {
        Ok(handle) if !handle.is_invalid() => HandleGuard::new(handle),
        _ => return Err(last_win32_error()),
    };

    let mut entry = PROCESSENTRY32W {
        dwSize: std::mem::size_of::<PROCESSENTRY32W>() as u32,
        ..Default::default()
    };

    // SAFETY: `entry.dwSize` is initialized and `snapshot` is a valid ToolHelp handle.
    if unsafe { Process32FirstW(snapshot.raw(), &mut entry) }.is_err() {
        return Ok(None);
    }

    loop {
        if is_explorer_name(&entry.szExeFile) {
            let mut session_id = 0u32;
            // SAFETY: `session_id` is a valid writable u32 pointer.
            if unsafe { ProcessIdToSessionId(entry.th32ProcessID, &mut session_id) } != 0
                && session_id == target_session
            {
                return Ok(Some(entry.th32ProcessID));
            }
        }
        // SAFETY: `entry` remains initialized with `dwSize` across iterations.
        if unsafe { Process32NextW(snapshot.raw(), &mut entry) }.is_err() {
            break;
        }
    }
    Ok(None)
}

fn launch_unelevated_inner(
    application: &[u16],
    command_line: &[u16],
    working_directory: Option<&[u16]>,
) -> Result<(isize, u32), i32> {
    let mut current_session = 0u32;
    // SAFETY: GetCurrentProcessId / ProcessIdToSessionId take no external pointers.
    if unsafe { ProcessIdToSessionId(GetCurrentProcessId(), &mut current_session) } == 0 {
        return Err(last_win32_error());
    }

    let Some(explorer_pid) = find_explorer_pid_in_session(current_session)? else {
        return Err(ERROR_NOT_FOUND);
    };

    // SAFETY: `explorer_pid` came from the live process snapshot.
    let explorer_proc = match unsafe {
        OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, explorer_pid)
    } {
        Ok(handle) if !handle.is_invalid() => HandleGuard::new(handle),
        _ => return Err(last_win32_error()),
    };

    let mut raw_source_token = HANDLE::default();
    // SAFETY: `explorer_proc` is a valid process handle and `raw_source_token` is writable.
    if unsafe {
        OpenProcessToken(
            explorer_proc.raw(),
            TOKEN_QUERY | TOKEN_DUPLICATE | TOKEN_ASSIGN_PRIMARY,
            &mut raw_source_token,
        )
    }
    .is_err()
        || raw_source_token.is_invalid()
    {
        return Err(last_win32_error());
    }
    let source_token = HandleGuard::new(raw_source_token);

    let mut raw_user_token = HANDLE::default();
    // SAFETY: `source_token` is valid and `raw_user_token` is writable.
    if unsafe {
        DuplicateTokenEx(
            source_token.raw(),
            windows::Win32::Security::TOKEN_ACCESS_MASK(MAXIMUM_ALLOWED),
            None,
            SecurityImpersonation,
            TokenPrimary,
            &mut raw_user_token,
        )
    }
    .is_err()
        || raw_user_token.is_invalid()
    {
        return Err(last_win32_error());
    }
    let user_token = HandleGuard::new(raw_user_token);

    let mut app_nul = Vec::with_capacity(application.len() + 1);
    app_nul.extend_from_slice(application);
    app_nul.push(0);

    // CreateProcessWithTokenW may mutate the command-line buffer in place.
    let mut cmd_nul = Vec::with_capacity(command_line.len() + 1);
    cmd_nul.extend_from_slice(command_line);
    cmd_nul.push(0);

    let wd_nul = working_directory.map(|wd| {
        let mut buf = Vec::with_capacity(wd.len() + 1);
        buf.extend_from_slice(wd);
        buf.push(0);
        buf
    });
    let wd_ptr = wd_nul
        .as_ref()
        .map_or(std::ptr::null(), |buf| buf.as_ptr());

    let startup = RawStartupInfoW {
        cb: std::mem::size_of::<RawStartupInfoW>() as u32,
        lp_reserved: std::ptr::null_mut(),
        lp_desktop: std::ptr::null_mut(),
        lp_title: std::ptr::null_mut(),
        dw_x: 0,
        dw_y: 0,
        dw_x_size: 0,
        dw_y_size: 0,
        dw_x_count_chars: 0,
        dw_y_count_chars: 0,
        dw_fill_attribute: 0,
        dw_flags: 0,
        w_show_window: 0,
        cb_reserved2: 0,
        lp_reserved2: std::ptr::null_mut(),
        h_std_input: 0,
        h_std_output: 0,
        h_std_error: 0,
    };
    let mut info = RawProcessInformation {
        h_process: 0,
        h_thread: 0,
        dw_process_id: 0,
        dw_thread_id: 0,
    };

    // Keep PWSTR/PCWSTR imports referenced cleanly while calling advapi32 directly.
    let _ = (PCWSTR::null(), PWSTR::null());

    // SAFETY: All UTF-16 buffers are NUL-terminated and live for the entire Win32 call.
    let created = unsafe {
        CreateProcessWithTokenW(
            user_token.raw().0 as isize,
            LOGON_WITH_PROFILE,
            app_nul.as_ptr(),
            cmd_nul.as_mut_ptr(),
            CREATE_NO_WINDOW.0,
            std::ptr::null(),
            wd_ptr,
            &startup,
            &mut info,
        )
    };
    if created == 0 {
        return Err(last_win32_error());
    }

    if info.h_thread != 0 && info.h_thread != -1 {
        // SAFETY: `info.h_thread` was returned by CreateProcessWithTokenW and is not needed by the caller.
        let _ = unsafe { CloseHandle(HANDLE(info.h_thread as *mut c_void)) };
    }
    Ok((info.h_process, info.dw_process_id))
}

/// Launches a child process using the interactive user's `explorer.exe` token.
/// Returns `1` on success (writes `out_process_handle` & `out_process_id`; caller owns handle),
/// `0` on Win32 error (writes `*out_error`, or `1168` if explorer.exe is missing),
/// `-1` on invalid arguments.
///
/// # Safety
/// Pointer parameters must be valid NUL-terminated UTF-16 strings or writable output pointers.
#[no_mangle]
pub unsafe extern "C" fn spanky_launch_unelevated_cmd(
    application: *const u16,
    command_line: *const u16,
    working_directory: *const u16,
    out_process_handle: *mut isize,
    out_process_id: *mut u32,
    out_error: *mut i32,
) -> i32 {
    std::panic::catch_unwind(|| {
        if !out_process_handle.is_null() {
            *out_process_handle = 0;
        }
        if !out_process_id.is_null() {
            *out_process_id = 0;
        }
        if !out_error.is_null() {
            *out_error = 0;
        }
        if out_process_handle.is_null() || out_process_id.is_null() {
            return -1;
        }
        let Some(app_units) = read_bounded_utf16_units(application, MAX_PATH_UNITS) else {
            return -1;
        };
        let Some(cmd_units) = read_bounded_utf16_units(command_line, MAX_PATH_UNITS) else {
            return -1;
        };
        if app_units.is_empty() || cmd_units.is_empty() {
            return -1;
        }
        let wd_units = if working_directory.is_null() {
            None
        } else {
            let Some(units) = read_bounded_utf16_units(working_directory, MAX_PATH_UNITS) else {
                return -1;
            };
            if units.is_empty() {
                None
            } else {
                Some(units)
            }
        };

        match launch_unelevated_inner(&app_units, &cmd_units, wd_units.as_deref()) {
            Ok((handle, pid)) => {
                *out_process_handle = handle;
                *out_process_id = pid;
                1
            }
            Err(code) => {
                if !out_error.is_null() {
                    *out_error = code;
                }
                0
            }
        }
    })
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn explorer_name_matching_is_ascii_case_insensitive() {
        let lower: Vec<u16> = "explorer.exe\0".encode_utf16().collect();
        let mixed: Vec<u16> = "ExPlOrEr.ExE\0".encode_utf16().collect();
        let other: Vec<u16> = "explorer2.exe\0".encode_utf16().collect();
        assert!(is_explorer_name(&lower));
        assert!(is_explorer_name(&mixed));
        assert!(!is_explorer_name(&other));
    }

    #[test]
    fn impossible_session_finds_no_explorer() {
        let found = find_explorer_pid_in_session(u32::MAX - 1).expect("snapshot succeeds");
        assert_eq!(found, None);
    }

    #[test]
    fn launch_rejects_invalid_arguments_without_spawning() {
        let mut handle = 123isize;
        let mut pid = 456u32;
        let mut err = 789i32;
        let cmd: Vec<u16> = "cmd.exe\0".encode_utf16().collect();

        assert_eq!(
            unsafe {
                spanky_launch_unelevated_cmd(
                    std::ptr::null(),
                    cmd.as_ptr(),
                    std::ptr::null(),
                    &mut handle,
                    &mut pid,
                    &mut err,
                )
            },
            -1
        );
        assert_eq!(handle, 0);
        assert_eq!(pid, 0);
        assert_eq!(err, 0);

        let empty = [0u16];
        assert_eq!(
            unsafe {
                spanky_launch_unelevated_cmd(
                    empty.as_ptr(),
                    cmd.as_ptr(),
                    std::ptr::null(),
                    &mut handle,
                    &mut pid,
                    &mut err,
                )
            },
            -1
        );
        assert_eq!(
            unsafe {
                spanky_launch_unelevated_cmd(
                    cmd.as_ptr(),
                    cmd.as_ptr(),
                    std::ptr::null(),
                    std::ptr::null_mut(),
                    &mut pid,
                    &mut err,
                )
            },
            -1
        );
    }
}
