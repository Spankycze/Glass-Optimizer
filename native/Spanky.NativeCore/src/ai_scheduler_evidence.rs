use std::panic::catch_unwind;

const TICKS_PER_SECOND: i64 = 10_000_000;
const PROBE_INTERVAL_SECONDS: i64 = 15 * 60;
const FAILED_PROBE_RETRY_SECONDS: i64 = 60;
const MAXIMUM_QUICK_RETRIES: i32 = 2;
const EVIDENCE_LIFETIME_TICKS: i64 = 20 * 60 * TICKS_PER_SECOND;
const WAKE_SAMPLE_COUNT: i32 = 16;
const SEVERE_WAKE_JITTER_MS: f64 = 20.0;
const WAKE_PROBE_BUDGET_MS: f64 = 250.0;
const MAX_QUEUED_PROBE_DELAY_SECONDS: f64 = 2.0;
const MAX_PERCENTILE_SAMPLES: u32 = 65_536;
const MAX_DATE_TICKS: i64 = 3_155_378_975_999_999_999;

fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

fn is_eligible(enabled: bool, cpu_load: f64, game_active: bool) -> bool {
    enabled && !game_active && cpu_load.is_finite() && (25.0..=100.0).contains(&cpu_load)
}

fn is_fresh_queued_probe(queued_at: i64, started_at: i64, frequency: i64) -> bool {
    queued_at > 0
        && started_at >= queued_at
        && frequency > 0
        && started_at.checked_sub(queued_at).is_some_and(|elapsed| {
            elapsed as f64 / frequency as f64 <= MAX_QUEUED_PROBE_DELAY_SECONDS
        })
}

fn should_probe(
    enabled: bool,
    cpu_load: f64,
    game_active: bool,
    last_timestamp: i64,
    current_timestamp: i64,
    frequency: i64,
    consecutive_incomplete_probes: i32,
) -> bool {
    if !is_eligible(enabled, cpu_load, game_active) || current_timestamp <= 0 || frequency <= 0 {
        return false;
    }
    if last_timestamp <= 0 || current_timestamp < last_timestamp {
        return true;
    }
    let cadence = if (1..=MAXIMUM_QUICK_RETRIES).contains(&consecutive_incomplete_probes) {
        FAILED_PROBE_RETRY_SECONDS
    } else {
        PROBE_INTERVAL_SECONDS
    };
    (current_timestamp - last_timestamp) as f64 / frequency as f64 >= cadence as f64
}

fn within_wake_probe_budget(elapsed_ms: f64) -> bool {
    elapsed_ms.is_finite() && (0.0..WAKE_PROBE_BUDGET_MS).contains(&elapsed_ms)
}

fn has_complete_bounded_wake_evidence(samples: i32, elapsed_ms: f64) -> bool {
    samples == WAKE_SAMPLE_COUNT && within_wake_probe_budget(elapsed_ms)
}

#[allow(clippy::too_many_arguments)]
fn admission_decision(
    operation: u32,
    a: u8,
    b: f64,
    c: u8,
    d: i64,
    e: i64,
    f: i64,
    g: i32,
) -> Option<i32> {
    let a_flag = flag(a)?;
    let c_flag = flag(c)?;
    let decision = match operation {
        0 if d == 0 && e == 0 && f == 0 && g == 0 => is_eligible(a_flag, b, c_flag),
        1 if a == 0 && b == 0.0 && c == 0 && g == 0 => is_fresh_queued_probe(d, e, f),
        2 => should_probe(a_flag, b, c_flag, d, e, f, g),
        3 if a == 0 && c == 0 && d == 0 && e == 0 && f == 0 && g == 0 => {
            within_wake_probe_budget(b)
        }
        4 if a == 0 && c == 0 && d == 0 && e == 0 && f == 0 => {
            has_complete_bounded_wake_evidence(g, b)
        }
        _ => return None,
    };
    Some(i32::from(decision))
}

fn has_complete_native_evidence(
    captured_ticks: i64,
    cpu_set_count: i32,
    processor_groups: i32,
    efficiency_classes: i32,
    wake_jitter_p95_ms: f64,
    wake_samples: i32,
    high_resolution_timer_available: bool,
) -> bool {
    captured_ticks != 0
        && cpu_set_count > 0
        && processor_groups > 0
        && efficiency_classes > 0
        && high_resolution_timer_available
        && wake_samples == WAKE_SAMPLE_COUNT
        && wake_jitter_p95_ms.is_finite()
        && wake_jitter_p95_ms >= 0.0
}

#[allow(clippy::too_many_arguments)]
fn severe_jitter(
    captured_ticks: i64,
    now_ticks: i64,
    cpu_set_count: i32,
    processor_groups: i32,
    efficiency_classes: i32,
    wake_jitter_p95_ms: f64,
    wake_samples: i32,
    high_resolution_timer_available: bool,
) -> bool {
    captured_ticks != 0
        && now_ticks >= captured_ticks
        && now_ticks
            .checked_sub(captured_ticks)
            .is_some_and(|age| age <= EVIDENCE_LIFETIME_TICKS)
        && has_complete_native_evidence(
            captured_ticks,
            cpu_set_count,
            processor_groups,
            efficiency_classes,
            wake_jitter_p95_ms,
            wake_samples,
            high_resolution_timer_available,
        )
        && wake_jitter_p95_ms >= SEVERE_WAKE_JITTER_MS
}

#[allow(clippy::too_many_arguments)]
fn evidence_decision(
    operation: u32,
    captured_ticks: i64,
    captured_kind: u8,
    now_ticks: i64,
    now_kind: u8,
    cpu_set_count: i32,
    processor_groups: i32,
    efficiency_classes: i32,
    wake_jitter_p95_ms: f64,
    wake_samples: i32,
    high_resolution_timer_available: u8,
    owned_or_restored_reference: u8,
) -> Option<i32> {
    if captured_kind > 2
        || now_kind > 2
        || !(0..=MAX_DATE_TICKS).contains(&captured_ticks)
        || !(0..=MAX_DATE_TICKS).contains(&now_ticks)
    {
        return None;
    }
    let high_resolution = flag(high_resolution_timer_available)?;
    let owned = flag(owned_or_restored_reference)?;
    let decision = match operation {
        0 if now_ticks == 0 && now_kind == 0 && owned_or_restored_reference == 0 => {
            has_complete_native_evidence(
                captured_ticks,
                cpu_set_count,
                processor_groups,
                efficiency_classes,
                wake_jitter_p95_ms,
                wake_samples,
                high_resolution,
            )
        }
        1 if owned_or_restored_reference == 0 => severe_jitter(
            captured_ticks,
            now_ticks,
            cpu_set_count,
            processor_groups,
            efficiency_classes,
            wake_jitter_p95_ms,
            wake_samples,
            high_resolution,
        ),
        2 => {
            !owned
                && severe_jitter(
                    captured_ticks,
                    now_ticks,
                    cpu_set_count,
                    processor_groups,
                    efficiency_classes,
                    wake_jitter_p95_ms,
                    wake_samples,
                    high_resolution,
                )
        }
        _ => return None,
    };
    Some(i32::from(decision))
}

fn percentile95_sorted(values: &[f64]) -> f64 {
    if values.is_empty() {
        return f64::NAN;
    }
    let index = (values.len() - 1) as f64 * 0.95;
    let lower = index.floor() as usize;
    let upper = index.ceil() as usize;
    let left = values[lower];
    let right = values[upper];
    if !left.is_finite() || !right.is_finite() || right < left {
        return f64::NAN;
    }
    left + (right - left) * (index - lower as f64)
}

#[no_mangle]
#[allow(clippy::too_many_arguments)]
pub extern "C" fn spanky_ai_scheduler_admission(
    operation: u32,
    a: u8,
    b: f64,
    c: u8,
    d: i64,
    e: i64,
    f: i64,
    g: i32,
) -> i32 {
    catch_unwind(|| admission_decision(operation, a, b, c, d, e, f, g))
        .unwrap_or(None)
        .unwrap_or(-1)
}

#[no_mangle]
#[allow(clippy::too_many_arguments)]
pub extern "C" fn spanky_ai_scheduler_evidence(
    operation: u32,
    captured_ticks: i64,
    captured_kind: u8,
    now_ticks: i64,
    now_kind: u8,
    cpu_set_count: i32,
    processor_groups: i32,
    efficiency_classes: i32,
    wake_jitter_p95_ms: f64,
    wake_samples: i32,
    high_resolution_timer_available: u8,
    owned_or_restored_reference: u8,
) -> i32 {
    catch_unwind(|| {
        evidence_decision(
            operation,
            captured_ticks,
            captured_kind,
            now_ticks,
            now_kind,
            cpu_set_count,
            processor_groups,
            efficiency_classes,
            wake_jitter_p95_ms,
            wake_samples,
            high_resolution_timer_available,
            owned_or_restored_reference,
        )
    })
    .unwrap_or(None)
    .unwrap_or(-1)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_scheduler_percentile95(
    values: *const f64,
    count: u32,
    result: *mut f64,
) -> i32 {
    catch_unwind(|| {
        if result.is_null() || !result.is_aligned() {
            return -1;
        }
        if count == 0 {
            // SAFETY: The caller owns a valid, aligned `f64` slot for the full call.
            result.write(f64::NAN);
            return 1;
        }
        if count > MAX_PERCENTILE_SAMPLES || values.is_null() || !values.is_aligned() {
            return -1;
        }
        // SAFETY: The caller owns `count` aligned `f64` values for the full call.
        let values = std::slice::from_raw_parts(values, count as usize);
        // SAFETY: The result pointer was checked above and is not aliased by the input slice contract.
        result.write(percentile95_sorted(values));
        1
    })
    .unwrap_or(-1)
}
