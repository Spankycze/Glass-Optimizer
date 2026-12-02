use crate::ai_candidates::ordinal_equal;
use crate::net_semantics::is_cs_whitespace;

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_cloud_merge_protection(
    local_flags: u32,
    now_kind: u8,
    local_rollbacks: i32,
    local_failures: i32,
    remote_rollbacks: i32,
    remote_failures: i32,
    rollbacks: *mut i32,
    failures: *mut i32,
) -> i32 {
    if rollbacks.is_null()
        || !rollbacks.is_aligned()
        || failures.is_null()
        || !failures.is_aligned()
    {
        return -1;
    }
    *rollbacks = 0;
    *failures = 0;
    if now_kind != 1 || local_flags & !1 != 0 {
        return 0;
    }
    let learned_rollbacks = local_rollbacks.max(remote_rollbacks.max(0));
    let learned_failures = local_failures.max(remote_failures.clamp(0, 3));
    if (local_flags & 1 != 0
        && learned_rollbacks == local_rollbacks
        && learned_failures == local_failures)
        || (local_flags & 1 == 0 && learned_rollbacks == 0 && learned_failures == 0)
    {
        return 0;
    }
    *rollbacks = learned_rollbacks;
    *failures = learned_failures;
    1
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_cloud_export_item(
    kind: *const u16,
    kind_len: i32,
    feature_samples: i32,
    managed: u8,
    sleeping: u8,
    rollbacks: i32,
    verification_samples: i32,
    action: *const u16,
    action_len: i32,
) -> i32 {
    let (Some(kind), Some(action)) = (text(kind, kind_len), text(action, action_len)) else {
        return -1;
    };
    i32::from(
        !(eq(kind, "service", true)
            && feature_samples > 0
            && managed == 0
            && sleeping == 0
            && rollbacks == 0
            && verification_samples == 0
            && eq(action, "none", false)),
    )
}

#[repr(C)]
pub struct JournalEvidence {
    kind: *const u16,
    mutation: *const u16,
    phase: *const u16,
    kind_len: i32,
    mutation_len: i32,
    phase_len: i32,
    original_start: i32,
    managed: u8,
    sleeping: u8,
    verification_present: u8,
    original_task_enabled: i8,
}

// Managed RustNativeCore.JournalEvidence mirrors this layout field by field.
const _: () = assert!(std::mem::size_of::<JournalEvidence>() == 48);

unsafe fn text<'a>(ptr: *const u16, len: i32) -> Option<&'a [u16]> {
    if !(-1..=32768).contains(&len) {
        return None;
    }
    if len <= 0 {
        return Some(&[]);
    }
    if ptr.is_null() || !ptr.is_aligned() {
        return None;
    }
    Some(std::slice::from_raw_parts(ptr, len as usize))
}

fn eq(text: &[u16], expected: &str, ignore_case: bool) -> bool {
    text.len() == expected.len()
        && text.iter().copied().zip(expected.bytes()).all(|(a, b)| {
            if ignore_case {
                a <= 0x7f && (a as u8).eq_ignore_ascii_case(&b)
            } else {
                a == b as u16
            }
        })
}

fn whitespace(value: &[u16]) -> bool {
    value
        .iter()
        .all(|&u| char::from_u32(u as u32).is_some_and(is_cs_whitespace))
}

unsafe fn evidence<'a>(ptr: *const JournalEvidence) -> Option<&'a JournalEvidence> {
    if ptr.is_null() || !ptr.is_aligned() {
        return None;
    }
    let e = &*ptr;
    if e.managed > 1
        || e.sleeping > 1
        || e.verification_present > 1
        || !(-1..=1).contains(&e.original_task_enabled)
    {
        return None;
    }
    Some(e)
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
pub unsafe extern "C" fn spanky_ai_create_intent(ptr: *const JournalEvidence, reapply: u8) -> i32 {
    let Some(e) = evidence(ptr) else { return -1 };
    let Some(kind) = text(e.kind, e.kind_len) else {
        return -1;
    };
    let Some(mutation) = text(e.mutation, e.mutation_len) else {
        return -1;
    };
    let Some(phase) = text(e.phase, e.phase_len) else {
        return -1;
    };
    if reapply > 1 {
        return -1;
    }
    if e.managed == 0
        || !whitespace(mutation)
        || (reapply != 0
            && (e.sleeping != 0 || e.verification_present == 0 || !eq(phase, "ReferenceA", true)))
    {
        return 0;
    }
    if eq(kind, "service", true) && matches!(e.original_start, 2 | 3) {
        return 1;
    }
    if eq(kind, "task", true) && e.original_task_enabled == 1 {
        return 2;
    }
    3
}

#[no_mangle]
pub extern "C" fn spanky_ai_recovery_state(
    mode: u32,
    original: i32,
    actual: i32,
    running: u8,
) -> i32 {
    if running > 1 {
        return -1;
    }
    match mode {
        0 => {
            if !matches!(original, 2 | 3) || (actual != original && (original != 2 || actual != 3))
            {
                0
            } else if running != 0 && actual == original {
                1
            } else {
                2
            }
        }
        1 => {
            if original != 3 {
                0
            } else if actual == 3 {
                1
            } else if actual == 4 {
                2
            } else {
                0
            }
        }
        2 => {
            if original != 1 {
                0
            } else if actual == 1 {
                1
            } else if actual == 0 {
                2
            } else {
                -1
            }
        }
        _ => -1,
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_mutation_readback(
    mode: u32,
    original: i32,
    actual: i32,
    status: i32,
) -> i32 {
    match mode {
        0 => {
            if original == 3 && actual == 3 {
                0
            } else {
                1
            }
        }
        1 => {
            if actual == 4 {
                0
            } else {
                1
            }
        }
        2 => {
            if !matches!(original, 2 | 3) {
                1
            } else if status != 1 {
                2
            } else if actual != 3 {
                3
            } else {
                0
            }
        }
        _ => -1,
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_task_reapply(
    enabled: u8,
    running: u8,
    last: i64,
    last_present: u8,
    next: i64,
    next_present: u8,
    now: i64,
) -> i32 {
    if [enabled, running, last_present, next_present]
        .iter()
        .any(|&v| v > 1)
        || [last, next, now]
            .iter()
            .any(|&v| !(0..=3155378975999999999).contains(&v))
    {
        return -1;
    }
    if enabled == 0 {
        return 1;
    }
    if running != 0 {
        return 2;
    }
    if last_present != 0 && (last > now || now - last <= 72_000_000_000) {
        return 3;
    }
    if next_present != 0 {
        if now > 3155378975999999999 - 18_000_000_000 {
            return -3;
        }
        if next <= now + 18_000_000_000 {
            return 4;
        }
    }
    0
}

#[no_mangle]
pub extern "C" fn spanky_ai_task_disable_readback(
    enabled: u8,
    running: u8,
    before: i64,
    before_kind: u8,
    after: i64,
    after_kind: u8,
) -> i32 {
    if enabled > 1
        || running > 1
        || !matches!(before_kind, 0..=2 | 255)
        || !matches!(after_kind, 0..=2 | 255)
    {
        return -1;
    }
    if enabled != 0 {
        return 1;
    }
    if running != 0 {
        return 2;
    }
    if (before_kind != 255 && before_kind != 1) || (after_kind != 255 && after_kind != 1) {
        return 3;
    }
    if (before_kind == 255) != (after_kind == 255) || (before_kind != 255 && before != after) {
        return 4;
    }
    0
}

#[no_mangle]
pub extern "C" fn spanky_ai_trial_time(
    start: i64,
    start_kind: u8,
    last: i64,
    last_kind: u8,
    now: i64,
    now_kind: u8,
    count: i32,
) -> i32 {
    const MAX_DATE: i64 = 3_155_378_975_999_999_999;
    if !matches!(start_kind, 0..=2 | 255)
        || !matches!(last_kind, 0..=2 | 255)
        || now_kind > 2
        || !(0..=MAX_DATE).contains(&start)
        || !(0..=MAX_DATE).contains(&last)
        || !(0..=MAX_DATE).contains(&now)
    {
        return -1;
    }
    if now_kind != 1 || start_kind != 1 || start > now {
        return 1;
    }
    if !(0..=3).contains(&count) {
        return 2;
    }
    if count > 0 && last_kind == 255 {
        return 3;
    }
    if count == 0 && last_kind != 255 {
        return 4;
    }
    if now - start > 18_000_000_000 {
        return 5;
    }
    if last_kind == 255 {
        return if now - start > 3_000_000_000 { 6 } else { 0 };
    }
    if last_kind != 1 || last < start || last > now {
        return 7;
    }
    if now - last > 3_000_000_000 {
        return 8;
    }
    0
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_trial_service(
    status: i32,
    current_start: i32,
    original: i32,
    phase: *const u16,
    phase_len: i32,
    expected_status: *mut i32,
    expected_start: *mut i32,
) -> i32 {
    if expected_status.is_null()
        || !expected_status.is_aligned()
        || expected_start.is_null()
        || !expected_start.is_aligned()
    {
        return -1;
    }
    *expected_status = 0;
    *expected_start = 0;
    let Some(phase) = text(phase, phase_len) else {
        return -1;
    };
    let reference = eq(phase, "ReferenceA", true);
    if !reference && !eq(phase, "CandidateB", true) {
        return 1;
    }
    if !matches!(original, 2 | 3) {
        return 2;
    }
    *expected_status = if reference { 4 } else { 1 };
    *expected_start = if !reference && original == 2 {
        3
    } else {
        original
    };
    if status != *expected_status {
        return 3;
    }
    if current_start != *expected_start {
        return 4;
    }
    0
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_trial_task(
    enabled: u8,
    running: u8,
    phase: *const u16,
    phase_len: i32,
) -> i32 {
    if enabled > 1 || running > 1 {
        return -1;
    }
    let Some(phase) = text(phase, phase_len) else {
        return -1;
    };
    let reference = eq(phase, "ReferenceA", true);
    if !reference && !eq(phase, "CandidateB", true) {
        return 1;
    }
    if (enabled == 1) != reference {
        return 2;
    }
    if running == 1 {
        return if reference { 3 } else { 4 };
    }
    0
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_trial_external_need(
    phase: *const u16,
    phase_len: i32,
    active: u8,
) -> i32 {
    if active > 1 {
        return -1;
    }
    let Some(phase) = text(phase, phase_len) else {
        return -1;
    };
    i32::from(active == 1 && eq(phase, "CandidateB", true))
}

#[no_mangle]
pub extern "C" fn spanky_ai_trial_restore(workload: i32, game_active: u8) -> i32 {
    if game_active > 1 {
        return -1;
    }
    let flags = crate::ai_decision::spanky_ai_workload_flags(workload);
    i32::from(game_active == 1 || (flags >= 0 && flags & 4 != 0))
}

#[no_mangle]
pub extern "C" fn spanky_ai_schedule_due(next: i64, present: u8, now: i64) -> i32 {
    const MAX_DATE: i64 = 3_155_378_975_999_999_999;
    if present > 1 || !(0..=MAX_DATE).contains(&now) || !(0..=MAX_DATE).contains(&next) {
        return -1;
    }
    if present == 0 {
        return 0;
    }
    if now > MAX_DATE - 18_000_000_000 {
        return -3;
    }
    i32::from(next <= now + 18_000_000_000)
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
