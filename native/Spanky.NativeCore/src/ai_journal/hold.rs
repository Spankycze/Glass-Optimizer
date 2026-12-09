use super::evidence::{eq, evidence, text, JournalEvidence};
use super::trial::spanky_ai_schedule_due;

const MAX_HOLD_DATE: i64 = 3_155_378_975_999_999_999;

struct HoldRequest {
    mode: u32,
    verified: u8,
    changed: i64,
    changed_present: u8,
    next: i64,
    next_present: u8,
    now: i64,
}

fn hold_date_valid(value: i64) -> bool {
    (0..=MAX_HOLD_DATE).contains(&value)
}

fn hold_request_valid(request: &HoldRequest) -> bool {
    request.mode <= 1
        && request.verified <= 1
        && request.changed_present <= 1
        && request.next_present <= 1
        && hold_date_valid(request.changed)
        && hold_date_valid(request.next)
        && hold_date_valid(request.now)
}

fn hold_target_kind(mode: u32) -> &'static str {
    if mode == 0 {
        "task"
    } else {
        "service"
    }
}

fn hold_owned(kind: &[u16], state: &JournalEvidence, mode: u32) -> bool {
    eq(kind, hold_target_kind(mode), true) && state.managed != 0 && state.sleeping != 0
}

fn hold_maximum_ticks(mode: u32) -> i64 {
    if mode == 0 {
        72_000_000_000
    } else {
        216_000_000_000
    }
}

fn hold_expired(changed: i64, changed_present: u8, now: i64, maximum: i64) -> bool {
    changed_present == 0 || changed > now || now - changed >= maximum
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
    let request = HoldRequest {
        mode,
        verified,
        changed,
        changed_present,
        next,
        next_present,
        now,
    };
    if !hold_request_valid(&request) {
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
    if !hold_owned(kind, state, mode) {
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
    if hold_expired(changed, changed_present, now, hold_maximum_ticks(mode)) {
        2
    } else {
        0
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_service_wakeup(mode: u32, original: i32, live: i32) -> i32 {
    let owned = matches!(original, 2 | 3) && live == 3;
    match mode {
        0 => i32::from(owned),
        1 => {
            if owned {
                1
            } else if matches!(original, 2 | 3) && live == original {
                2
            } else {
                0
            }
        }
        2 => i32::from(owned && original != live),
        _ => -1,
    }
}
