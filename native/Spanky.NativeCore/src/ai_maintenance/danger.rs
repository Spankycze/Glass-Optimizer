use super::evidence::{smoothness_fresh, text};
use super::*;
use crate::net_semantics::eq_units_str;

#[allow(clippy::too_many_arguments)]
fn dangerous_after_applying(
    present: u8,
    updated_ticks: i64,
    updated_kind: u8,
    cpu: f64,
    used_ram: f64,
    free_ram: f64,
    state: &[u16],
    disk_busy_present: u8,
    disk_busy: f64,
    disk_latency_present: u8,
    disk_latency: f64,
    core_samples: i32,
    peak_present: u8,
    peak: f64,
    now_ticks: i64,
    now_kind: u8,
) -> bool {
    if present == 0 {
        return true;
    }
    if !smoothness_fresh(updated_ticks, updated_kind, now_ticks, now_kind, 90 * TPS) {
        return true;
    }
    if !eq_units_str(state, "Normal") && !eq_units_str(state, "Gaming") {
        return true;
    }
    if !cpu.is_finite() || !(0.0..75.0).contains(&cpu) {
        return true;
    }
    if !used_ram.is_finite() || !(0.0..=100.0).contains(&used_ram) {
        return true;
    }
    if !free_ram.is_finite() || free_ram < 1.5 {
        return true;
    }
    if used_ram >= 92.0 && free_ram < 4.0 {
        return true;
    }
    if invalid_disk_evidence(
        disk_busy_present,
        disk_busy,
        disk_latency_present,
        disk_latency,
    ) {
        return true;
    }
    if invalid_core_evidence(core_samples, peak_present, peak) {
        return true;
    }
    if core_samples >= 3 {
        return true;
    }
    disk_busy_present != 0
        && (95.0..=100.0).contains(&disk_busy)
        && disk_latency_present != 0
        && disk_latency >= 50.0
}

fn invalid_disk_evidence(
    disk_busy_present: u8,
    disk_busy: f64,
    disk_latency_present: u8,
    disk_latency: f64,
) -> bool {
    (disk_busy_present != 0 && (!disk_busy.is_finite() || !(0.0..=100.0).contains(&disk_busy)))
        || (disk_latency_present != 0 && (!disk_latency.is_finite() || disk_latency < 0.0))
}

fn invalid_core_evidence(core_samples: i32, peak_present: u8, peak: f64) -> bool {
    !(0..=3).contains(&core_samples)
        || (peak_present != 0 && (!peak.is_finite() || !(0.0..=100.0).contains(&peak)))
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_dangerous_after_applying(
    present: u8,
    updated_ticks: i64,
    updated_kind: u8,
    cpu: f64,
    used_ram: f64,
    free_ram: f64,
    state: *const u16,
    disk_busy_present: u8,
    disk_busy: f64,
    disk_latency_present: u8,
    disk_latency: f64,
    core_samples: i32,
    peak_present: u8,
    peak: f64,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    let s = match text(state) {
        Some(s) => s,
        None => return -1,
    };
    i32::from(dangerous_after_applying(
        present,
        updated_ticks,
        updated_kind,
        cpu,
        used_ram,
        free_ram,
        s,
        disk_busy_present,
        disk_busy,
        disk_latency_present,
        disk_latency,
        core_samples,
        peak_present,
        peak,
        now_ticks,
        now_kind,
    ))
}

/// 0 = null, 1 = available MiB written, -1 invalid arguments.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_fresh_available_mib(
    present: u8,
    updated_ticks: i64,
    updated_kind: u8,
    cpu: f64,
    used_ram: f64,
    free_ram: f64,
    state: *const u16,
    game_active: u8,
    disk_busy_present: u8,
    disk_busy: f64,
    disk_latency_present: u8,
    disk_latency: f64,
    core_samples: i32,
    peak_present: u8,
    peak: f64,
    prev_present: u8,
    prev_ticks: i64,
    prev_kind: u8,
    phase_present: u8,
    phase_ticks: i64,
    phase_kind: u8,
    now_ticks: i64,
    now_kind: u8,
    out_mib: *mut f64,
) -> i32 {
    if out_mib.is_null() {
        return -1;
    }
    let s = match text(state) {
        Some(s) => s,
        None => return -1,
    };
    let null = || 0;
    if present == 0 || !eq_units_str(s, "Normal") || game_active != 0 {
        return null();
    }
    if dangerous_after_applying(
        present,
        updated_ticks,
        updated_kind,
        cpu,
        used_ram,
        free_ram,
        s,
        disk_busy_present,
        disk_busy,
        disk_latency_present,
        disk_latency,
        core_samples,
        peak_present,
        peak,
        now_ticks,
        now_kind,
    ) {
        return null();
    }
    if now_kind != KIND_UTC || updated_kind != KIND_UTC {
        return null();
    }
    if prev_present != 0 && prev_kind != KIND_UTC {
        return null();
    }
    if phase_present != 0 && phase_kind != KIND_UTC {
        return null();
    }
    if !free_ram.is_finite() || free_ram <= 0.0 || free_ram > 16384.0 {
        return null();
    }
    if !smoothness_fresh(updated_ticks, updated_kind, now_ticks, now_kind, 45 * TPS) {
        return null();
    }
    if prev_present != 0 && (prev_ticks > now_ticks || updated_ticks - prev_ticks < 15 * TPS) {
        return null();
    }
    if updated_ticks > now_ticks {
        return null();
    }
    if phase_present != 0 && (phase_ticks > now_ticks || updated_ticks <= phase_ticks) {
        return null();
    }
    *out_mib = free_ram * 1024.0;
    1
}
