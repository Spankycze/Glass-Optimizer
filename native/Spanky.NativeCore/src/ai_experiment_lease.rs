use std::panic::catch_unwind;

const DATE_TIME_MAX_TICKS: i64 = 3_155_378_975_999_999_999;
const LEASE_TIMEOUT_TICKS: i64 = 20 * 60 * 10_000_000;
const LEASE_TIMEOUT_SECONDS: f64 = 1_200.0;
const LEASE_FLAGS: u32 = 0x07;

fn wall_clock_lease_expired(last_touch_ticks: i64, now_ticks: i64) -> Option<i32> {
    if !(0..=DATE_TIME_MAX_TICKS).contains(&last_touch_ticks)
        || !(0..=DATE_TIME_MAX_TICKS).contains(&now_ticks)
    {
        return None;
    }
    let elapsed = now_ticks as i128 - last_touch_ticks as i128;
    Some(i32::from(
        last_touch_ticks != 0
            && now_ticks >= last_touch_ticks
            && elapsed > LEASE_TIMEOUT_TICKS as i128,
    ))
}

fn monotonic_lease_expired(touched_ticks: i64, now_ticks: i64, frequency: i64) -> i32 {
    i32::from(
        touched_ticks > 0
            && frequency > 0
            && now_ticks >= touched_ticks
            && (now_ticks as f64 - touched_ticks as f64) / frequency as f64 > LEASE_TIMEOUT_SECONDS,
    )
}

fn may_expire_local_lease(flags: u32) -> Option<i32> {
    if flags & !LEASE_FLAGS != 0 {
        return None;
    }
    Some(i32::from(
        flags & 1 != 0 && flags & 2 == 0 && flags & 4 != 0,
    ))
}

#[no_mangle]
pub extern "C" fn spanky_ai_lease_expired_wall_clock(last_touch_ticks: i64, now_ticks: i64) -> i32 {
    catch_unwind(|| wall_clock_lease_expired(last_touch_ticks, now_ticks).unwrap_or(-1))
        .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_lease_expired_monotonic(
    touched_ticks: i64,
    now_ticks: i64,
    frequency: i64,
) -> i32 {
    catch_unwind(|| monotonic_lease_expired(touched_ticks, now_ticks, frequency)).unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_lease_may_expire(flags: u32) -> i32 {
    catch_unwind(|| may_expire_local_lease(flags).unwrap_or(-1)).unwrap_or(-1)
}
