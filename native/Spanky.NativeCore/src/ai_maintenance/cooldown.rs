use super::evidence::{exact_prefix, read_ev, text, AiItemEvidence};
use super::ordering::index_at;
use super::*;
use crate::net_semantics::units_are_blank;

#[no_mangle]
pub extern "C" fn spanky_ai_index_at(cursor: i32, offset: i32, count: i32) -> i32 {
    index_at(cursor, offset, count)
}

#[no_mangle]
pub extern "C" fn spanky_ai_next_cursor(cursor: i32, count: i32) -> i32 {
    if count <= 0 {
        return 0;
    }
    let mut normalized = cursor % count;
    if normalized < 0 {
        normalized += count;
    }
    if normalized == count - 1 {
        0
    } else {
        normalized + 1
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_next_failure_count(current: i32) -> i32 {
    if current >= 3 {
        3
    } else {
        current.max(0) + 1
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_retry_cooldown_ticks(failure_count: i32) -> i64 {
    match failure_count {
        ..=1 => 12 * 3600 * TPS,
        2 => 2 * 24 * 3600 * TPS,
        _ => 7 * 24 * 3600 * TPS,
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_rollbacks_after_restore(previous: i32, externally_needed: u8) -> i32 {
    if externally_needed != 0 {
        if previous == i32::MAX {
            i32::MAX
        } else {
            previous.max(0) + 1
        }
    } else {
        previous.max(0)
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_restore_cooldown_ticks(
    rollback_count: i32,
    externally_needed: u8,
) -> i64 {
    if externally_needed == 0 {
        10 * 60 * TPS
    } else if rollback_count >= 2 {
        6 * 3600 * TPS
    } else {
        30 * 60 * TPS
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_should_defer_for_cooldown(
    evidence: *const AiItemEvidence,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    let ev = match read_ev(evidence) {
        Some(ev) => ev,
        None => return -1,
    };
    let defer = !ev.managed
        && units_are_blank(ev.pending)
        && now_kind == KIND_UTC
        && matches!(ev.cooldown, Some((until, KIND_UTC)) if until > now_ticks);
    i32::from(defer)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_is_measured_no_benefit(
    ready: u8,
    accepted: u8,
    reason: *const u16,
) -> i32 {
    let r = match text(reason) {
        Some(r) => r,
        None => return -1,
    };
    let no_benefit = ready != 0
        && accepted == 0
        && (exact_prefix(r, "No repeatable background-load benefit")
            || exact_prefix(r, "Candidate did not beat restored reference"));
    i32::from(no_benefit)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_after_restore_evidence(
    externally_needed: u8,
    abs: f64,
    percent: f64,
    ram_present: u8,
    ram: f64,
    proof_present: u8,
    proof_ticks: i64,
    proof_kind: u8,
    out_abs: *mut f64,
    out_percent: *mut f64,
    out_ram_present: *mut u8,
    out_ram: *mut f64,
    out_proof_present: *mut u8,
    out_proof_ticks: *mut i64,
    out_proof_kind: *mut u8,
) -> i32 {
    if out_abs.is_null()
        || out_percent.is_null()
        || out_ram_present.is_null()
        || out_ram.is_null()
        || out_proof_present.is_null()
        || out_proof_ticks.is_null()
        || out_proof_kind.is_null()
    {
        return -1;
    }
    if externally_needed != 0 {
        *out_abs = 0.0;
        *out_percent = 0.0;
        *out_ram_present = 0;
        *out_ram = 0.0;
        *out_proof_present = 0;
        *out_proof_ticks = 0;
        *out_proof_kind = KIND_NULL;
    } else {
        *out_abs = abs;
        *out_percent = percent;
        *out_ram_present = ram_present;
        *out_ram = ram;
        *out_proof_present = proof_present;
        *out_proof_ticks = proof_ticks;
        *out_proof_kind = proof_kind;
    }
    0
}

// ---------------------------------------------------------------------------
// Blocked summary exports
// ---------------------------------------------------------------------------
