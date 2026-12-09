//! CPU, memory, temperature and fixed-work derivations for the A/B/A windows.

use super::{MAX_DATETIME_TICKS, TICKS_PER_SECOND};

const CPU_COMPARISON_WINDOW_TICKS: i64 = 60 * TICKS_PER_SECOND;
const TELEMETRY_FRESH_TICKS: i64 = 30 * TICKS_PER_SECOND;

fn valid_datetime_ticks(ticks: i64) -> bool {
    (0..=MAX_DATETIME_TICKS).contains(&ticks)
}

#[no_mangle]
pub extern "C" fn spanky_ai_sample_cpu(
    warmed: u8,
    idle: u64,
    previous_idle: u64,
    total: u64,
    previous_total: u64,
) -> f64 {
    if warmed != 1 || total <= previous_total || idle < previous_idle {
        return f64::NAN;
    }
    ((1.0 - (idle - previous_idle) as f64 / (total - previous_total) as f64) * 100.0)
        .clamp(0.0, 100.0)
}

#[no_mangle]
pub extern "C" fn spanky_ai_process_cpu(
    delta_ticks: i64,
    elapsed_ticks: i64,
    processors: i32,
) -> f64 {
    if delta_ticks <= 0 || processors <= 0 {
        return f64::NAN;
    }
    let elapsed = (elapsed_ticks as f64 / 10_000_000.0).max(0.1);
    (delta_ticks as f64 / 10_000_000.0) / elapsed / processors as f64 * 100.0
}

#[no_mangle]
pub extern "C" fn spanky_ai_sample_coverage(
    warmed: u8,
    cpu_readable: u8,
    memory_readable: u8,
    memory_valid: u8,
    accumulator_valid: u8,
    cpu: f64,
    total: f64,
) -> i32 {
    if [
        warmed,
        cpu_readable,
        memory_readable,
        memory_valid,
        accumulator_valid,
    ]
    .iter()
    .any(|&b| b > 1)
    {
        return -1;
    }
    if accumulator_valid == 0 {
        return 4;
    }
    if warmed != 0 && cpu > 1.0 && total < cpu * 0.4 {
        return 3;
    }
    if memory_readable == 0 || memory_valid == 0 {
        return 2;
    }
    if warmed == 0 || cpu_readable == 0 {
        return 1;
    }
    0
}

/// Gate for the SystemTimes delta: both reads must be usable, the clock must
/// have advanced inside the 60 s window and the counters must stay monotonic.
/// Returns 1 when comparable, 0 when the sample must not be trusted and -1 for
/// evidence the managed caller should not have produced.
#[no_mangle]
pub extern "C" fn spanky_ai_sample_cpu_comparable(
    previous_readable: u8,
    previous_ticks: i64,
    now_ticks: i64,
    previous_total: u64,
    total: u64,
    previous_idle: u64,
    idle: u64,
) -> i32 {
    if previous_readable > 1
        || !valid_datetime_ticks(previous_ticks)
        || !valid_datetime_ticks(now_ticks)
    {
        return -1;
    }
    let comparable = previous_readable == 1
        && previous_ticks != 0
        && now_ticks > previous_ticks
        && now_ticks.wrapping_sub(previous_ticks) <= CPU_COMPARISON_WINDOW_TICKS
        && total > previous_total
        && idle >= previous_idle
        && idle - previous_idle <= total - previous_total;
    i32::from(comparable)
}

/// Used-memory derivation from the global memory status. An absent provider or
/// an inconsistent pair is NaN, never a zeroed reading.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_sample_used_memory_mb(
    total_bytes: u64,
    available_bytes: u64,
    output: *mut f64,
) -> i32 {
    if output.is_null() || !output.is_aligned() {
        return -1;
    }
    if total_bytes == 0 || available_bytes > total_bytes {
        *output = f64::NAN;
        return 0;
    }
    *output = (total_bytes - available_bytes) as f64 / 1_048_576.0;
    1
}

/// Telemetry older than the 30 s freshness window, or a reading the provider
/// never produced, is null. A NaN-valued reading stays present because the A/B/A
/// guards distinguish it from an absent one.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_sample_temperature(
    now_ticks: i64,
    updated_ticks: i64,
    temperature_present: u8,
    temperature: f64,
    output: *mut f64,
) -> i32 {
    if temperature_present > 1
        || !valid_datetime_ticks(now_ticks)
        || !valid_datetime_ticks(updated_ticks)
        || output.is_null()
        || !output.is_aligned()
    {
        return -1;
    }
    *output = f64::NAN;
    // DateTime subtraction compares ticks only, so a rolled-back clock reads fresh.
    if now_ticks.wrapping_sub(updated_ticks) >= TELEMETRY_FRESH_TICKS || temperature_present == 0 {
        return 0;
    }
    *output = temperature;
    1
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_fixed_work(output: *mut u32) -> i32 {
    if output.is_null() || !output.is_aligned() {
        return 0;
    }
    let mut value = std::hint::black_box(0x5f3759dfu32);
    for _ in 0..500000 {
        value ^= value << 13;
        value ^= value >> 17;
        value ^= value << 5;
    }
    *output = std::hint::black_box(value);
    1
}
