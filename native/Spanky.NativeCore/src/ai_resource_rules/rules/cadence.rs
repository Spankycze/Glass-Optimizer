//! Pure policy, admission, cadence, BOM, and health-aggregation rules for
//! `AiSystemResourceManagerService.cs`, `AiSystemResourceManagerService.Tick.cs`,
//! and `AiSystemResourceManagerService.Blocked.cs` (Wave 10, ABI `0x000D8E00`).

use std::panic::{catch_unwind, AssertUnwindSafe};

use super::super::*;
use super::text::*;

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

pub(crate) fn adaptive_scan_interval_ticks(
    base_interval_ticks: i64,
    last_scan_ms: f64,
) -> Option<i64> {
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

pub(crate) fn aggregate_health_counts(
    input: &AiResourceHealthCountInput,
) -> Option<AiResourceHealthCountOutput> {
    if input.managed < 0
        || input.sleeping < 0
        || input.blocked < 0
        || input.service_managed < 0
        || input.task_managed < 0
        || input.driver_managed < 0
        || input.optional_task_managed_count < 0
    {
        return None;
    }
    let search = i32::from(flag(input.search_managed)?);
    let bluetooth = i32::from(flag(input.bluetooth_managed)?);
    let location = i32::from(flag(input.location_managed)?);
    let unused_pnp = i32::from(flag(input.unused_pnp_managed)?);
    let search_maint_task = i32::from(flag(input.search_maintenance_task_managed)?);

    let extra_services = search + bluetooth + location;
    let extra_tasks = input
        .optional_task_managed_count
        .checked_add(search_maint_task)?;
    let extra_total = extra_services
        .checked_add(unused_pnp)?
        .checked_add(extra_tasks)?;

    Some(AiResourceHealthCountOutput {
        managed: input.managed.checked_add(extra_total)?,
        sleeping: input.sleeping.checked_add(extra_total)?,
        blocked: input.blocked,
        service_managed: input.service_managed.checked_add(extra_services)?,
        task_managed: input.task_managed.checked_add(extra_tasks)?,
        driver_managed: input.driver_managed.checked_add(unused_pnp)?,
    })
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

/// Evaluates `AiSystemResourceManagerService.IsCachedProbeFresh`.
#[no_mangle]
pub extern "C" fn spanky_ai_resource_is_cached_probe_fresh(
    expires_utc_ticks: i64,
    now_utc_ticks: i64,
    max_lifetime_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        match is_cached_probe_fresh(expires_utc_ticks, now_utc_ticks, max_lifetime_ticks) {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        }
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
    catch_unwind(|| {
        match should_run_deep_scan(last_scan_utc_ticks, now_utc_ticks, interval_ticks) {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        }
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
        match should_skip_health_write(
            prev,
            eq,
            last_write_utc_ticks,
            now_utc_ticks,
            min_interval_ticks,
        ) {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        }
    })
    .unwrap_or(-1)
}

/// Aggregates base health counts with managed opt-out service/device/task flags.
///
/// # Safety
/// `input` must point to readable `AiResourceHealthCountInput`, and `output` to writable `AiResourceHealthCountOutput`.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_resource_aggregate_health_counts(
    input: *const AiResourceHealthCountInput,
    output: *mut AiResourceHealthCountOutput,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if input.is_null() || output.is_null() {
            return -1;
        }
        match aggregate_health_counts(&*input) {
            Some(counts) => {
                *output = counts;
                1
            }
            None => -1,
        }
    }))
    .unwrap_or(-1)
}
