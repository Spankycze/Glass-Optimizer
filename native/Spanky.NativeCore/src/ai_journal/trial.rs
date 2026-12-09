//! Trial phase, timing and restore decisions for the AI journal FFI.

use super::evidence::{eq, text};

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
