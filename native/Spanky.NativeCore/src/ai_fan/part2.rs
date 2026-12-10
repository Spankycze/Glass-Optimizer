use super::*;
use super::part1::*;

/// The previous applied RPM, clamped, or `None` before the first write.
pub(super) fn applied_rpm(current_applied_rpm: i32) -> Option<i32> {
    if current_applied_rpm < 0 {
        return None;
    }
    Some(clamp_i32(current_applied_rpm, MIN_RPM, MAX_RPM))
}

pub(super) fn rate_limited_move(current: i32, requested: i32, up: i32, down: i32) -> i32 {
    match requested.cmp(&current) {
        std::cmp::Ordering::Greater => requested.min(current + up),
        std::cmp::Ordering::Less => requested.max(current - down),
        std::cmp::Ordering::Equal => current,
    }
}

pub(super) fn fan_target_stabilize(
    current_applied_rpm: i32,
    requested_rpm: i32,
    temp_c: f64,
    predicted_temp10s: f64,
    anomaly_score: f64,
    confidence: f64,
    workload: i32,
) -> i32 {
    let requested = clamp_i32(requested_rpm, MIN_RPM, MAX_RPM);
    let Some(current) = applied_rpm(current_applied_rpm) else {
        return requested;
    };
    // Never rate-limit an urgent cooling increase.
    if is_emergency(temp_c, predicted_temp10s, anomaly_score) && requested > current {
        return requested;
    }
    rate_limited_move(
        current,
        requested,
        upward_step(confidence),
        downward_step(workload, temp_c, predicted_temp10s, anomaly_score),
    )
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_fan_bias_compute(
    temp: f64,
    predicted_temp10s: f64,
    power: f64,
    load: f64,
    trend: f64,
    anomaly: f64,
    game_phase: *const u16,
    confidence: f64,
    workload: i32,
) -> i32 {
    let phase = text(game_phase).unwrap_or_default();
    let phase = if eq_units_str(phase, "Loading/Heavy") {
        1
    } else if eq_units_str(phase, "Gameplay") {
        2
    } else {
        0
    };
    fan_bias(
        temp,
        predicted_temp10s,
        power,
        load,
        trend,
        anomaly,
        phase,
        confidence,
        workload,
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_fan_target_stabilize(
    current_applied_rpm: i32,
    requested_rpm: i32,
    temp_c: f64,
    predicted_temp10s: f64,
    anomaly_score: f64,
    confidence: f64,
    workload: i32,
) -> i32 {
    fan_target_stabilize(
        current_applied_rpm,
        requested_rpm,
        temp_c,
        predicted_temp10s,
        anomaly_score,
        confidence,
        workload,
    )
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_fan_rpm_try_average_active(
    rpms: *const i32,
    count: u32,
    out_average: *mut f64,
) -> i32 {
    if out_average.is_null() {
        return 0;
    }
    *out_average = 0.0;
    if rpms.is_null() || count == 0 || count > MAX_RPM_CHANNELS {
        return 0;
    }
    let slice = std::slice::from_raw_parts(rpms, count as usize);
    let mut sum = 0i64;
    let mut active = 0i64;
    for &rpm in slice {
        if rpm <= 100 {
            continue;
        }
        sum += rpm as i64;
        active += 1;
    }
    if active == 0 {
        return 0;
    }
    *out_average = sum as f64 / active as f64;
    1
}
