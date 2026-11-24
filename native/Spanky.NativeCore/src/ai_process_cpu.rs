use crate::net_semantics::round_digits;

#[no_mangle]
pub extern "C" fn spanky_ai_process_cpu_has_comparable_counter(
    readable: u8,
    previous_seen: u8,
    previous_cpu_ticks: i64,
    current_cpu_ticks: i64,
    window_seconds: f64,
    logical_processors: i32,
) -> i32 {
    if readable == 0
        || previous_seen == 0
        || logical_processors <= 0
        || !window_seconds.is_finite()
        || window_seconds <= 0.0
        || current_cpu_ticks < previous_cpu_ticks
    {
        return 0;
    }

    let delta_ticks = current_cpu_ticks as i128 - previous_cpu_ticks as i128;
    if delta_ticks < 0 || delta_ticks > i64::MAX as i128 {
        return 0;
    }
    let delta_seconds = delta_ticks as f64 / 10_000_000.0;
    let maximum_seconds = window_seconds * logical_processors as f64 * 1.05 + 0.25;
    i32::from(delta_seconds >= 0.0 && delta_seconds <= maximum_seconds)
}

fn representative_coverage(comparable_count: i32, process_count: i32) -> bool {
    process_count >= 8
        && comparable_count >= 8
        && comparable_count <= process_count
        && comparable_count as i64 * 4 >= process_count as i64 * 3
}

#[no_mangle]
pub extern "C" fn spanky_ai_process_cpu_has_representative_coverage(
    comparable_count: i32,
    process_count: i32,
) -> i32 {
    i32::from(representative_coverage(comparable_count, process_count))
}

#[no_mangle]
pub extern "C" fn spanky_ai_process_cpu_has_representative_foreground_coverage(
    comparable_count: i32,
    process_count: i32,
    foreground_comparable: u8,
) -> i32 {
    i32::from(
        foreground_comparable != 0 && representative_coverage(comparable_count, process_count),
    )
}

/// # Safety
/// `out_percent` must be null or point to one writable, aligned `f64`.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_process_cpu_try_percent(
    instances: i32,
    counter_comparable: u8,
    consumed_cpu_seconds: f64,
    window_seconds: f64,
    logical_processors: i32,
    out_percent: *mut f64,
) -> i32 {
    if out_percent.is_null() || !out_percent.is_aligned() {
        return 0;
    }

    // SAFETY: the caller guarantees one writable, aligned `f64` for this call.
    out_percent.write(f64::NAN);
    if instances != 1
        || counter_comparable == 0
        || logical_processors <= 0
        || !consumed_cpu_seconds.is_finite()
        || consumed_cpu_seconds < 0.0
        || !window_seconds.is_finite()
        || window_seconds <= 0.0
    {
        return 0;
    }

    let raw_percent = consumed_cpu_seconds / window_seconds * 100.0 / logical_processors as f64;
    let clamped_percent = raw_percent.clamp(0.0, 100.0);
    // SAFETY: the pointer was validated above and remains valid for this write.
    out_percent.write(round_digits(clamped_percent, 2));
    1
}
