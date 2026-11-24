use std::mem::size_of;

const BUCKETS: usize = 7 * 24;
const ALPHA: f64 = 0.05;
const MIN_SAMPLES: i32 = 30;
const BUSY_THRESHOLD: f64 = 0.70;

#[repr(C)]
pub struct AiWorkloadForecast {
    active: [f64; BUCKETS],
    game: [f64; BUCKETS],
    count: [i32; BUCKETS],
}

impl Default for AiWorkloadForecast {
    fn default() -> Self {
        Self {
            active: [0.0; BUCKETS],
            game: [0.0; BUCKETS],
            count: [0; BUCKETS],
        }
    }
}

#[repr(C)]
#[derive(Default)]
pub struct AiWorkloadForecastStatistics {
    pub learned_hours: i32,
    pub busy_hours: i32,
    pub quiet_hours: i32,
    pub avg_activity: f64,
}

const _: () = assert!(size_of::<AiWorkloadForecastStatistics>() == 24);

#[no_mangle]
pub extern "C" fn spanky_ai_workload_forecast_create() -> *mut AiWorkloadForecast {
    Box::into_raw(Box::new(AiWorkloadForecast::default()))
}

/// # Safety
/// `handle` must be null or a pointer returned by `spanky_ai_workload_forecast_create`.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_workload_forecast_destroy(handle: *mut AiWorkloadForecast) {
    if handle.is_null() {
        return;
    }
    // SAFETY: the caller guarantees that this is the live allocation from create.
    drop(Box::from_raw(handle));
}

/// # Safety
/// `handle` must be live. The three arrays must each contain 168 readable,
/// aligned elements and must not overlap the forecast allocation.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_workload_forecast_load(
    handle: *mut AiWorkloadForecast,
    active: *const f64,
    game: *const f64,
    count: *const i32,
    active_len: u32,
    game_len: u32,
    count_len: u32,
) -> i32 {
    if handle.is_null()
        || !handle.is_aligned()
        || active.is_null()
        || !active.is_aligned()
        || game.is_null()
        || !game.is_aligned()
        || count.is_null()
        || !count.is_aligned()
        || active_len as usize != BUCKETS
        || game_len as usize != BUCKETS
        || count_len as usize != BUCKETS
    {
        return 0;
    }

    // SAFETY: the caller guarantees 168 readable, aligned, non-overlapping elements.
    let active = std::slice::from_raw_parts(active, BUCKETS);
    // SAFETY: the caller guarantees 168 readable, aligned, non-overlapping elements.
    let game = std::slice::from_raw_parts(game, BUCKETS);
    // SAFETY: the caller guarantees 168 readable, aligned, non-overlapping elements.
    let count = std::slice::from_raw_parts(count, BUCKETS);
    if active
        .iter()
        .any(|value| !value.is_finite() || !(0.0..=1.0).contains(value))
        || game
            .iter()
            .any(|value| !value.is_finite() || !(0.0..=1.0).contains(value))
        || count.iter().any(|value| *value < 0)
    {
        return 0;
    }

    // SAFETY: the handle is live and the input arrays do not overlap it.
    let state = &mut *handle;
    // SAFETY: both arrays have 168 elements and do not overlap.
    std::ptr::copy_nonoverlapping(active.as_ptr(), state.active.as_mut_ptr(), BUCKETS);
    // SAFETY: both arrays have 168 elements and do not overlap.
    std::ptr::copy_nonoverlapping(game.as_ptr(), state.game.as_mut_ptr(), BUCKETS);
    // SAFETY: both arrays have 168 elements and do not overlap.
    std::ptr::copy_nonoverlapping(count.as_ptr(), state.count.as_mut_ptr(), BUCKETS);
    1
}

/// # Safety
/// `handle` must be live and `bucket` must be in `0..168`. The flags must be 0 or 1.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_workload_forecast_add(
    handle: *mut AiWorkloadForecast,
    bucket: i32,
    active: u8,
    game: u8,
) -> i32 {
    if handle.is_null() || !handle.is_aligned() || active > 1 || game > 1 {
        return 0;
    }
    let Some(bucket) = bucket_index(bucket) else {
        return 0;
    };

    // SAFETY: the caller guarantees a live forecast allocation.
    let state = &mut *handle;
    if state.count[bucket] == 0 {
        state.active[bucket] = f64::from(active);
        state.game[bucket] = f64::from(game);
    } else {
        state.active[bucket] += ALPHA * (f64::from(active) - state.active[bucket]);
        state.game[bucket] += ALPHA * (f64::from(game) - state.game[bucket]);
    }
    state.count[bucket] = state.count[bucket].saturating_add(1);
    1
}

/// # Safety
/// `handle` must be live and both buckets must be in `0..168`.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_workload_forecast_expects_activity_soon(
    handle: *const AiWorkloadForecast,
    current_bucket: i32,
    next_bucket: i32,
) -> i32 {
    if handle.is_null() || !handle.is_aligned() {
        return -1;
    }
    let (Some(current_bucket), Some(next_bucket)) =
        (bucket_index(current_bucket), bucket_index(next_bucket))
    else {
        return -1;
    };

    // SAFETY: the caller guarantees a live forecast allocation.
    let state = &*handle;
    i32::from(is_busy(state, current_bucket) || is_busy(state, next_bucket))
}

/// # Safety
/// `handle` must be live. `output` must point to one writable, aligned statistics struct.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_workload_forecast_get_statistics(
    handle: *const AiWorkloadForecast,
    output: *mut AiWorkloadForecastStatistics,
) -> i32 {
    if handle.is_null() || !handle.is_aligned() || output.is_null() || !output.is_aligned() {
        return 0;
    }

    // SAFETY: the caller guarantees a live forecast allocation.
    let state = &*handle;
    let mut statistics = AiWorkloadForecastStatistics::default();
    let mut total_activity = 0.0;
    let mut activity_count = 0;
    for bucket in 0..BUCKETS {
        if state.count[bucket] < MIN_SAMPLES {
            continue;
        }
        statistics.learned_hours += 1;
        let activity = state.active[bucket].max(state.game[bucket]);
        total_activity += activity;
        activity_count += 1;
        if activity >= BUSY_THRESHOLD {
            statistics.busy_hours += 1;
        } else if activity < 0.3 {
            statistics.quiet_hours += 1;
        }
    }
    statistics.avg_activity = if activity_count == 0 {
        0.0
    } else {
        total_activity / activity_count as f64
    };

    // SAFETY: the output pointer was validated above and remains valid for this write.
    output.write(statistics);
    1
}

/// # Safety
/// `handle` must be live. The three output arrays must each contain 168 writable,
/// aligned elements and must not overlap the forecast allocation.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_workload_forecast_read_state(
    handle: *const AiWorkloadForecast,
    active: *mut f64,
    game: *mut f64,
    count: *mut i32,
    active_len: u32,
    game_len: u32,
    count_len: u32,
) -> i32 {
    if handle.is_null()
        || !handle.is_aligned()
        || active.is_null()
        || !active.is_aligned()
        || game.is_null()
        || !game.is_aligned()
        || count.is_null()
        || !count.is_aligned()
        || active_len as usize != BUCKETS
        || game_len as usize != BUCKETS
        || count_len as usize != BUCKETS
    {
        return 0;
    }

    // SAFETY: the caller guarantees a live forecast allocation.
    let state = &*handle;
    // SAFETY: both arrays have 168 elements and do not overlap.
    std::ptr::copy_nonoverlapping(state.active.as_ptr(), active, BUCKETS);
    // SAFETY: both arrays have 168 elements and do not overlap.
    std::ptr::copy_nonoverlapping(state.game.as_ptr(), game, BUCKETS);
    // SAFETY: both arrays have 168 elements and do not overlap.
    std::ptr::copy_nonoverlapping(state.count.as_ptr(), count, BUCKETS);
    1
}

fn bucket_index(bucket: i32) -> Option<usize> {
    (bucket >= 0 && (bucket as usize) < BUCKETS).then_some(bucket as usize)
}

fn is_busy(state: &AiWorkloadForecast, bucket: usize) -> bool {
    if state.count[bucket] < MIN_SAMPLES {
        return false;
    }
    let probability = state.active[bucket].max(state.game[bucket]);
    if probability < BUSY_THRESHOLD {
        return false;
    }
    let standard_error =
        ((probability * (1.0 - probability)).max(0.0) / state.count[bucket] as f64).sqrt();
    probability - 1.28 * standard_error >= BUSY_THRESHOLD - 0.10
}
