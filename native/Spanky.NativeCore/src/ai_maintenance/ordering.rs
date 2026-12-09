use super::evidence::{credible_ram, is_service, is_task, read_ev, text, AiItemEvidence, Ev};
use super::policy::has_recent_proven_benefit;
use super::*;
use crate::net_semantics::{ordinal_eq_units, units_are_blank};

fn index_at(cursor: i32, offset: i32, count: i32) -> i32 {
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

fn fill_rotation(order: &mut [i32], cursor: i32) {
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

fn rank_unproven_after_failed_trials(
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
    if count > MAX_ITEMS
        || out_order.is_null()
        || (count > 0 && (ids.is_null() || evidence.is_null()))
    {
        return -1;
    }
    let k = match text(kind) {
        Some(k) => k,
        None => return -1,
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
    let mut id_stack = [&[][..]; ORDER_STACK_ITEMS];
    let mut id_heap = Vec::new();
    let id_units: &mut [&[u16]] = if n <= ORDER_STACK_ITEMS {
        &mut id_stack[..n]
    } else {
        id_heap.reserve_exact(n);
        &mut id_heap
    };
    for (slot, &p) in id_units.iter_mut().zip(id_ptrs) {
        *slot = match text(p) {
            Some(s) => s,
            None => return -1,
        };
    }
    let mut ev_stack: [Option<Ev<'_>>; ORDER_STACK_ITEMS] = std::array::from_fn(|_| None);
    let mut ev_heap = Vec::new();
    let evs: &mut [Option<Ev<'_>>] = if n <= ORDER_STACK_ITEMS {
        &mut ev_stack[..n]
    } else {
        ev_heap.reserve_exact(n);
        &mut ev_heap
    };
    for (slot, p) in evs.iter_mut().zip(ev_ptrs) {
        *slot = if p.present == 0 {
            None
        } else {
            match read_ev(p) {
                Some(ev) => Some(ev),
                None => return -1,
            }
        };
    }
    let mut order_stack = [0i32; ORDER_STACK_ITEMS];
    let mut order_heap = Vec::new();
    let order: &mut [i32] = if n <= ORDER_STACK_ITEMS {
        &mut order_stack[..n]
    } else {
        order_heap.resize(n, 0);
        &mut order_heap
    };
    fill_rotation(order, rotation_cursor);
    let service_kind = is_service(k);
    if (!service_kind && !is_task(k)) || now_kind != KIND_UTC {
        out.copy_from_slice(order);
        return 0;
    }
    let mut approved_stack = [false; ORDER_STACK_ITEMS];
    let mut approved_heap = Vec::new();
    let approved: &mut [bool] = if n <= ORDER_STACK_ITEMS {
        &mut approved_stack[..n]
    } else {
        approved_heap.resize(n, false);
        &mut approved_heap
    };
    let mut first_approved: i32 = -1;
    let mut approved_count = 0u32;
    let mut strongest_cpu = 0.0f64;
    let mut has_failed = false;
    for i in 0..n {
        let id = id_units[i];
        if units_are_blank(id) {
            continue;
        }
        let ev = match &evs[i] {
            Some(ev) => ev,
            None => continue,
        };
        if !ordinal_eq_units(ev.kind, k) || !ordinal_eq_units(ev.id, id) {
            continue;
        }
        if !ev.managed && !ev.sleeping && ev.failed > 0 {
            has_failed = true;
        }
        if !has_recent_proven_benefit(ev, now_ticks, now_kind) {
            continue;
        }
        approved[i] = true;
        approved_count += 1;
        if first_approved < 0 {
            first_approved = i as i32;
        }
        strongest_cpu = f64::max(strongest_cpu, ev.benefit_abs);
    }
    let mut finish = |order: &mut [i32], first_unproven: usize| {
        if has_failed {
            let mut failures_stack = [0u8; ORDER_STACK_ITEMS];
            let mut failures_heap = Vec::new();
            let failures: &mut [u8] = if n <= ORDER_STACK_ITEMS {
                &mut failures_stack[..n]
            } else {
                failures_heap.resize(n, 0);
                &mut failures_heap
            };
            rank_unproven_after_failed_trials(order, failures, first_unproven, id_units, evs, k);
        }
        out.copy_from_slice(order);
        0
    };
    if first_approved < 0 {
        return finish(order, 0);
    }
    if approved_count == 1 {
        let origin = order[0];
        let single_offset = if first_approved >= origin {
            (first_approved - origin) as usize
        } else {
            n - (origin - first_approved) as usize
        };
        if single_offset > 0 {
            order.swap(0, single_offset);
        }
        return finish(order, 1);
    }
    let mut preferred_offset: i32 = -1;
    let mut best_benefit = 0.0f64;
    let mut best_ram = 0.0f64;
    let mut best_rollbacks = i32::MAX;
    let mut best_age = i64::MAX;
    for (offset, &index) in order.iter().enumerate() {
        let index = index as usize;
        if !approved[index] {
            continue;
        }
        let Some(ev) = evs[index].as_ref() else {
            continue;
        };
        let cpu = ev.benefit_abs;
        if cpu < strongest_cpu - 0.05 {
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
        let age = now_ticks - proof_ticks;
        let more_useful = preferred_offset < 0
            || ev.rollbacks < best_rollbacks
            || (ev.rollbacks == best_rollbacks
                && (age < best_age
                    || (age == best_age
                        && (ram > best_ram || (ram == best_ram && cpu > best_benefit)))));
        if more_useful {
            best_benefit = cpu;
            best_ram = ram;
            best_rollbacks = ev.rollbacks;
            best_age = age;
            preferred_offset = offset as i32;
        }
    }
    if preferred_offset > 0 {
        order.swap(0, preferred_offset as usize);
    }
    finish(order, 1)
}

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
