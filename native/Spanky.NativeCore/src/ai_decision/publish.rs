use super::workload::{allows_automation, valid_workload};
use super::*;
use crate::net_semantics::{borrow_utf16_capped, ordinal_eq_units_str, units_are_blank};

/// AiSharedDecisionContextService.IsPublishedSnapshotEligible.
#[no_mangle]
pub extern "C" fn spanky_ai_published_eligible(
    workload: i32,
    confidence: i32,
    real_idle: u8,
    game_active: u8,
    load_percent: f64,
    self_pressure: f64,
) -> i32 {
    if !valid_workload(workload) {
        return -1;
    }
    let eligible = (72..=100).contains(&confidence)
        && real_idle != 0
        && game_active == 0
        && load_percent.is_finite()
        && (0.0..70.0).contains(&load_percent)
        && self_pressure.is_finite()
        && (0.0..1.15).contains(&self_pressure)
        && allows_automation(workload);
    i32::from(eligible)
}

/// AiCurrentSelfHealthEvidencePolicy.HasTrustedOverheadSample. The managed
/// original compares DateTime ticks without checking Kind; preserved here.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_trusted_overhead(
    health_present: u8,
    enabled: u8,
    health_ticks: i64,
    now_ticks: i64,
    process_cpu_percent: f64,
    working_set_mb: f64,
    managed_memory_mb: f64,
    pressure_score: f64,
    threads: i32,
    handles: i32,
    maintenance_interval_seconds: i32,
    state: *const u16,
) -> i32 {
    if health_present == 0 || enabled == 0 {
        return 0;
    }
    if !trusted_overhead_window_ok(health_ticks, now_ticks) {
        return 0;
    }
    if !trusted_overhead_measurements_ok(
        process_cpu_percent,
        working_set_mb,
        managed_memory_mb,
        pressure_score,
    ) {
        return 0;
    }
    if !trusted_overhead_shape_ok(threads, handles, maintenance_interval_seconds) {
        return 0;
    }
    i32::from(trusted_overhead_state_ok(state))
}

fn trusted_overhead_window_ok(health_ticks: i64, now_ticks: i64) -> bool {
    health_ticks <= now_ticks && now_ticks - health_ticks <= 300 * TICKS_PER_SECOND
}

fn trusted_overhead_measurements_ok(
    process_cpu_percent: f64,
    working_set_mb: f64,
    managed_memory_mb: f64,
    pressure_score: f64,
) -> bool {
    process_cpu_percent.is_finite()
        && (0.0..=100.0).contains(&process_cpu_percent)
        && working_set_mb.is_finite()
        && working_set_mb >= 0.0
        && managed_memory_mb.is_finite()
        && managed_memory_mb >= 0.0
        && pressure_score.is_finite()
        && (0.0..=10.0).contains(&pressure_score)
}

fn trusted_overhead_shape_ok(
    threads: i32,
    handles: i32,
    maintenance_interval_seconds: i32,
) -> bool {
    threads >= 0 && handles >= 0 && (45..=240).contains(&maintenance_interval_seconds)
}

/// Managed compares the untrimmed State against the literals; only the
/// emptiness check uses whitespace trimming.
fn trusted_overhead_state_ok(state: *const u16) -> bool {
    // SAFETY: a null or unaligned State pointer yields None instead of a slice.
    let Some(units) = (unsafe { borrow_utf16_capped(state, MAX_NAME_UNITS) }) else {
        return false;
    };
    !(units_are_blank(units)
        || ordinal_eq_units_str(units, "Inicializace")
        || ordinal_eq_units_str(units, "OFF")
        || ordinal_eq_units_str(units, "Unknown"))
}
