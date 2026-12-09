use super::evidence::{credible_ram, is_service, is_task, read_ev, text, AiItemEvidence, Ev};
use super::policy::has_recent_proven_benefit;
use super::*;
use crate::net_semantics::{ordinal_eq_units, units_are_blank};

pub(super) fn index_at(cursor: i32, offset: i32, count: i32) -> i32 {
    if count <= 0 {
        return 0;
    }
    let mut start = cursor % count;
    if start < 0 {
        start += count;
    }
    let mut delta = offset % count;
    if delta < 0 {
        delta += count;
    }
    let room = count - start;
    if delta < room {
        start + delta
    } else {
        delta - room
    }
}

pub(super) fn fill_rotation(order: &mut [i32], cursor: i32) {
    let count = order.len() as i32;
    let mut index = index_at(cursor, 0, count);
    for slot in order.iter_mut() {
        *slot = index;
        index += 1;
        if index == count {
            index = 0;
        }
    }
}

pub(super) fn rank_unproven_after_failed_trials(
    order: &mut [i32],
    failures: &mut [u8],
    first_unproven: usize,
    ids: &[&[u16]],
    evs: &[Option<Ev<'_>>],
    kind: &[u16],
) {
    let count = order.len();
    if count - first_unproven < 2 {
        return;
    }
    failures.fill(0);
    for offset in first_unproven..count {
        let idx = order[offset] as usize;
        let id = ids[idx];
        if !units_are_blank(id) {
            if let Some(ev) = &evs[idx] {
                if !ev.managed
                    && !ev.sleeping
                    && ordinal_eq_units(ev.kind, kind)
                    && ordinal_eq_units(ev.id, id)
                {
                    failures[offset] = ev.failed.clamp(0, 3) as u8;
                }
            }
        }
    }
    for i in (first_unproven + 1)..count {
        let current = order[i];
        let f = failures[i];
        let mut j = i;
        while j > first_unproven && failures[j - 1] > f {
            order[j] = order[j - 1];
            failures[j] = failures[j - 1];
            j -= 1;
        }
        order[j] = current;
        failures[j] = f;
    }
}

struct OrderingContext<'a> {
    kind: &'a [u16],
    ids: &'a [&'a [u16]],
    evs: &'a [Option<Ev<'a>>],
    now_ticks: i64,
}

struct ApprovalScan {
    approved: Vec<bool>,
    first_approved: i32,
    approved_count: u32,
    strongest_cpu: f64,
    has_failed: bool,
}

pub(super) struct BestApproved {
    pub(super) offset: i32,
    pub(super) benefit: f64,
    pub(super) ram: f64,
    pub(super) rollbacks: i32,
    pub(super) age: i64,
}

pub(super) fn ordered_args_valid(
    count: u32,
    ids: *const *const u16,
    evidence: *const AiItemEvidence,
    out_order: *mut i32,
) -> bool {
    if count > MAX_ITEMS || out_order.is_null() {
        return false;
    }
    count == 0 || (!ids.is_null() && !evidence.is_null())
}

unsafe fn ordered_id_slots(slots: &mut [&[u16]], ptrs: &[*const u16]) -> bool {
    for (slot, &p) in slots.iter_mut().zip(ptrs) {
        let Some(units) = text(p) else {
            return false;
        };
        *slot = units;
    }
    true
}

unsafe fn ordered_ev_slots<'a>(slots: &mut [Option<Ev<'a>>], items: &[AiItemEvidence]) -> bool {
    for (slot, item) in slots.iter_mut().zip(items) {
        *slot = if item.present == 0 {
            None
        } else {
            match read_ev(item) {
                Some(ev) => Some(ev),
                None => return false,
            }
        };
    }
    true
}

fn ordered_approval_scan(ctx: &OrderingContext<'_>, now_kind: u8) -> ApprovalScan {
    let n = ctx.evs.len();
    let mut scan = ApprovalScan {
        approved: vec![false; n],
        first_approved: -1,
        approved_count: 0,
        strongest_cpu: 0.0,
        has_failed: false,
    };
    for (i, slot) in ctx.evs.iter().enumerate() {
        let Some(ev) = slot else {
            continue;
        };
        let id = ctx.ids[i];
        if units_are_blank(id) {
            continue;
        }
        if !ordinal_eq_units(ev.kind, ctx.kind) || !ordinal_eq_units(ev.id, id) {
            continue;
        }
        if !ev.managed && !ev.sleeping && ev.failed > 0 {
            scan.has_failed = true;
        }
        if !has_recent_proven_benefit(ev, ctx.now_ticks, now_kind) {
            continue;
        }
        scan.approved[i] = true;
        scan.approved_count += 1;
        if scan.first_approved < 0 {
            scan.first_approved = i as i32;
        }
        scan.strongest_cpu = f64::max(scan.strongest_cpu, ev.benefit_abs);
    }
    scan
}

pub(super) fn ordered_single_rotation(order: &mut [i32], first_approved: i32, n: usize) {
    let origin = order[0];
    let offset = if first_approved >= origin {
        (first_approved - origin) as usize
    } else {
        n - (origin - first_approved) as usize
    };
    if offset > 0 {
        order.swap(0, offset);
    }
}

pub(super) fn approved_is_more_useful(candidate: &BestApproved, best: &BestApproved) -> bool {
    if best.offset < 0 {
        return true;
    }
    if candidate.rollbacks != best.rollbacks {
        return candidate.rollbacks < best.rollbacks;
    }
    if candidate.age != best.age {
        return candidate.age < best.age;
    }
    if candidate.ram != best.ram {
        return candidate.ram > best.ram;
    }
    candidate.benefit > best.benefit
}

fn ordered_best_approved(order: &[i32], scan: &ApprovalScan, ctx: &OrderingContext<'_>) -> i32 {
    let mut best = BestApproved {
        offset: -1,
        benefit: 0.0,
        ram: 0.0,
        rollbacks: i32::MAX,
        age: i64::MAX,
    };
    for (offset, &index) in order.iter().enumerate() {
        let index = index as usize;
        if !scan.approved[index] {
            continue;
        }
        let Some(ev) = ctx.evs[index].as_ref() else {
            continue;
        };
        if ev.benefit_abs < scan.strongest_cpu - 0.05 {
            continue;
        }
        let ram = if credible_ram(ev.ram) {
            ev.ram.unwrap_or(0.0)
        } else {
            0.0
        };
        let Some((proof_ticks, _)) = ev.proof else {
            continue;
        };
        let candidate = BestApproved {
            offset: offset as i32,
            benefit: ev.benefit_abs,
            ram,
            rollbacks: ev.rollbacks,
            age: ctx.now_ticks - proof_ticks,
        };
        if approved_is_more_useful(&candidate, &best) {
            best = candidate;
        }
    }
    best.offset
}

unsafe fn ordered_finish(
    out: &mut [i32],
    order: &mut [i32],
    first_unproven: usize,
    scan: &ApprovalScan,
    ctx: &OrderingContext<'_>,
) -> i32 {
    if scan.has_failed {
        let mut failures = vec![0u8; order.len()];
        rank_unproven_after_failed_trials(
            order,
            &mut failures,
            first_unproven,
            ctx.ids,
            ctx.evs,
            ctx.kind,
        );
    }
    out.copy_from_slice(order);
    0
}

/// Writes the rotated/ranked candidate order. 0 success, -1 invalid arguments.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_ordered_indices(
    kind: *const u16,
    ids: *const *const u16,
    count: u32,
    rotation_cursor: i32,
    evidence: *const AiItemEvidence,
    now_ticks: i64,
    now_kind: u8,
    out_order: *mut i32,
) -> i32 {
    if !ordered_args_valid(count, ids, evidence, out_order) {
        return -1;
    }
    let Some(k) = text(kind) else {
        return -1;
    };
    let n = count as usize;
    if n == 0 {
        return 0;
    }
    let out = std::slice::from_raw_parts_mut(out_order, n);
    if n == 1 {
        out[0] = 0;
        return 0;
    }
    let id_ptrs = std::slice::from_raw_parts(ids, n);
    let ev_ptrs = std::slice::from_raw_parts(evidence, n);
    let mut id_units: Vec<&[u16]> = vec![&[]; n];
    if !ordered_id_slots(&mut id_units, id_ptrs) {
        return -1;
    }
    let mut evs: Vec<Option<Ev<'_>>> = std::iter::repeat_with(|| None).take(n).collect();
    if !ordered_ev_slots(&mut evs, ev_ptrs) {
        return -1;
    }
    let mut order: Vec<i32> = vec![0; n];
    fill_rotation(&mut order, rotation_cursor);
    let service_kind = is_service(k);
    let ctx = OrderingContext {
        kind: k,
        ids: &id_units,
        evs: &evs,
        now_ticks,
    };
    if (!service_kind && !is_task(k)) || now_kind != KIND_UTC {
        out.copy_from_slice(&order);
        return 0;
    }
    let scan = ordered_approval_scan(&ctx, now_kind);
    if scan.first_approved < 0 {
        return ordered_finish(out, &mut order, 0, &scan, &ctx);
    }
    if scan.approved_count == 1 {
        ordered_single_rotation(&mut order, scan.first_approved, n);
        return ordered_finish(out, &mut order, 1, &scan, &ctx);
    }
    let preferred = ordered_best_approved(&order, &scan, &ctx);
    if preferred > 0 {
        order.swap(0, preferred as usize);
    }
    ordered_finish(out, &mut order, 1, &scan, &ctx)
}

// ---------------------------------------------------------------------------
// Candidate rotation / failure learning
// ---------------------------------------------------------------------------
