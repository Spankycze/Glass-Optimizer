use super::evidence::{read_ev, text, AiItemEvidence, Ev};
use super::policy::{
    classify_blocked, counts_as_blocked, has_recent_demand, has_recent_proven_benefit,
    is_passive_observation, requires_manual_recovery,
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

#[derive(Default)]
pub(super) struct BlockedTally {
    pub(super) protected: i32,
    pub(super) unavailable: i32,
    pub(super) other: i32,
    pub(super) observed: i32,
    pub(super) recently_used: i32,
    pub(super) candidates: i32,
    pub(super) unreadable: i32,
}

fn blocked_outputs_valid(outputs: &[*mut i32; 7]) -> bool {
    outputs.iter().all(|slot| !slot.is_null())
}

fn blocked_inputs_valid(
    evidence: *const AiItemEvidence,
    count: u32,
    outputs: &[*mut i32; 7],
) -> bool {
    if count > MAX_ITEMS {
        return false;
    }
    if count > 0 && evidence.is_null() {
        return false;
    }
    blocked_outputs_valid(outputs)
}

impl BlockedTally {
    pub(super) fn absorb(&mut self, item: &Ev<'_>) {
        if is_passive_observation(item) {
            self.observed += 1;
            self.absorb_usage(item.usage);
            return;
        }
        self.absorb_category(classify_blocked(item.blocked));
    }

    pub(super) fn absorb_usage(&mut self, usage: i32) {
        if usage == USAGE_IN_USE {
            self.recently_used += 1;
        } else if usage == USAGE_CANDIDATE {
            self.candidates += 1;
        }
    }

    pub(super) fn absorb_category(&mut self, category: i32) {
        match category {
            CAT_PROTECTED => self.protected += 1,
            CAT_UNAVAILABLE => self.unavailable += 1,
            CAT_UNREADABLE => self.unreadable += 1,
            CAT_OTHER => self.other += 1,
            _ => {}
        }
    }

    pub(super) unsafe fn write_to(&self, outputs: &[*mut i32; 7]) {
        *outputs[0] = self.protected;
        *outputs[1] = self.unavailable;
        *outputs[2] = self.other;
        *outputs[3] = self.observed;
        *outputs[4] = self.recently_used;
        *outputs[5] = self.candidates;
        *outputs[6] = self.unreadable;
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
    let outputs = [
        out_protected,
        out_unavailable,
        out_other,
        out_observed,
        out_recently_used,
        out_candidates,
        out_unreadable,
    ];
    if !blocked_inputs_valid(evidence, count, &outputs) {
        return -1;
    }
    let mut tally = BlockedTally::default();
    for item in std::slice::from_raw_parts(evidence, count as usize) {
        let Some(ev) = read_ev(item) else {
            return -1;
        };
        tally.absorb(&ev);
    }
    tally.write_to(&outputs);
    0
}

// ---------------------------------------------------------------------------
// Optional feature demand / usage / observation
// ---------------------------------------------------------------------------

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_has_recent_proven_benefit(
    evidence: *const AiItemEvidence,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    match read_ev(evidence) {
        Some(ev) => i32::from(has_recent_proven_benefit(&ev, now_ticks, now_kind)),
        None => -1,
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_has_recent_demand(
    evidence: *const AiItemEvidence,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    match read_ev(evidence) {
        Some(ev) => i32::from(has_recent_demand(&ev, now_ticks, now_kind)),
        None => -1,
    }
}

/// 0 success (out_present 0/1), -1 invalid arguments.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_last_confirmed_use(
    prior_present: u8,
    prior_ticks: i64,
    prior_kind: u8,
    current_usage: i32,
    now_ticks: i64,
    now_kind: u8,
    out_present: *mut u8,
    out_ticks: *mut i64,
    out_kind: *mut u8,
) -> i32 {
    if out_present.is_null()
        || out_ticks.is_null()
        || out_kind.is_null()
        || !(0..=2).contains(&current_usage)
    {
        return -1;
    }
    let emit = |present: bool, ticks: i64, kind: u8| {
        *out_present = u8::from(present);
        *out_ticks = ticks;
        *out_kind = kind;
        0
    };
    if now_kind != KIND_UTC {
        return emit(prior_present != 0, prior_ticks, prior_kind);
    }
    if current_usage == USAGE_IN_USE {
        return emit(true, now_ticks, now_kind);
    }
    if prior_present == 0 {
        return emit(false, 0, KIND_NULL);
    }
    if prior_kind != KIND_UTC || prior_ticks > now_ticks {
        return emit(true, prior_ticks, prior_kind);
    }
    if now_ticks - prior_ticks <= RECENT_USE_WINDOW {
        emit(true, prior_ticks, prior_kind)
    } else {
        emit(false, 0, KIND_NULL)
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_effective_usage(
    current_usage: i32,
    last_present: u8,
    last_ticks: i64,
    last_kind: u8,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    let mut present = 0u8;
    let mut ticks = 0i64;
    let mut kind = KIND_NULL;
    if spanky_ai_last_confirmed_use(
        last_present,
        last_ticks,
        last_kind,
        current_usage,
        now_ticks,
        now_kind,
        &mut present,
        &mut ticks,
        &mut kind,
    ) != 0
    {
        return -1;
    }
    if present != 0 {
        USAGE_IN_USE
    } else {
        current_usage
    }
}
