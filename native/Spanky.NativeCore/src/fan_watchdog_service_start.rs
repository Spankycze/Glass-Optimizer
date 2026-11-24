use std::panic::catch_unwind;

const MAX_DATE_TICKS: i64 = 3_155_378_975_999_999_999;
const CLOCK_SKEW_TICKS: i64 = 20_000_000;

fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

fn valid_ticks(value: i64) -> bool {
    (0..=MAX_DATE_TICKS).contains(&value)
}

fn should_restart(heartbeat_fresh: u8) -> Option<bool> {
    flag(heartbeat_fresh).map(|fresh| !fresh)
}

fn periodic_work_due(last_utc: i64, now_utc: i64, interval: i64) -> Option<bool> {
    if !valid_ticks(last_utc) || !valid_ticks(now_utc) {
        return None;
    }
    Some(
        last_utc == 0
            || now_utc < last_utc
            || now_utc as i128 - last_utc as i128 >= interval as i128,
    )
}

fn matches_process_start(started_utc: i64, heartbeat_written_utc: i64) -> Option<bool> {
    if !valid_ticks(started_utc) || !valid_ticks(heartbeat_written_utc) {
        return None;
    }
    if started_utc == 0 || heartbeat_written_utc == 0 {
        return Some(false);
    }
    if heartbeat_written_utc > MAX_DATE_TICKS - CLOCK_SKEW_TICKS {
        return None;
    }
    Some(started_utc as i128 <= heartbeat_written_utc as i128 + CLOCK_SKEW_TICKS as i128)
}

fn heartbeat_timestamp_fresh(written_utc: i64, now_utc: i64, max_age: i64) -> Option<bool> {
    if !valid_ticks(written_utc) || !valid_ticks(now_utc) {
        return None;
    }
    if written_utc == 0 || max_age <= 0 {
        return Some(false);
    }
    if now_utc > MAX_DATE_TICKS - CLOCK_SKEW_TICKS {
        return None;
    }
    Some(
        written_utc as i128 <= now_utc as i128 + CLOCK_SKEW_TICKS as i128
            && now_utc as i128 - written_utc as i128 <= max_age as i128,
    )
}

fn normalize_start(value: i32) -> i32 {
    if (0..=4).contains(&value) {
        value
    } else {
        -1
    }
}

fn retain_owner_on_unknown_start(live_start: i32) -> bool {
    !(0..=4).contains(&live_start)
}

fn block_reason(live_start: i32, has_expected: u8, expected_start: i32) -> Option<i32> {
    let has_expected = flag(has_expected)?;
    if live_start != 2 && live_start != 3 {
        return Some(1);
    }
    if has_expected && live_start != expected_start {
        return Some(2);
    }
    Some(0)
}

#[no_mangle]
pub extern "C" fn spanky_fan_watchdog_should_restart(heartbeat_fresh: u8) -> i32 {
    catch_unwind(|| should_restart(heartbeat_fresh).map_or(-1, i32::from)).unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_fan_watchdog_periodic_work_due(
    last_utc: i64,
    now_utc: i64,
    interval: i64,
) -> i32 {
    catch_unwind(|| periodic_work_due(last_utc, now_utc, interval).map_or(-1, i32::from))
        .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_fan_watchdog_matches_process_start(
    started_utc: i64,
    heartbeat_written_utc: i64,
) -> i32 {
    catch_unwind(|| matches_process_start(started_utc, heartbeat_written_utc).map_or(-1, i32::from))
        .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_fan_watchdog_heartbeat_timestamp_fresh(
    written_utc: i64,
    now_utc: i64,
    max_age: i64,
) -> i32 {
    catch_unwind(|| heartbeat_timestamp_fresh(written_utc, now_utc, max_age).map_or(-1, i32::from))
        .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_service_start_normalize(value: i32) -> i32 {
    catch_unwind(|| normalize_start(value)).unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_service_start_retain_unknown(live_start: i32) -> i32 {
    catch_unwind(|| i32::from(retain_owner_on_unknown_start(live_start))).unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_service_start_block_reason(
    live_start: i32,
    has_expected: u8,
    expected_start: i32,
) -> i32 {
    catch_unwind(|| block_reason(live_start, has_expected, expected_start).unwrap_or(-1))
        .unwrap_or(-1)
}
