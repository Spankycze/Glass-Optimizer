//! What the machine is doing: workload classification from the foreground and
//! top-CPU process names, plus the bundled workload predicates.

use super::{
    allows_automation, valid_workload, MAX_NAME_UNITS, WL_BACKGROUND, WL_GAME, WL_IDLE,
    WL_INTERACTIVE, WL_UNKNOWN,
};
use crate::net_semantics::{
    borrow_utf16_capped, fold_unit, is_cs_whitespace_unit, ordinal_eq_units,
};

fn normalize_process_units(s: &[u16]) -> &[u16] {
    let start = s
        .iter()
        .position(|&unit| !is_cs_whitespace_unit(unit))
        .unwrap_or(s.len());
    let end = s
        .iter()
        .rposition(|&unit| !is_cs_whitespace_unit(unit))
        .map_or(start, |index| index + 1);
    let trimmed = &s[start..end];
    let n = trimmed.len();
    if n >= 4
        && trimmed[n - 4] == b'.' as u16
        && fold_unit(trimmed[n - 3]) == b'E' as u16
        && fold_unit(trimmed[n - 2]) == b'X' as u16
        && fold_unit(trimmed[n - 1]) == b'E' as u16
    {
        &trimmed[..n - 4]
    } else {
        trimmed
    }
}

/// AiWorkloadContextPolicy.Classify. Returns the workload ordinal, or -1 for
/// invalid arguments. A null process pointer means "no process" (empty).
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_classify_workload(
    game_active: u8,
    real_idle: u8,
    foreground: *const u16,
    top_cpu_process: *const u16,
    top_cpu_percent: f64,
    total_load_percent: f64,
) -> i32 {
    if game_active != 0 {
        return WL_GAME;
    }
    if real_idle != 0 {
        return WL_IDLE;
    }
    if !top_cpu_percent.is_finite()
        || !(0.0..=100.0).contains(&top_cpu_percent)
        || !total_load_percent.is_finite()
        || !(0.0..=100.0).contains(&total_load_percent)
    {
        return WL_UNKNOWN;
    }
    let foreground_units = if foreground.is_null() {
        &[][..]
    } else {
        match borrow_utf16_capped(foreground, MAX_NAME_UNITS) {
            Some(units) => units,
            None => return -1,
        }
    };
    let top_units = if top_cpu_process.is_null() {
        &[][..]
    } else {
        match borrow_utf16_capped(top_cpu_process, MAX_NAME_UNITS) {
            Some(units) => units,
            None => return -1,
        }
    };
    let fg = normalize_process_units(foreground_units);
    let top = normalize_process_units(top_units);
    let load = total_load_percent.clamp(0.0, 100.0);
    let top_load = top_cpu_percent.clamp(0.0, 100.0);
    if fg.is_empty() {
        return WL_UNKNOWN;
    }
    // Process-name identity uses the exact .NET OrdinalIgnoreCase fold.
    if !top.is_empty() && ordinal_eq_units(fg, top) {
        return WL_INTERACTIVE;
    }
    let background_dominates =
        !top.is_empty() && !ordinal_eq_units(fg, top) && top_load >= f64::max(3.0, load * 0.45);
    if background_dominates {
        WL_BACKGROUND
    } else {
        WL_INTERACTIVE
    }
}

/// Bundled workload predicates. bit0 RequiresConservativePerformanceThreshold,
/// bit1 AllowsBackgroundAutomation, bit2 IsInteractionSensitive. -1 invalid.
#[no_mangle]
pub extern "C" fn spanky_ai_workload_flags(workload: i32) -> i32 {
    if !valid_workload(workload) {
        return -1;
    }
    let mut flags = 0;
    if workload == WL_BACKGROUND || workload == WL_IDLE {
        flags |= 1;
    }
    if allows_automation(workload) {
        flags |= 2;
    }
    if workload == WL_INTERACTIVE || workload == WL_GAME || workload == WL_UNKNOWN {
        flags |= 4;
    }
    flags
}
