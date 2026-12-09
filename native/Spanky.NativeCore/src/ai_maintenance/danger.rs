use super::evidence::{smoothness_fresh, text};
use super::*;
use crate::net_semantics::eq_units_str;

struct DangerSample<'a> {
    present: u8,
    updated_ticks: i64,
    updated_kind: u8,
    cpu: f64,
    used_ram: f64,
    free_ram: f64,
    state: &'a [u16],
    disk_busy_present: u8,
    disk_busy: f64,
    disk_latency_present: u8,
    disk_latency: f64,
    core_samples: i32,
    peak_present: u8,
    peak: f64,
    now_ticks: i64,
    now_kind: u8,
}

fn cpu_evidence_valid(cpu: f64) -> bool {
    cpu.is_finite() && (0.0..75.0).contains(&cpu)
}

fn ram_evidence_valid(used_ram: f64, free_ram: f64) -> bool {
    if !used_ram.is_finite() || !(0.0..=100.0).contains(&used_ram) {
        return false;
    }
    if !free_ram.is_finite() || free_ram < 1.5 {
        return false;
    }
    used_ram < 92.0 || free_ram >= 4.0
}

fn load_evidence_valid(sample: &DangerSample<'_>) -> bool {
    sample.present != 0
        && smoothness_fresh(
            sample.updated_ticks,
            sample.updated_kind,
            sample.now_ticks,
            sample.now_kind,
            90 * TPS,
        )
        && (eq_units_str(sample.state, "Normal") || eq_units_str(sample.state, "Gaming"))
        && cpu_evidence_valid(sample.cpu)
        && ram_evidence_valid(sample.used_ram, sample.free_ram)
}

fn disk_evidence_valid(sample: &DangerSample<'_>) -> bool {
    !invalid_disk_evidence(
        sample.disk_busy_present,
        sample.disk_busy,
        sample.disk_latency_present,
        sample.disk_latency,
    )
}

fn core_evidence_valid(sample: &DangerSample<'_>) -> bool {
    !invalid_core_evidence(sample.core_samples, sample.peak_present, sample.peak)
        && sample.core_samples < 3
}

fn disk_saturated(sample: &DangerSample<'_>) -> bool {
    sample.disk_busy_present != 0
        && (95.0..=100.0).contains(&sample.disk_busy)
        && sample.disk_latency_present != 0
        && sample.disk_latency >= 50.0
}

fn dangerous_sample(sample: &DangerSample<'_>) -> bool {
    if !load_evidence_valid(sample) {
        return true;
    }
    if !disk_evidence_valid(sample) {
        return true;
    }
    if !core_evidence_valid(sample) {
        return true;
    }
    disk_saturated(sample)
}

#[allow(clippy::too_many_arguments)]
pub(super) fn dangerous_after_applying(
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
    dangerous_sample(&DangerSample {
        present,
        updated_ticks,
        updated_kind,
        cpu,
        used_ram,
        free_ram,
        state,
        disk_busy_present,
        disk_busy,
        disk_latency_present,
        disk_latency,
        core_samples,
        peak_present,
        peak,
        now_ticks,
        now_kind,
    })
}

pub(super) fn invalid_disk_evidence(
    disk_busy_present: u8,
    disk_busy: f64,
    disk_latency_present: u8,
    disk_latency: f64,
) -> bool {
    (disk_busy_present != 0 && (!disk_busy.is_finite() || !(0.0..=100.0).contains(&disk_busy)))
        || (disk_latency_present != 0 && (!disk_latency.is_finite() || disk_latency < 0.0))
}

pub(super) fn invalid_core_evidence(core_samples: i32, peak_present: u8, peak: f64) -> bool {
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

pub(super) fn fresh_identity_valid(state: &[u16], present: u8, game_active: u8) -> bool {
    present != 0 && eq_units_str(state, "Normal") && game_active == 0
}

pub(super) fn fresh_clock_kinds_valid(
    updated_kind: u8,
    now_kind: u8,
    prev_present: u8,
    prev_kind: u8,
    phase_present: u8,
    phase_kind: u8,
) -> bool {
    if now_kind != KIND_UTC || updated_kind != KIND_UTC {
        return false;
    }
    if prev_present != 0 && prev_kind != KIND_UTC {
        return false;
    }
    phase_present == 0 || phase_kind == KIND_UTC
}

pub(super) fn fresh_free_ram_valid(free_ram: f64) -> bool {
    free_ram.is_finite() && free_ram > 0.0 && free_ram <= 16384.0
}

pub(super) fn fresh_stamp_window_valid(
    prev_present: u8,
    prev_ticks: i64,
    updated_ticks: i64,
    phase_present: u8,
    phase_ticks: i64,
    now_ticks: i64,
) -> bool {
    if updated_ticks > now_ticks {
        return false;
    }
    if prev_present != 0 && (prev_ticks > now_ticks || updated_ticks - prev_ticks < 15 * TPS) {
        return false;
    }
    phase_present == 0 || (phase_ticks <= now_ticks && updated_ticks > phase_ticks)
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
    let Some(s) = text(state) else {
        return -1;
    };
    if !fresh_identity_valid(s, present, game_active) {
        return 0;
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
        return 0;
    }
    if !fresh_clock_kinds_valid(
        updated_kind,
        now_kind,
        prev_present,
        prev_kind,
        phase_present,
        phase_kind,
    ) {
        return 0;
    }
    if !fresh_free_ram_valid(free_ram) {
        return 0;
    }
    if !smoothness_fresh(updated_ticks, updated_kind, now_ticks, now_kind, 45 * TPS) {
        return 0;
    }
    if !fresh_stamp_window_valid(
        prev_present,
        prev_ticks,
        updated_ticks,
        phase_present,
        phase_ticks,
        now_ticks,
    ) {
        return 0;
    }
    *out_mib = free_ram * 1024.0;
    1
}

// ---------------------------------------------------------------------------
// Measured A/B/A health summary
// ---------------------------------------------------------------------------
