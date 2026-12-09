//! Hold/release, ownership and expected-mutation decisions for the AI journal
//! FFI.

use super::evidence::{eq, evidence, text, JournalEvidence};
use super::tasks::spanky_ai_schedule_due;

#[no_mangle]
pub extern "C" fn spanky_ai_retain_experiment_lease(trial: u8, recovery: u8) -> i32 {
    if trial > 1 || recovery > 1 {
        return -1;
    }
    (trial != 0 || recovery != 0) as i32
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_owned_state(
    mode: u32,
    original: i32,
    actual: i32,
    phase: *const u16,
    phase_len: i32,
) -> i32 {
    let Some(phase) = text(phase, phase_len) else {
        return -1;
    };
    let reference = eq(phase, "ReferenceA", true);
    let candidate = eq(phase, "CandidateB", true);
    let result = match mode {
        0 => {
            matches!(original, 2 | 3)
                && actual
                    == if !reference && original == 2 {
                        3
                    } else {
                        original
                    }
        }
        1 => original == 1 && ((reference && actual == 1) || (candidate && actual == 0)),
        2 => original == 3 && actual == 4,
        3 => original == 3 && actual == 3,
        4 => reference || candidate,
        5 => (reference && actual == 1) || (candidate && actual == 0),
        _ => return -1,
    };
    result as i32
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_expected_mutation(
    kind: *const u16,
    kind_len: i32,
    mutation: *const u16,
    mutation_len: i32,
) -> i32 {
    let Some(kind) = text(kind, kind_len) else {
        return -1;
    };
    let Some(mutation) = text(mutation, mutation_len) else {
        return -1;
    };
    ((eq(kind, "service", true) && eq(mutation, "service-stop", false))
        || (eq(kind, "task", true) && eq(mutation, "task-disable", false))
        || (eq(kind, "driver", true) && eq(mutation, "driver-disable", false))) as i32
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_hold_release(
    mode: u32,
    state: *const JournalEvidence,
    verified: u8,
    changed: i64,
    changed_present: u8,
    next: i64,
    next_present: u8,
    now: i64,
) -> i32 {
    const MAX_DATE: i64 = 3_155_378_975_999_999_999;
    if mode > 1
        || verified > 1
        || changed_present > 1
        || next_present > 1
        || !(0..=MAX_DATE).contains(&changed)
        || !(0..=MAX_DATE).contains(&next)
        || !(0..=MAX_DATE).contains(&now)
    {
        return -1;
    }
    let Some(state) = evidence(state) else {
        return -1;
    };
    if state.kind_len == -1 {
        return -2;
    }
    let Some(kind) = text(state.kind, state.kind_len) else {
        return -1;
    };
    if !eq(kind, if mode == 0 { "task" } else { "service" }, true)
        || state.managed == 0
        || state.sleeping == 0
    {
        return 0;
    }
    if mode == 0 {
        let due = spanky_ai_schedule_due(next, next_present, now);
        if due != 0 {
            return due;
        }
    }
    if verified == 0 {
        return 0;
    }
    let maximum = if mode == 0 {
        72_000_000_000
    } else {
        216_000_000_000
    };
    if changed_present == 0 || changed > now || now - changed >= maximum {
        2
    } else {
        0
    }
}
