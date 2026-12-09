use super::evidence::{
    credible_cpu_proof, credible_ram, is_service, is_task, read_ev, text, AiItemEvidence,
};
use super::policy::counts_as_blocked;
use super::*;
use crate::net_semantics::{ordinal_eq_units_str, round_digits, units_are_blank};

/// Journal walk for AiMeasuredOptimizationPolicy.Evaluate/EvaluateHealth.
/// 0 success, -1 invalid arguments. Target text is written as UTF-16 without
/// NUL; out_target_reuse=1 means the previous display string is still exact.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_measured_evaluate(
    evidence: *const AiItemEvidence,
    count: u32,
    now_ticks: i64,
    now_kind: u8,
    include_counts: u8,
    previous_target: *const u16,
    out_active: *mut i32,
    out_recent: *mut i32,
    out_pp: *mut f64,
    out_percent: *mut f64,
    out_target_reuse: *mut u8,
    out_target: *mut u16,
    target_cap: u32,
    out_target_len: *mut u32,
    out_date_present: *mut u8,
    out_date_ticks: *mut i64,
    out_date_kind: *mut u8,
    out_ram_present: *mut u8,
    out_ram: *mut f64,
    out_managed: *mut i32,
    out_sleeping: *mut i32,
    out_blocked: *mut i32,
    out_managed_services: *mut i32,
    out_managed_tasks: *mut i32,
    out_managed_drivers: *mut i32,
) -> i32 {
    if count > MAX_ITEMS
        || (count > 0 && evidence.is_null())
        || out_active.is_null()
        || out_recent.is_null()
        || out_pp.is_null()
        || out_percent.is_null()
        || out_target_reuse.is_null()
        || out_target_len.is_null()
        || out_date_present.is_null()
        || out_date_ticks.is_null()
        || out_date_kind.is_null()
        || out_ram_present.is_null()
        || out_ram.is_null()
        || out_managed.is_null()
        || out_sleeping.is_null()
        || out_blocked.is_null()
        || out_managed_services.is_null()
        || out_managed_tasks.is_null()
        || out_managed_drivers.is_null()
    {
        return -1;
    }
    let previous = match text(previous_target) {
        Some(p) => p,
        None => return -1,
    };
    let emit_target = |kind: Option<&str>, id: Option<&[u16]>| -> i32 {
        match (kind, id) {
            (Some(k), Some(i)) => {
                let target_len = k.encode_utf16().count() + 1 + i.len();
                let same = !previous.is_empty()
                    && k.encode_utf16()
                        .chain(std::iter::once(u16::from(b' ')))
                        .chain(i.iter().copied())
                        .eq(previous.iter().copied());
                if same {
                    *out_target_reuse = 1;
                    *out_target_len = 0;
                    return 0;
                }
                if target_len > target_cap as usize || out_target.is_null() {
                    return -1;
                }
                let kind_len = k.encode_utf16().count();
                // Move the borrowed id before writing the prefix so overlapping output cannot corrupt it.
                std::ptr::copy(i.as_ptr(), out_target.add(kind_len + 1), i.len());
                let mut written = 0usize;
                for unit in k.encode_utf16() {
                    *out_target.add(written) = unit;
                    written += 1;
                }
                *out_target.add(written) = u16::from(b' ');
                *out_target_reuse = 0;
                *out_target_len = target_len as u32;
                0
            }
            _ => {
                *out_target_reuse = 0;
                *out_target_len = 0;
                0
            }
        }
    };
    if now_kind != KIND_UTC {
        *out_active = 0;
        *out_recent = 0;
        *out_pp = 0.0;
        *out_percent = 0.0;
        *out_date_present = 0;
        *out_date_ticks = 0;
        *out_date_kind = KIND_NULL;
        *out_ram_present = 0;
        *out_ram = 0.0;
        *out_managed = 0;
        *out_sleeping = 0;
        *out_blocked = 0;
        *out_managed_services = 0;
        *out_managed_tasks = 0;
        *out_managed_drivers = 0;
        return emit_target(None, None);
    }
    let oldest = if now_ticks >= 7 * 24 * 3600 * TPS {
        now_ticks - 7 * 24 * 3600 * TPS
    } else {
        0
    };
    let mut managed = 0i32;
    let mut sleeping = 0i32;
    let mut blocked = 0i32;
    let mut managed_services = 0i32;
    let mut managed_tasks = 0i32;
    let mut managed_drivers = 0i32;
    let mut active = 0i32;
    let mut recent = 0i32;
    let mut latest: Option<(i64, u8)> = None;
    let mut latest_abs = 0.0f64;
    let mut latest_percent = 0.0f64;
    let mut latest_ram: Option<f64> = None;
    let mut latest_kind: Option<&str> = None;
    let mut latest_id: Option<&[u16]> = None;
    for p in std::slice::from_raw_parts(evidence, count as usize) {
        let ev = match read_ev(p) {
            Some(ev) => ev,
            None => return -1,
        };
        let service = is_service(ev.kind);
        let task = is_task(ev.kind);
        if include_counts != 0 {
            if ev.managed {
                managed += 1;
                if service {
                    managed_services += 1;
                } else if task {
                    managed_tasks += 1;
                } else if ordinal_eq_units_str(ev.kind, "driver") {
                    managed_drivers += 1;
                }
            }
            if ev.sleeping {
                sleeping += 1;
            }
            if counts_as_blocked(&ev) {
                blocked += 1;
            }
        }
        if (!service && !task) || units_are_blank(ev.id) {
            continue;
        }
        let active_candidate = ev.managed && ev.sleeping && ev.perf_verified;
        let recent_candidate =
            matches!(ev.proof, Some((ticks, KIND_UTC)) if ticks <= now_ticks && ticks >= oldest);
        if (!active_candidate && !recent_candidate)
            || !credible_cpu_proof(ev.benefit_abs, ev.benefit_percent)
        {
            continue;
        }
        if active_candidate {
            active += 1;
        }
        if !recent_candidate {
            continue;
        }
        let Some(proof) = ev.proof else {
            continue;
        };
        recent += 1;
        if latest.is_none_or(|(t, _)| proof.0 > t) {
            latest = Some(proof);
            latest_abs = ev.benefit_abs;
            latest_percent = ev.benefit_percent;
            latest_kind = Some(if service { "service" } else { "task" });
            latest_id = Some(ev.id);
            latest_ram = if credible_ram(ev.ram) {
                Some(round_digits(ev.ram.unwrap_or(0.0), 1))
            } else {
                None
            };
        }
    }
    *out_active = active;
    *out_recent = recent;
    *out_pp = round_digits(latest_abs, 3);
    *out_percent = round_digits(latest_percent, 1);
    match latest {
        Some((ticks, kind)) => {
            *out_date_present = 1;
            *out_date_ticks = ticks;
            *out_date_kind = kind;
        }
        None => {
            *out_date_present = 0;
            *out_date_ticks = 0;
            *out_date_kind = KIND_NULL;
        }
    }
    match latest_ram {
        Some(v) => {
            *out_ram_present = 1;
            *out_ram = v;
        }
        None => {
            *out_ram_present = 0;
            *out_ram = 0.0;
        }
    }
    *out_managed = managed;
    *out_sleeping = sleeping;
    *out_blocked = blocked;
    *out_managed_services = managed_services;
    *out_managed_tasks = managed_tasks;
    *out_managed_drivers = managed_drivers;
    emit_target(latest_kind, latest_id)
}
