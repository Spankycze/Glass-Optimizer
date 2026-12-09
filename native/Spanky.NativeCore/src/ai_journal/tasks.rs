//! Scheduled-task reapply, disable readback and due-time decisions for the AI
//! journal FFI.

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
