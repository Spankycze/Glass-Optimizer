//! AI evidence gates (NativeCore-only, fail-closed).
//!
//! Pure input-idle, foreground-comparability and managed-task restore gates
//! ported 1:1 from the managed policies. Win32 tick acquisition, process
//! enumeration and task state remain in C#. Without the core every gate reports
//! false (no confirmed idle, no comparable workload, no AI restore demand).

use crate::net_semantics::{borrow_utf16_capped, ordinal_eq_units_str, units_are_blank};

// 24h in milliseconds; the largest trusted Win32 last-input idle delta.
const MAX_TRUSTED_IDLE_MS: u32 = 24 * 60 * 60 * 1000;
const MAX_TEXT_UNITS: usize = 256;

#[no_mangle]
pub extern "C" fn spanky_ai_input_idle_is_confirmed(
    now_tick: u32,
    last_input_tick: u32,
    threshold_ms: f64,
) -> i32 {
    if last_input_tick == 0
        || threshold_ms <= 0.0
        || !threshold_ms.is_finite()
        || threshold_ms > MAX_TRUSTED_IDLE_MS as f64
    {
        return 0;
    }
    // `GetLastInputInfo` reports `dwTime` as a 32-bit tick counter on every
    // Windows edition - x86 and x64 alike - so it wraps after roughly 49.7 days
    // of uptime. The subtraction is deliberately wrapping to stay correct across
    // that counter wrap; the 24h ceiling is what stops an ambiguous huge delta
    // from being read as proof the user left.
    let elapsed = now_tick.wrapping_sub(last_input_tick);
    i32::from(elapsed <= MAX_TRUSTED_IDLE_MS && elapsed as f64 >= threshold_ms)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_epp_foreground_is_comparable(
    before_handle: i64,
    before_pid: i32,
    after_handle: i64,
    after_pid: i32,
    native_process_found: u8,
    process_name: *const u16,
    cpu_percent: f64,
) -> i32 {
    let name_ok = match borrow_utf16_capped(process_name, MAX_TEXT_UNITS) {
        Some(name) => !units_are_blank(name),
        None => false,
    };
    i32::from(
        before_handle != 0
            && before_pid > 0
            && before_handle == after_handle
            && before_pid == after_pid
            && native_process_found != 0
            && name_ok
            && cpu_percent.is_finite()
            && (0.1..=100.0).contains(&cpu_percent),
    )
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_managed_task_requires_restore(
    kind: *const u16,
    managed: u8,
    sleeping: u8,
    original_task_enabled_true: u8,
    task_enabled: u8,
    task_running: u8,
) -> i32 {
    let kind_is_task = match borrow_utf16_capped(kind, MAX_TEXT_UNITS) {
        Some(kind) => ordinal_eq_units_str(kind, "task"),
        None => false,
    };
    i32::from(
        kind_is_task
            && managed != 0
            && sleeping != 0
            && original_task_enabled_true != 0
            && task_enabled == 0
            && task_running != 0,
    )
}
