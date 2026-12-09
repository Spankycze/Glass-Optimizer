//! Self-health evidence: whether the current overhead sample is trustworthy.

use super::{MAX_NAME_UNITS, TICKS_PER_SECOND};
use crate::net_semantics::{borrow_utf16_capped, ordinal_eq_units_str, units_are_blank};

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
    if health_ticks > now_ticks || now_ticks - health_ticks > 300 * TICKS_PER_SECOND {
        return 0;
    }
    if !process_cpu_percent.is_finite() || !(0.0..=100.0).contains(&process_cpu_percent) {
        return 0;
    }
    if !working_set_mb.is_finite() || working_set_mb < 0.0 {
        return 0;
    }
    if !managed_memory_mb.is_finite() || managed_memory_mb < 0.0 {
        return 0;
    }
    if !pressure_score.is_finite() || !(0.0..=10.0).contains(&pressure_score) {
        return 0;
    }
    if threads < 0 || handles < 0 || !(45..=240).contains(&maintenance_interval_seconds) {
        return 0;
    }
    let state = match borrow_utf16_capped(state, MAX_NAME_UNITS) {
        Some(units) => units,
        None => return 0,
    };
    // Managed compares the untrimmed State against the literals; only the
    // emptiness check uses whitespace trimming.
    if units_are_blank(state)
        || ordinal_eq_units_str(state, "Inicializace")
        || ordinal_eq_units_str(state, "OFF")
        || ordinal_eq_units_str(state, "Unknown")
    {
        return 0;
    }
    1
}
