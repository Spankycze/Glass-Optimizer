//! Journal query matching and journal ordering for the AI journal FFI.

use crate::ai_candidates::ordinal_equal;

use super::evidence::{eq, evidence, text, whitespace, JournalEvidence};

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_journal_query(
    ptr: *const JournalEvidence,
    mode: u32,
    filter: *const u16,
    filter_len: i32,
) -> i32 {
    let Some(e) = evidence(ptr) else { return -1 };
    let Some(kind) = text(e.kind, e.kind_len) else {
        return -1;
    };
    let Some(mutation) = text(e.mutation, e.mutation_len) else {
        return -1;
    };
    if e.kind_len < 0
        && e.managed != 0
        && e.verification_present != 0
        && matches!(mode, 1 | 2 | 4 | 8)
    {
        return -2;
    }
    let pending = !whitespace(mutation);
    let trial = e.managed != 0
        && e.verification_present != 0
        && (eq(kind, "service", true) || eq(kind, "task", true));
    let matched = match mode {
        0 | 8 => trial,
        1 => trial || pending,
        2 | 4 => trial || (e.managed != 0 && pending),
        3 => pending,
        5 => {
            let Some(filter) = text(filter, filter_len) else {
                return -1;
            };
            e.managed != 0 && (e.kind_len < 0) == (filter_len < 0) && ordinal_equal(kind, filter)
        }
        6 => e.managed != 0 && pending,
        7 => e.managed == 0 && pending,
        _ => return -1,
    };
    matched as i32
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_journal_order(
    ticks: *const i64,
    count: u32,
    indices: *mut i32,
) -> i32 {
    if count > 65536
        || ticks.is_null()
        || indices.is_null()
        || !ticks.is_aligned()
        || !indices.is_aligned()
    {
        return 0;
    }
    let values = std::slice::from_raw_parts(ticks, count as usize);
    let order = std::slice::from_raw_parts_mut(indices, count as usize);
    for (i, value) in order.iter_mut().enumerate() {
        *value = i as i32;
    }
    order.sort_unstable_by_key(|&i| (values[i as usize], i));
    1
}
