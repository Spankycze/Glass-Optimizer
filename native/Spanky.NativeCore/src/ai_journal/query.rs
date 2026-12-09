use super::evidence::{eq, evidence, text, whitespace, JournalEvidence};
use crate::ai_candidates::ordinal_equal;

/// Režimy, které musí u chybějícího `kind` hlásit poškozený záznam.
const QUERY_CORRUPT_MODES: [u32; 4] = [1, 2, 4, 8];

#[derive(Clone, Copy, PartialEq, Eq)]
enum QueryRule {
    Trial,
    TrialOrPending,
    OwnedTrialOrPending,
    Pending,
    Filtered,
    OwnedPending,
    UnownedPending,
}

struct QueryRow<'a> {
    kind: &'a [u16],
    kind_len: i32,
    managed: u8,
    verification_present: u8,
    trial: bool,
    pending: bool,
}

fn query_rule(mode: u32) -> Option<QueryRule> {
    match mode {
        0 | 8 => Some(QueryRule::Trial),
        1 => Some(QueryRule::TrialOrPending),
        2 | 4 => Some(QueryRule::OwnedTrialOrPending),
        3 => Some(QueryRule::Pending),
        5 => Some(QueryRule::Filtered),
        6 => Some(QueryRule::OwnedPending),
        7 => Some(QueryRule::UnownedPending),
        _ => None,
    }
}

fn query_corrupt(row: &QueryRow, mode: u32) -> bool {
    row.kind_len < 0
        && row.managed != 0
        && row.verification_present != 0
        && QUERY_CORRUPT_MODES.contains(&mode)
}

fn query_trial(kind: &[u16], managed: u8, verification_present: u8) -> bool {
    managed != 0
        && verification_present != 0
        && (eq(kind, "service", true) || eq(kind, "task", true))
}

fn query_matches(rule: QueryRule, row: &QueryRow) -> bool {
    match rule {
        QueryRule::Trial => row.trial,
        QueryRule::TrialOrPending => row.trial || row.pending,
        QueryRule::OwnedTrialOrPending => row.trial || (row.managed != 0 && row.pending),
        QueryRule::Pending => row.pending,
        QueryRule::OwnedPending => row.managed != 0 && row.pending,
        QueryRule::UnownedPending => row.managed == 0 && row.pending,
        QueryRule::Filtered => false,
    }
}

fn query_filtered(row: &QueryRow, filter: &[u16], filter_len: i32) -> bool {
    row.managed != 0 && (row.kind_len < 0) == (filter_len < 0) && ordinal_equal(row.kind, filter)
}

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
    let row = QueryRow {
        kind,
        kind_len: e.kind_len,
        managed: e.managed,
        verification_present: e.verification_present,
        trial: query_trial(kind, e.managed, e.verification_present),
        pending: !whitespace(mutation),
    };
    if query_corrupt(&row, mode) {
        return -2;
    }
    let Some(rule) = query_rule(mode) else {
        return -1;
    };
    if rule != QueryRule::Filtered {
        return i32::from(query_matches(rule, &row));
    }
    let Some(filter) = text(filter, filter_len) else {
        return -1;
    };
    i32::from(query_filtered(&row, filter, filter_len))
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
