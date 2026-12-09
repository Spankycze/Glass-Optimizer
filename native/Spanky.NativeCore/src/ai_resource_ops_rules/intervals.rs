//! Monotonic and wall-clock cadence checks for scheduled AI work.

use std::panic::{catch_unwind, AssertUnwindSafe};

use super::units::TICKS_PER_SECOND;

fn is_within_monotonic_interval(
    last_stamp: i64,
    now_stamp: i64,
    frequency: i64,
    interval_ticks: i64,
) -> bool {
    if last_stamp <= 0 || now_stamp < last_stamp || frequency <= 0 || interval_ticks <= 0 {
        return false;
    }
    let elapsed_secs = (now_stamp - last_stamp) as f64 / (frequency as f64);
    let interval_secs = (interval_ticks as f64) / TICKS_PER_SECOND;
    elapsed_secs < interval_secs
}

fn should_run_monotonic_deep_scan(
    last_stamp: i64,
    now_stamp: i64,
    frequency: i64,
    interval_ticks: i64,
) -> (bool, i64) {
    if now_stamp <= 0 || frequency <= 0 || interval_ticks <= 0 {
        return (false, last_stamp);
    }
    if last_stamp < 0 || last_stamp > now_stamp {
        return (false, now_stamp);
    }
    if is_within_monotonic_interval(last_stamp, now_stamp, frequency, interval_ticks) {
        return (false, last_stamp);
    }
    (true, now_stamp)
}

fn is_within_recent_interval(last_utc_ticks: i64, now_utc_ticks: i64, interval_ticks: i64) -> bool {
    last_utc_ticks != 0
        && interval_ticks > 0
        && now_utc_ticks >= last_utc_ticks
        && now_utc_ticks - last_utc_ticks < interval_ticks
}

/// Checks whether elapsed monotonic ticks remain strictly inside `interval_ticks`.
/// Returns `1` (within interval), `0` (expired or invalid), or `-1` on panic.
#[no_mangle]
pub extern "C" fn spanky_ai_ops_is_within_monotonic_interval(
    last_stamp: i64,
    now_stamp: i64,
    frequency: i64,
    interval_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        i32::from(is_within_monotonic_interval(
            last_stamp,
            now_stamp,
            frequency,
            interval_ticks,
        ))
    })
    .unwrap_or(-1)
}

/// Evaluates monotonic deep-scan scheduling and writes the updated timestamp to `*out_new_stamp`.
/// Returns `1` (run scan), `0` (defer/rebaseline), or `-1` if `out_new_stamp` is null.
///
/// # Safety
/// `out_new_stamp` must be non-null and valid for writing an `i64`.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_ops_should_run_monotonic_deep_scan(
    last_stamp: i64,
    now_stamp: i64,
    frequency: i64,
    interval_ticks: i64,
    out_new_stamp: *mut i64,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if out_new_stamp.is_null() {
            return -1;
        }
        let (should_run, new_stamp) =
            should_run_monotonic_deep_scan(last_stamp, now_stamp, frequency, interval_ticks);
        *out_new_stamp = new_stamp;
        i32::from(should_run)
    }))
    .unwrap_or(-1)
}

/// Checks whether a wall-clock UTC timestamp is within `interval_ticks` of `now_utc_ticks`.
/// Returns `1` (within interval) or `0` (due/expired/backward clock).
#[no_mangle]
pub extern "C" fn spanky_ai_ops_is_within_recent_interval(
    last_utc_ticks: i64,
    now_utc_ticks: i64,
    interval_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        i32::from(is_within_recent_interval(
            last_utc_ticks,
            now_utc_ticks,
            interval_ticks,
        ))
    })
    .unwrap_or(-1)
}
