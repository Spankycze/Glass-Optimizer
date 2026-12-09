//! Quiet-sample admission: whether a background sample is comparable, whether a
//! measured window is stable, its median load and the append decision. Queue
//! mechanics stay managed.

use super::{KIND_UTC, TICKS_PER_SECOND, WL_BACKGROUND, valid_workload};

const MIN_SAMPLE_GAP: i64 = 20 * TICKS_PER_SECOND;
const MAX_SAMPLE_GAP: i64 = 300 * TICKS_PER_SECOND;
const MIN_WINDOW: i64 = 120 * TICKS_PER_SECOND;
const MAX_WINDOW: i64 = 1200 * TICKS_PER_SECOND;
const MAX_QUIET_LOAD: f64 = 5.0;
const REQUIRED_SAMPLES: u32 = 4;
const MAX_SAMPLES: u32 = 4096;
const SMALL_SAMPLE_CAPACITY: usize = 32;

fn median_sorted(values: &mut [f64]) -> f64 {
    values.sort_by(|a, b| a.partial_cmp(b).unwrap_or(std::cmp::Ordering::Equal));
    let n = values.len();
    if n.is_multiple_of(2) {
        (values[n / 2 - 1] + values[n / 2]) / 2.0
    } else {
        values[n / 2]
    }
}

fn observation_window_valid(stamps: &[i64]) -> bool {
    let observed = stamps[stamps.len() - 1] - stamps[0];
    if !(MIN_WINDOW..=MAX_WINDOW).contains(&observed) {
        return false;
    }
    stamps
        .windows(2)
        .all(|pair| (MIN_SAMPLE_GAP..=MAX_SAMPLE_GAP).contains(&(pair[1] - pair[0])))
}

unsafe fn sample_arrays_valid(
    ticks: *const i64,
    kinds: *const u8,
    loads: *const f64,
    count: u32,
) -> bool {
    if count > MAX_SAMPLES {
        return false;
    }
    if count == 0 {
        return true;
    }
    !ticks.is_null() && !kinds.is_null() && !loads.is_null()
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
    if comparable == 0
        || new_kind != KIND_UTC
        || !new_load.is_finite()
        || !(0.0..=MAX_QUIET_LOAD).contains(&new_load)
    {
        return 0;
    }
    if count != 0 {
        let n = count as usize;
        let ticks = std::slice::from_raw_parts(ticks, n);
        let kinds = std::slice::from_raw_parts(kinds, n);
        let loads = std::slice::from_raw_parts(loads, n);
        let mut corrupt = count > REQUIRED_SAMPLES;
        if !corrupt {
            for i in 0..n {
                if kinds[i] != KIND_UTC
                    || !loads[i].is_finite()
                    || !(0.0..=MAX_QUIET_LOAD).contains(&loads[i])
                {
                    corrupt = true;
                    break;
                }
                if i != 0 {
                    let gap = ticks[i] - ticks[i - 1];
                    if !(MIN_SAMPLE_GAP..=MAX_SAMPLE_GAP).contains(&gap) {
                        corrupt = true;
                        break;
                    }
                }
            }
        }
        if corrupt {
            return 3;
        }
        let gap = new_ticks - ticks[n - 1];
        if !(0..=MAX_SAMPLE_GAP).contains(&gap) {
            return 3;
        }
        if gap < MIN_SAMPLE_GAP {
            return 1;
        }
    }
    2
}
