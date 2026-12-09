use super::*;
use crate::net_semantics::{
    borrow_utf16_capped, fold_unit, is_cs_whitespace_unit, ordinal_eq_units,
};

pub(crate) fn valid_workload(w: i32) -> bool {
    (WL_UNKNOWN..=WL_GAME).contains(&w)
}

pub(crate) fn allows_automation(w: i32) -> bool {
    w == WL_IDLE || w == WL_BACKGROUND
}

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

pub(crate) fn median_sorted(values: &mut [f64]) -> f64 {
    values.sort_by(|a, b| a.partial_cmp(b).unwrap_or(std::cmp::Ordering::Equal));
    let n = values.len();
    if n.is_multiple_of(2) {
        (values[n / 2 - 1] + values[n / 2]) / 2.0
    } else {
        values[n / 2]
    }
}

pub(crate) fn observation_window_valid(stamps: &[i64]) -> bool {
    let observed = stamps[stamps.len() - 1] - stamps[0];
    if !(MIN_WINDOW..=MAX_WINDOW).contains(&observed) {
        return false;
    }
    stamps
        .windows(2)
        .all(|pair| (MIN_SAMPLE_GAP..=MAX_SAMPLE_GAP).contains(&(pair[1] - pair[0])))
}

pub(crate) unsafe fn sample_arrays_valid(
    ticks: *const i64,
    kinds: *const u8,
    loads: *const f64,
    count: u32,
) -> bool {
    if count > MAX_SAMPLES {
        return false;
    }
    if count == 0 {
        return true;
    }
    !ticks.is_null() && !kinds.is_null() && !loads.is_null()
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
    if !classify_telemetry_valid(top_cpu_percent, total_load_percent) {
        return WL_UNKNOWN;
    }
    let Some(foreground_units) = classify_process_units(foreground) else {
        return -1;
    };
    let Some(top_units) = classify_process_units(top_cpu_process) else {
        return -1;
    };
    classify_from_processes(
        foreground_units,
        top_units,
        top_cpu_percent,
        total_load_percent,
    )
}

fn classify_telemetry_valid(top_cpu_percent: f64, total_load_percent: f64) -> bool {
    top_cpu_percent.is_finite()
        && (0.0..=100.0).contains(&top_cpu_percent)
        && total_load_percent.is_finite()
        && (0.0..=100.0).contains(&total_load_percent)
}

/// A null pointer means "no process"; an unreadable name stays an argument
/// error, which is why this cannot just fall back to an empty slice.
unsafe fn classify_process_units<'a>(pointer: *const u16) -> Option<&'a [u16]> {
    if pointer.is_null() {
        return Some(&[]);
    }
    borrow_utf16_capped(pointer, MAX_NAME_UNITS)
}

fn classify_from_processes(
    foreground: &[u16],
    top_cpu: &[u16],
    top_cpu_percent: f64,
    total_load_percent: f64,
) -> i32 {
    let foreground = normalize_process_units(foreground);
    let top = normalize_process_units(top_cpu);
    if foreground.is_empty() {
        return WL_UNKNOWN;
    }
    // Process-name identity uses the exact .NET OrdinalIgnoreCase fold.
    if !top.is_empty() && ordinal_eq_units(foreground, top) {
        return WL_INTERACTIVE;
    }
    if background_dominates(foreground, top, top_cpu_percent, total_load_percent) {
        return WL_BACKGROUND;
    }
    WL_INTERACTIVE
}

fn background_dominates(
    foreground: &[u16],
    top: &[u16],
    top_cpu_percent: f64,
    total_load_percent: f64,
) -> bool {
    let load = total_load_percent.clamp(0.0, 100.0);
    let top_load = top_cpu_percent.clamp(0.0, 100.0);
    !top.is_empty() && !ordinal_eq_units(foreground, top) && top_load >= f64::max(3.0, load * 0.45)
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
