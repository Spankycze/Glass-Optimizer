use super::workload::{
    allows_automation, median_sorted, observation_window_valid, sample_arrays_valid, valid_workload,
};
use super::*;

/// AiMaintenanceOpportunityPolicy.AllowsMeasuredTrial conjunction.
#[no_mangle]
pub extern "C" fn spanky_ai_allows_measured_trial(
    phase: i32,
    allow_background_mutation: u8,
    confidence: i32,
    real_idle: u8,
    game_active: u8,
    workload: i32,
) -> i32 {
    if !valid_workload(workload) || !(0..=2).contains(&phase) {
        return -1;
    }
    let allowed = phase == 2
        && allow_background_mutation != 0
        && confidence >= 72
        && real_idle != 0
        && game_active == 0
        && allows_automation(workload);
    i32::from(allowed)
}

/// AiBackgroundPerformancePolicy.IsComparableQuietSample.
#[no_mangle]
pub extern "C" fn spanky_ai_quiet_sample_admissible(
    game_active: u8,
    real_idle: u8,
    load_percent: f64,
    workload: i32,
) -> i32 {
    if !valid_workload(workload) {
        return -1;
    }
    let admissible = game_active == 0
        && load_percent.is_finite()
        && (0.0..=MAX_QUIET_LOAD).contains(&load_percent)
        && (real_idle != 0 || load_percent <= 3.0 || workload == WL_BACKGROUND);
    i32::from(admissible)
}

/// AiBackgroundPerformancePolicy.HasStableMeasuredPressure. 1 stable, 0 not,
/// -1 invalid arguments. One general implementation matches both the managed
/// 4/5-value fast path and the general ordered path.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_quiet_window_stable(
    ticks: *const i64,
    kinds: *const u8,
    loads: *const f64,
    count: u32,
) -> i32 {
    if !sample_arrays_valid(ticks, kinds, loads, count) {
        return -1;
    }
    if count < REQUIRED_SAMPLES {
        return 0;
    }
    let n = count as usize;
    let ticks = std::slice::from_raw_parts(ticks, n);
    let kinds = std::slice::from_raw_parts(kinds, n);
    let loads = std::slice::from_raw_parts(loads, n);
    let mut chronological = true;
    for i in 0..n {
        if kinds[i] != KIND_UTC
            || !loads[i].is_finite()
            || !(0.0..=MAX_QUIET_LOAD).contains(&loads[i])
        {
            return 0;
        }
        if i != 0 && ticks[i] < ticks[i - 1] {
            chronological = false;
        }
    }
    if chronological {
        if !observation_window_valid(ticks) {
            return 0;
        }
    } else {
        let mut small_stamps = [0i64; SMALL_SAMPLE_CAPACITY];
        let mut heap_stamps = Vec::new();
        let stamps: &mut [i64] = if n <= SMALL_SAMPLE_CAPACITY {
            small_stamps[..n].copy_from_slice(ticks);
            &mut small_stamps[..n]
        } else {
            heap_stamps.extend_from_slice(ticks);
            &mut heap_stamps[..]
        };
        stamps.sort_unstable();
        if !observation_window_valid(stamps) {
            return 0;
        }
    }
    let mut small_values = [0.0f64; SMALL_SAMPLE_CAPACITY];
    let mut heap_values = Vec::new();
    let values: &mut [f64] = if n <= SMALL_SAMPLE_CAPACITY {
        small_values[..n].copy_from_slice(loads);
        &mut small_values[..n]
    } else {
        heap_values.extend_from_slice(loads);
        &mut heap_values[..]
    };
    let median = median_sorted(values);
    let spread = values[n - 1] - values[0];
    i32::from(median >= 0.75 && spread <= 2.0)
}

/// AiBackgroundPerformancePolicy.MedianLoad. Writes the median of finite loads
/// (NaN when none) to `out`. 0 success, -1 invalid arguments.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_quiet_window_median(
    loads: *const f64,
    count: u32,
    out: *mut f64,
) -> i32 {
    if out.is_null() || count > MAX_SAMPLES || (count != 0 && loads.is_null()) {
        return -1;
    }
    let n = count as usize;
    let loads = if n == 0 {
        &[][..]
    } else {
        std::slice::from_raw_parts(loads, n)
    };
    let mut small_values = [0.0f64; SMALL_SAMPLE_CAPACITY];
    let mut heap_values = Vec::new();
    let values: &mut [f64] = if n <= SMALL_SAMPLE_CAPACITY {
        let mut len = 0;
        for &value in loads {
            if value.is_finite() {
                small_values[len] = value;
                len += 1;
            }
        }
        &mut small_values[..len]
    } else {
        heap_values.extend(loads.iter().copied().filter(|v| v.is_finite()));
        &mut heap_values[..]
    };
    *out = if values.is_empty() {
        f64::NAN
    } else {
        median_sorted(values)
    };
    0
}

/// AiBackgroundPerformancePolicy.AddSample decision. Returns 0 clear only,
/// 1 skip (gap too short), 2 append, 3 clear then append (corrupt queue or
/// clock rollback restarts the epoch WITH the new sample), -1 invalid args.
/// Queue mechanics stay managed.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_quiet_append_decision(
    ticks: *const i64,
    kinds: *const u8,
    loads: *const f64,
    count: u32,
    comparable: u8,
    new_ticks: i64,
    new_kind: u8,
    new_load: f64,
) -> i32 {
    if !sample_arrays_valid(ticks, kinds, loads, count) {
        return -1;
    }
    if !quiet_sample_admissible(comparable, new_kind, new_load) {
        return 0;
    }
    if count == 0 {
        return 2;
    }
    // SAFETY: sample_arrays_valid accepted exactly `count` readable samples.
    let samples = quiet_samples(ticks, kinds, loads, count);
    if quiet_queue_corrupt(&samples) {
        return 3;
    }
    match quiet_gap_verdict(samples.ticks[count as usize - 1], new_ticks) {
        GapVerdict::Restart => 3,
        GapVerdict::TooSoon => 1,
        GapVerdict::Append => 2,
    }
}

struct QuietSamples<'a> {
    ticks: &'a [i64],
    kinds: &'a [u8],
    loads: &'a [f64],
}

unsafe fn quiet_samples<'a>(
    ticks: *const i64,
    kinds: *const u8,
    loads: *const f64,
    count: u32,
) -> QuietSamples<'a> {
    let n = count as usize;
    QuietSamples {
        ticks: std::slice::from_raw_parts(ticks, n),
        kinds: std::slice::from_raw_parts(kinds, n),
        loads: std::slice::from_raw_parts(loads, n),
    }
}

fn quiet_sample_admissible(comparable: u8, kind: u8, load: f64) -> bool {
    comparable != 0
        && kind == KIND_UTC
        && load.is_finite()
        && (0.0..=MAX_QUIET_LOAD).contains(&load)
}

fn quiet_queue_corrupt(samples: &QuietSamples<'_>) -> bool {
    if samples.ticks.len() > REQUIRED_SAMPLES as usize {
        return true;
    }
    (0..samples.ticks.len()).any(|index| !quiet_entry_usable(samples, index))
}

fn quiet_entry_usable(samples: &QuietSamples<'_>, index: usize) -> bool {
    let load = samples.loads[index];
    if samples.kinds[index] != KIND_UTC
        || !load.is_finite()
        || !(0.0..=MAX_QUIET_LOAD).contains(&load)
    {
        return false;
    }
    if index == 0 {
        return true;
    }
    let gap = samples.ticks[index] - samples.ticks[index - 1];
    (MIN_SAMPLE_GAP..=MAX_SAMPLE_GAP).contains(&gap)
}

enum GapVerdict {
    Restart,
    TooSoon,
    Append,
}

fn quiet_gap_verdict(last_ticks: i64, new_ticks: i64) -> GapVerdict {
    let gap = new_ticks - last_ticks;
    if !(0..=MAX_SAMPLE_GAP).contains(&gap) {
        return GapVerdict::Restart;
    }
    if gap < MIN_SAMPLE_GAP {
        return GapVerdict::TooSoon;
    }
    GapVerdict::Append
}
