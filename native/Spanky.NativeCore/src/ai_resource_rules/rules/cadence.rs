//! Forecast stretch, probe freshness, deep-scan, adaptive-interval and health-write cadence rules.

use std::panic::{catch_unwind, AssertUnwindSafe};

use super::super::flag;

const MAX_DATE_TICKS: i64 = 3_155_378_975_999_999_999;

fn valid_ticks(value: i64) -> bool {
    (0..=MAX_DATE_TICKS).contains(&value)
}

pub(crate) fn adjust_forecast_cadence(
    maintenance_interval_seconds: i32,
    learned_hours: i32,
    expects_activity_soon: bool,
) -> Option<i32> {
    if maintenance_interval_seconds < 0 {
        return None;
    }
    if learned_hours >= 24 && expects_activity_soon {
        let stretched = maintenance_interval_seconds.saturating_mul(2).min(240);
        Some(maintenance_interval_seconds.max(stretched))
    } else {
        Some(maintenance_interval_seconds)
    }
}

pub(crate) fn is_cached_probe_fresh(
    expires_utc_ticks: i64,
    now_utc_ticks: i64,
    max_lifetime_ticks: i64,
) -> Option<bool> {
    if !valid_ticks(expires_utc_ticks) || !valid_ticks(now_utc_ticks) {
        return None;
    }
    if max_lifetime_ticks <= 0 {
        return Some(false);
    }
    let remaining = (expires_utc_ticks as i128) - (now_utc_ticks as i128);
    Some(remaining > 0 && remaining <= max_lifetime_ticks as i128)
}

pub(crate) fn should_run_deep_scan(
    last_scan_utc_ticks: i64,
    now_utc_ticks: i64,
    interval_ticks: i64,
) -> Option<bool> {
    if !valid_ticks(last_scan_utc_ticks) || !valid_ticks(now_utc_ticks) {
        return None;
    }
    let within_recent = last_scan_utc_ticks != 0
        && interval_ticks > 0
        && now_utc_ticks >= last_scan_utc_ticks
        && ((now_utc_ticks as i128) - (last_scan_utc_ticks as i128)) < (interval_ticks as i128);
    Some(!within_recent)
}

pub(crate) fn adaptive_scan_interval_ticks(base_interval_ticks: i64, last_scan_ms: f64) -> Option<i64> {
    let multiplier: i128 = if last_scan_ms >= 100.0 {
        3
    } else if last_scan_ms >= 50.0 {
        2
    } else {
        1
    };
    let scaled = (base_interval_ticks as i128).checked_mul(multiplier)?;
    i64::try_from(scaled).ok()
}

pub(crate) fn should_skip_health_write(
    has_previous: bool,
    fingerprint_equal: bool,
    last_write_utc_ticks: i64,
    now_utc_ticks: i64,
    min_interval_ticks: i64,
) -> Option<bool> {
    if !valid_ticks(last_write_utc_ticks) || !valid_ticks(now_utc_ticks) {
        return None;
    }
    if !has_previous || !fingerprint_equal || last_write_utc_ticks == 0 {
        return Some(false);
    }
    let elapsed = (now_utc_ticks as i128) - (last_write_utc_ticks as i128);
    Some(elapsed < (min_interval_ticks as i128))
}

/// Applies the learned busy-hour forecast stretch to the maintenance interval.
#[no_mangle]
pub extern "C" fn spanky_ai_resource_adjust_forecast_cadence(
    maintenance_interval_seconds: i32,
    learned_hours: i32,
    expects_activity_soon: u8,
) -> i32 {
    catch_unwind(|| {
        let Some(expects) = flag(expects_activity_soon) else {
            return -1;
        };
        adjust_forecast_cadence(maintenance_interval_seconds, learned_hours, expects).unwrap_or(-1)
    })
    .unwrap_or(-1)
}

/// Evaluates whether a new safe maintenance window may admit a fresh A/B/A trial.
#[no_mangle]
pub extern "C" fn spanky_ai_resource_allow_safe_maintenance_window(
    pending_managed_trial: u8,
    had_pending_feedback: u8,
    power_telemetry_comparable: u8,
    comparable_quiet_sample: u8,
    decision_allowed: u8,
    expects_activity_soon: u8,
    has_stable_measured_pressure: u8,
) -> i32 {
    catch_unwind(|| {
        let (
            Some(pending),
            Some(feedback),
            Some(power_ok),
            Some(quiet),
            Some(decision),
            Some(busy_soon),
            Some(stable),
        ) = (
            flag(pending_managed_trial),
            flag(had_pending_feedback),
            flag(power_telemetry_comparable),
            flag(comparable_quiet_sample),
            flag(decision_allowed),
            flag(expects_activity_soon),
            flag(has_stable_measured_pressure),
        )
        else {
            return -1;
        };
        i32::from(
            !pending && !feedback && power_ok && quiet && decision && !busy_soon && stable,
        )
    })
    .unwrap_or(-1)
}

/// Evaluates `AiSystemResourceManagerService.IsCachedProbeFresh`.
#[no_mangle]
pub extern "C" fn spanky_ai_resource_is_cached_probe_fresh(
    expires_utc_ticks: i64,
    now_utc_ticks: i64,
    max_lifetime_ticks: i64,
) -> i32 {
    catch_unwind(|| match is_cached_probe_fresh(expires_utc_ticks, now_utc_ticks, max_lifetime_ticks) {
        Some(true) => 1,
        Some(false) => 0,
        None => -1,
    })
    .unwrap_or(-1)
}

/// Evaluates whether a deep scan should run based on `last_scan_utc_ticks`, `now_utc_ticks`, and `interval_ticks`.
#[no_mangle]
pub extern "C" fn spanky_ai_resource_should_run_deep_scan(
    last_scan_utc_ticks: i64,
    now_utc_ticks: i64,
    interval_ticks: i64,
) -> i32 {
    catch_unwind(|| match should_run_deep_scan(last_scan_utc_ticks, now_utc_ticks, interval_ticks) {
        Some(true) => 1,
        Some(false) => 0,
        None => -1,
    })
    .unwrap_or(-1)
}

/// Scales a base scan interval by 1x / 2x / 3x based on `last_scan_ms`.
///
/// # Safety
/// `out_ticks` must point to writable `i64` storage.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_resource_adaptive_scan_interval_ticks(
    base_interval_ticks: i64,
    last_scan_ms: f64,
    out_ticks: *mut i64,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if out_ticks.is_null() {
            return -1;
        }
        match adaptive_scan_interval_ticks(base_interval_ticks, last_scan_ms) {
            Some(ticks) => {
                *out_ticks = ticks;
                1
            }
            None => -1,
        }
    }))
    .unwrap_or(-1)
}

/// Evaluates whether `WriteHealth` may skip writing an unchanged health fingerprint.
#[no_mangle]
pub extern "C" fn spanky_ai_resource_should_skip_health_write(
    has_previous: u8,
    fingerprint_equal: u8,
    last_write_utc_ticks: i64,
    now_utc_ticks: i64,
    min_interval_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        let (Some(prev), Some(eq)) = (flag(has_previous), flag(fingerprint_equal)) else {
            return -1;
        };
        match should_skip_health_write(prev, eq, last_write_utc_ticks, now_utc_ticks, min_interval_ticks)
        {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        }
    })
    .unwrap_or(-1)
}
