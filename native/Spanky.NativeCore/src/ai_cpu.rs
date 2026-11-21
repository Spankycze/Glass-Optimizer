//! AI CPU load selection / smoothing decision core (NativeCore-only, fail-closed).
//!
//! Pure sensor-validity, source-selection and EMA-smoothing logic ported 1:1
//! from the managed policy. Telemetry acquisition stays in the C# facade.
//! Nullable hardware percent crosses the ABI as NaN == null. AiCpuLoadSource
//! is a byte enum (Unknown=0, Hardware=1, NativeProcesses=2). Without the core
//! the facade reports no valid load (0 / Unknown / false) and no smoothing, so
//! callers defer any new power/scheduler choice.

// AiCpuLoadSource
const SOURCE_UNKNOWN: u8 = 0;
const SOURCE_HARDWARE: u8 = 1;
const SOURCE_NATIVE_PROCESSES: u8 = 2;

fn is_valid(value: f64) -> bool {
    value.is_finite() && (0.0..=100.0).contains(&value)
}

#[no_mangle]
pub extern "C" fn spanky_ai_cpu_load_select(hardware_percent: f64, process_percent: f64) -> f64 {
    if !hardware_percent.is_nan() && is_valid(hardware_percent) {
        return hardware_percent;
    }
    if is_valid(process_percent) {
        process_percent
    } else {
        0.0
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_cpu_load_try_select(
    hardware_percent: f64,
    process_percent: f64,
    representative_coverage: u8,
    out_selected: *mut f64,
    out_source: *mut u8,
) -> i32 {
    if out_selected.is_null() || out_source.is_null() {
        return 0;
    }
    if !hardware_percent.is_nan() && is_valid(hardware_percent) {
        *out_selected = hardware_percent;
        *out_source = SOURCE_HARDWARE;
        return 1;
    }
    if representative_coverage != 0 && is_valid(process_percent) {
        *out_selected = process_percent;
        *out_source = SOURCE_NATIVE_PROCESSES;
        return 1;
    }
    *out_selected = 0.0;
    *out_source = SOURCE_UNKNOWN;
    0
}

#[no_mangle]
pub extern "C" fn spanky_ai_cpu_load_smooth(
    previous_load: f64,
    raw_load: f64,
    previously_initialized: u8,
    previous_source: u8,
    current_source: u8,
) -> f64 {
    if previously_initialized != 0
        && previous_source == current_source
        && current_source != SOURCE_UNKNOWN
        && is_valid(previous_load)
        && is_valid(raw_load)
    {
        previous_load * 0.68 + raw_load * 0.32
    } else {
        raw_load
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_cpu_load_is_valid(value: f64) -> i32 {
    if is_valid(value) {
        1
    } else {
        0
    }
}

// AiSelfOptimizationPolicy. Acquisition and the five localized state strings
// remain managed; all decisions, timing and arithmetic live here.
fn self_valid_nonnegative(value: f64) -> bool {
    value.is_finite() && value >= 0.0
}

#[no_mangle]
pub extern "C" fn spanky_ai_self_pressure_score(
    cpu_ewma_percent: f64,
    working_set_ewma_mb: f64,
    threads: i32,
    handles: i32,
    ram_growth_mb_per_minute: f64,
    handle_growth_per_minute: f64,
) -> f64 {
    if !self_valid_nonnegative(cpu_ewma_percent)
        || !self_valid_nonnegative(working_set_ewma_mb)
        || !self_valid_nonnegative(ram_growth_mb_per_minute)
        || !self_valid_nonnegative(handle_growth_per_minute)
        || threads < 0
        || handles < 0
    {
        return 10.0;
    }
    let base_pressure = (cpu_ewma_percent / 1.6).max(working_set_ewma_mb / 115.0)
        + (threads - 32).max(0) as f64 / 32.0
        + (handles - 700).max(0) as f64 / 1400.0;
    let growth_pressure = (ram_growth_mb_per_minute - 3.0).max(0.0) / 18.0
        + (handle_growth_per_minute - 15.0).max(0.0) / 250.0;
    (base_pressure + growth_pressure.min(0.75)).clamp(0.0, 10.0)
}

#[no_mangle]
pub extern "C" fn spanky_ai_self_requires_ewma_reset(
    cpu: f64,
    working_set: f64,
    ram_growth: f64,
    handle_growth: f64,
) -> i32 {
    i32::from(
        !cpu.is_finite()
            || !working_set.is_finite()
            || !ram_growth.is_finite()
            || !handle_growth.is_finite(),
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_self_is_pressured(
    pressure_score: f64,
    managed_memory_mb: f64,
    ram_growth_mb_per_minute: f64,
    handle_growth_per_minute: f64,
) -> i32 {
    i32::from(
        !self_valid_nonnegative(pressure_score)
            || pressure_score > 10.0
            || !self_valid_nonnegative(managed_memory_mb)
            || !self_valid_nonnegative(ram_growth_mb_per_minute)
            || !self_valid_nonnegative(handle_growth_per_minute)
            || pressure_score >= 1.15
            || managed_memory_mb >= 80.0
            || ram_growth_mb_per_minute >= 12.0
            || handle_growth_per_minute >= 120.0,
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_self_is_calm(
    pressure_score: f64,
    managed_memory_mb: f64,
    ram_growth_mb_per_minute: f64,
    handle_growth_per_minute: f64,
) -> i32 {
    // Deliberately NOT the negation of IsPressured: retain the hysteresis gap.
    i32::from(
        self_valid_nonnegative(pressure_score)
            && pressure_score <= 10.0
            && self_valid_nonnegative(managed_memory_mb)
            && self_valid_nonnegative(ram_growth_mb_per_minute)
            && self_valid_nonnegative(handle_growth_per_minute)
            && pressure_score <= 0.70
            && managed_memory_mb <= 55.0
            && ram_growth_mb_per_minute <= 2.0
            && handle_growth_per_minute <= 15.0,
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_self_sampling_interval_ms(workload: i32) -> i32 {
    match workload {
        3 => 45_000,
        1 | 2 => 30_000,
        _ => 60_000,
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_self_requires_fresh_baseline(
    last_sample_ticks: i64,
    now_ticks: i64,
    previously_enabled_true: u8,
) -> i32 {
    // DateTime equality/subtraction ignore Kind. Both nullable false and null
    // cross the ABI as zero; only an explicitly true prior state is enabled.
    i32::from(
        previously_enabled_true == 0
            || last_sample_ticks == 0
            || now_ticks < last_sample_ticks
            || now_ticks as i128 - last_sample_ticks as i128 > 6_000_000_000,
    )
}

fn self_monotonic_elapsed_ms(
    previous_ticks: i64,
    current_ticks: i64,
    frequency: i64,
) -> Option<f64> {
    if previous_ticks <= 0 || current_ticks <= previous_ticks || frequency <= 0 {
        return None;
    }
    // Preserve current - (double)previous, NOT (double)(current - previous).
    // Beyond 2^53, distinct counters may round to the same double and be invalid.
    let result = (current_ticks as f64 - previous_ticks as f64) * 1000.0 / frequency as f64;
    if !result.is_finite() || result <= 0.0 || result > 600_000.0 {
        return None;
    }
    Some(result.max(1.0))
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_self_try_monotonic_elapsed_ms(
    previous_ticks: i64,
    current_ticks: i64,
    frequency: i64,
    out_elapsed_ms: *mut f64,
) -> i32 {
    if out_elapsed_ms.is_null() {
        return 0;
    }
    *out_elapsed_ms = 0.0;
    match self_monotonic_elapsed_ms(previous_ticks, current_ticks, frequency) {
        Some(elapsed) => {
            *out_elapsed_ms = elapsed;
            1
        }
        None => 0,
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_self_requires_monotonic_baseline(
    previous_ticks: i64,
    current_ticks: i64,
    frequency: i64,
    previously_enabled_true: u8,
) -> i32 {
    i32::from(
        previously_enabled_true == 0
            || self_monotonic_elapsed_ms(previous_ticks, current_ticks, frequency).is_none(),
    )
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_self_try_process_cpu_percent(
    previous_cpu_ticks: i64,
    current_cpu_ticks: i64,
    elapsed_ms: f64,
    logical_processors: i32,
    out_percent: *mut f64,
) -> i32 {
    if out_percent.is_null() {
        return 0;
    }
    *out_percent = 0.0;
    if logical_processors < 1
        || !elapsed_ms.is_finite()
        || elapsed_ms <= 0.0
        || elapsed_ms > 600_000.0
        || previous_cpu_ticks < 0
        || current_cpu_ticks < 0
        || current_cpu_ticks < previous_cpu_ticks
    {
        return 0;
    }
    // TimeSpan.TotalMilliseconds clamps at its whole-millisecond upper bound.
    let delta_ms =
        ((current_cpu_ticks - previous_cpu_ticks) as f64 / 10_000.0).min(922_337_203_685_477.0);
    if !delta_ms.is_finite()
        || delta_ms < 0.0
        || delta_ms > elapsed_ms * logical_processors as f64 * 1.05 + 250.0
    {
        return 0;
    }
    *out_percent = (delta_ms / elapsed_ms / logical_processors as f64 * 100.0).clamp(0.0, 100.0);
    1
}

#[no_mangle]
pub extern "C" fn spanky_ai_self_blend_ewma(
    previous: f64,
    observed: f64,
    previous_weight: f64,
    initialized: u8,
) -> f64 {
    if !self_valid_nonnegative(observed)
        || !self_valid_nonnegative(previous_weight)
        || previous_weight > 1.0
        || (initialized != 0 && !self_valid_nonnegative(previous))
    {
        return f64::NAN;
    }
    let blended = if initialized != 0 {
        previous * previous_weight + observed * (1.0 - previous_weight)
    } else {
        observed
    };
    if self_valid_nonnegative(blended) {
        blended
    } else {
        f64::NAN
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_self_apply_workload_floor(interval_seconds: i32, workload: i32) -> i32 {
    match workload {
        4 => interval_seconds.max(180),
        3 => interval_seconds.max(120),
        2 => interval_seconds.max(60),
        0 => interval_seconds.max(120),
        _ => interval_seconds,
    }
}

// State codes: 0 unknown, 1 growing overhead, 2 limiting maintenance,
// 3 less frequent checks, 4 ongoing optimization. C# only maps them to text.
#[no_mangle]
pub extern "C" fn spanky_ai_self_state(
    pressure_score: f64,
    maintenance_interval_seconds: i32,
    ram_growth_mb_per_minute: f64,
    handle_growth_per_minute: f64,
) -> i32 {
    if !self_valid_nonnegative(pressure_score)
        || pressure_score > 10.0
        || !self_valid_nonnegative(ram_growth_mb_per_minute)
        || !self_valid_nonnegative(handle_growth_per_minute)
        || maintenance_interval_seconds <= 0
    {
        return 0;
    }
    if ram_growth_mb_per_minute >= 12.0 || handle_growth_per_minute >= 120.0 {
        return 1;
    }
    if pressure_score >= 1.15 {
        return 2;
    }
    if maintenance_interval_seconds > 60 {
        return 3;
    }
    4
}
