//! Process CPU, handles, working set, system times, foreground window and the session policy.

use windows::Win32::UI::Input::KeyboardAndMouse::GetLastInputInfo;
use windows::Win32::UI::Input::KeyboardAndMouse::LASTINPUTINFO;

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
