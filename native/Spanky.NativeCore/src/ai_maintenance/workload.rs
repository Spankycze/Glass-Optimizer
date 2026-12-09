use super::evidence::{smoothness_fresh, text, trim_units, valid_cpu_load};
use super::*;
use crate::net_semantics::{ordinal_eq_units_str, units_are_blank};

pub(super) fn parse_workload_enum(s: &[u16]) -> Option<i32> {
    if s.is_empty() {
        return None;
    }
    let mut result = 0i32;
    for part in s.split(|&unit| unit == u16::from(b',')) {
        let p = trim_units(part);
        if p.is_empty() {
            return None;
        }
        let named = if ordinal_eq_units_str(p, "Unknown") {
            Some(0)
        } else if ordinal_eq_units_str(p, "Idle") {
            Some(1)
        } else if ordinal_eq_units_str(p, "Background") {
            Some(2)
        } else if ordinal_eq_units_str(p, "Interactive") {
            Some(3)
        } else if ordinal_eq_units_str(p, "Game") {
            Some(4)
        } else {
            None
        };
        let value = match named {
            Some(v) => v,
            None => {
                let (neg, digits) = match p.first().copied() {
                    Some(unit) if unit == u16::from(b'+') => (false, &p[1..]),
                    Some(unit) if unit == u16::from(b'-') => (true, &p[1..]),
                    _ => (false, p),
                };
                if digits.is_empty()
                    || !digits
                        .iter()
                        .all(|&unit| (u16::from(b'0')..=u16::from(b'9')).contains(&unit))
                {
                    return None;
                }
                let mut acc: i64 = 0;
                for &unit in digits {
                    acc = acc * 10 + i64::from(unit - u16::from(b'0'));
                    if acc > 2_147_483_648 {
                        return None;
                    }
                }
                let signed = if neg { -acc } else { acc };
                if signed < i32::MIN as i64 || signed > i32::MAX as i64 {
                    return None;
                }
                signed as i32
            }
        };
        result |= value;
    }
    Some(result)
}

struct WorkloadForeground<'a> {
    real_idle: u8,
    load_percent: f64,
    status_real_idle: u8,
    foreground_pid: i32,
    foreground_hwnd: i64,
    foreground_process: &'a [u16],
    top_cpu_percent: f64,
    cpu_observed_ticks: i64,
    cpu_observed_kind: u8,
    now_ticks: i64,
    now_kind: u8,
}

fn workload_status_fresh(
    status_present: u8,
    updated_ticks: i64,
    updated_kind: u8,
    now_ticks: i64,
    now_kind: u8,
) -> bool {
    status_present != 0
        && updated_ticks != 0
        && updated_kind == KIND_UTC
        && now_kind == KIND_UTC
        && updated_ticks <= now_ticks + 5 * TPS
        && now_ticks >= updated_ticks
        && now_ticks - updated_ticks <= 20 * TPS
}

fn workload_fallback(real_idle: u8, load_percent: f64) -> i32 {
    if real_idle != 0 && load_percent.is_finite() && load_percent <= 3.0 {
        1
    } else {
        0
    }
}

fn workload_foreground_interactive(fg: &WorkloadForeground<'_>) -> bool {
    fg.real_idle == 0
        && valid_cpu_load(fg.load_percent)
        && fg.status_real_idle == 0
        && fg.foreground_pid > 0
        && fg.foreground_hwnd != 0
        && !units_are_blank(fg.foreground_process)
        && valid_cpu_load(fg.top_cpu_percent)
        && smoothness_fresh(
            fg.cpu_observed_ticks,
            fg.cpu_observed_kind,
            fg.now_ticks,
            fg.now_kind,
            15 * TPS,
        )
}

fn workload_fresh_resolution(
    wl: &[u16],
    game_active: u8,
    fg: &WorkloadForeground<'_>,
) -> Option<i32> {
    if game_active != 0 {
        return Some(4);
    }
    if let Some(parsed) = parse_workload_enum(wl) {
        if parsed != 0 {
            return Some(parsed);
        }
    }
    if workload_foreground_interactive(fg) {
        return Some(3);
    }
    None
}

/// Writes the resolved workload ordinal (any parsed enum value, including
/// undefined combinations). 0 success, -1 invalid arguments.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_workload_resolve(
    status_present: u8,
    updated_ticks: i64,
    updated_kind: u8,
    game_active: u8,
    workload: *const u16,
    status_real_idle: u8,
    foreground_pid: i32,
    foreground_hwnd: i64,
    foreground_process: *const u16,
    top_cpu_percent: f64,
    cpu_observed_ticks: i64,
    cpu_observed_kind: u8,
    real_idle: u8,
    load_percent: f64,
    now_ticks: i64,
    now_kind: u8,
    out_workload: *mut i32,
) -> i32 {
    if out_workload.is_null() {
        return -1;
    }
    let Some(wl) = text(workload) else {
        return -1;
    };
    let Some(fg_text) = text(foreground_process) else {
        return -1;
    };
    let fallback = workload_fallback(real_idle, load_percent);
    if workload_status_fresh(
        status_present,
        updated_ticks,
        updated_kind,
        now_ticks,
        now_kind,
    ) {
        let fg = WorkloadForeground {
            real_idle,
            load_percent,
            status_real_idle,
            foreground_pid,
            foreground_hwnd,
            foreground_process: fg_text,
            top_cpu_percent,
            cpu_observed_ticks,
            cpu_observed_kind,
            now_ticks,
            now_kind,
        };
        if let Some(resolved) = workload_fresh_resolution(wl, game_active, &fg) {
            *out_workload = resolved;
            return 0;
        }
    }
    *out_workload = fallback;
    0
}
