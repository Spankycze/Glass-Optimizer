use super::evidence::{read_ev, text, AiItemEvidence};
use super::policy::{
    classify_blocked, counts_as_blocked, is_passive_observation, requires_manual_recovery,
};
use super::*;

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_blocked_classify(reason: *const u16) -> i32 {
    match text(reason) {
        Some(r) => classify_blocked(r),
        None => -1,
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_requires_manual_recovery(reason: *const u16) -> i32 {
    match text(reason) {
        Some(r) => i32::from(requires_manual_recovery(r)),
        None => -1,
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_is_passive_observation(evidence: *const AiItemEvidence) -> i32 {
    match read_ev(evidence) {
        Some(ev) => i32::from(is_passive_observation(&ev)),
        None => -1,
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_counts_as_blocked(evidence: *const AiItemEvidence) -> i32 {
    match read_ev(evidence) {
        Some(ev) => i32::from(counts_as_blocked(&ev)),
        None => -1,
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_blocked_count(
    evidence: *const AiItemEvidence,
    count: u32,
    out_protected: *mut i32,
    out_unavailable: *mut i32,
    out_other: *mut i32,
    out_observed: *mut i32,
    out_recently_used: *mut i32,
    out_candidates: *mut i32,
    out_unreadable: *mut i32,
) -> i32 {
    if count > MAX_ITEMS
        || (count > 0 && evidence.is_null())
        || out_protected.is_null()
        || out_unavailable.is_null()
        || out_other.is_null()
        || out_observed.is_null()
        || out_recently_used.is_null()
        || out_candidates.is_null()
        || out_unreadable.is_null()
    {
        return -1;
    }
    let mut protected = 0i32;
    let mut unavailable = 0i32;
    let mut other = 0i32;
    let mut observed = 0i32;
    let mut recently_used = 0i32;
    let mut candidates = 0i32;
    let mut unreadable = 0i32;
    for p in std::slice::from_raw_parts(evidence, count as usize) {
        let ev = match read_ev(p) {
            Some(ev) => ev,
            None => return -1,
        };
        if is_passive_observation(&ev) {
            observed += 1;
            if ev.usage == USAGE_IN_USE {
                recently_used += 1;
            } else if ev.usage == USAGE_CANDIDATE {
                candidates += 1;
            }
            continue;
        }
        match classify_blocked(ev.blocked) {
            CAT_PROTECTED => protected += 1,
            CAT_UNAVAILABLE => unavailable += 1,
            CAT_UNREADABLE => unreadable += 1,
            CAT_OTHER => other += 1,
            _ => {}
        }
    }
    *out_protected = protected;
    *out_unavailable = unavailable;
    *out_other = other;
    *out_observed = observed;
    *out_recently_used = recently_used;
    *out_candidates = candidates;
    *out_unreadable = unreadable;
    0
}
