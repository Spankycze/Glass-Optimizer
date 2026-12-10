use super::*;
use super::part1::*;

#[no_mangle]
pub extern "C" fn spanky_adaptive_power_needs_ownership_check(
    epp_known: u8,
    current_epp: i32,
    target_epp: i32,
    boost_known: u8,
    current_boost: i32,
    target_boost: i32,
    mode_changing: u8,
) -> i32 {
    catch_unwind(|| {
        let Some(epp_ok) = flag(epp_known) else {
            return -1;
        };
        let Some(boost_ok) = flag(boost_known) else {
            return -1;
        };
        let Some(changing) = flag(mode_changing) else {
            return -1;
        };
        i32::from(
            (epp_ok && current_epp != target_epp)
                || (boost_ok && current_boost != target_boost)
                || changing,
        )
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_adaptive_power_classify_apply_readback(
    applied: u8,
    epp_or_boost_due: u8,
    mode_changing: u8,
    initial_target_epp_confirmed: u8,
    actual_epp_readable: u8,
    applied_epp: i32,
    target_epp: i32,
) -> i32 {
    catch_unwind(|| {
        let Some(applied_ok) = flag(applied) else {
            return -1;
        };
        let Some(due) = flag(epp_or_boost_due) else {
            return -1;
        };
        let Some(changing) = flag(mode_changing) else {
            return -1;
        };
        let Some(initial_confirmed) = flag(initial_target_epp_confirmed) else {
            return -1;
        };
        let Some(readable) = flag(actual_epp_readable) else {
            return -1;
        };
        classify_apply_readback(
            applied_ok,
            due,
            changing,
            initial_confirmed,
            readable,
            applied_epp,
            target_epp,
        )
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_adaptive_power_classify_status_mode(
    power_managed: u8,
    status_plan_active: u8,
    runtime_mode: i32,
) -> i32 {
    catch_unwind(|| {
        let Some(managed) = flag(power_managed) else {
            return -1;
        };
        let Some(plan_active) = flag(status_plan_active) else {
            return -1;
        };
        if !is_valid_mode(runtime_mode) {
            return -1;
        }
        classify_status_mode(managed, plan_active, runtime_mode)
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_adaptive_power_should_log_runtime_diagnostics(
    diag_enabled: u8,
    elapsed_since_last_log_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        let Some(enabled) = flag(diag_enabled) else {
            return -1;
        };
        i32::from(enabled && elapsed_since_last_log_ticks > DIAGNOSTICS_LOG_INTERVAL_TICKS)
    })
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_adaptive_power_evaluate_cooling_limit(
    auto65_enabled: u8,
    temp_present: u8,
    temp_c: f64,
    fan_rpms: *const i32,
    fan_count: usize,
    elapsed_since_last_log_ticks: i64,
    out_max_fan: *mut i32,
) -> i32 {
    catch_unwind(|| {
        if out_max_fan.is_null() || fan_count > MAX_FAN_COUNT {
            return -1;
        }
        // SAFETY: `out_max_fan` is verified non-null.
        unsafe {
            *out_max_fan = 0;
        }
        let Some(auto65) = flag(auto65_enabled) else {
            return -1;
        };
        let Some(has_temp) = flag(temp_present) else {
            return -1;
        };
        if !auto65
            || !has_temp
            || !temp_c.is_finite()
            || temp_c < COOLING_LIMIT_TEMP_C
            || elapsed_since_last_log_ticks <= COOLING_LIMIT_COOLDOWN_TICKS
        {
            return 0;
        }
        if fan_count == 0 {
            return 0;
        }
        if fan_rpms.is_null() {
            return -1;
        }
        // SAFETY: `fan_rpms` is non-null and valid for `fan_count` `i32` elements.
        let rpms = unsafe { std::slice::from_raw_parts(fan_rpms, fan_count) };
        let mut max_fan = 0i32;
        for &rpm in rpms {
            if rpm > max_fan {
                max_fan = rpm;
            }
        }
        // SAFETY: `out_max_fan` is verified non-null.
        unsafe {
            *out_max_fan = max_fan;
        }
        i32::from(max_fan >= COOLING_LIMIT_MAX_FAN_RPM)
    })
    .unwrap_or(-1)
}
