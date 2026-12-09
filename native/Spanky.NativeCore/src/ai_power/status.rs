//! Wall-clock status freshness and write cadence.

#[no_mangle]
pub extern "C" fn spanky_ai_power_status_fresh(
    present: u8,
    updated: i64,
    updated_kind: u8,
    now: i64,
    now_kind: u8,
    maximum_age: i64,
) -> i32 {
    if present == 0 || updated == 0 || updated_kind != 1 || now_kind != 1 {
        return 0;
    }
    const MAX_DATE: i64 = 3_155_378_975_999_999_999;
    if !(0..=MAX_DATE).contains(&updated) || !(0..=MAX_DATE).contains(&now) {
        return -1;
    }
    if now > MAX_DATE - 50_000_000 {
        return -3;
    }
    i32::from(updated <= now + 50_000_000 && now >= updated && now - updated <= maximum_age)
}

#[no_mangle]
pub extern "C" fn spanky_ai_power_status_write_due(changed: u8, last: i64, now: i64) -> i32 {
    i32::from(changed != 0 || now < last || now as i128 - last as i128 >= 50_000_000)
}
