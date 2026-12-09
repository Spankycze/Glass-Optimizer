use super::statistics::{median, noisy, statistics};
use super::*;
pub(super) fn valid_datetime_ticks(ticks: i64) -> bool {
    (0..=MAX_DATETIME_TICKS).contains(&ticks)
}

#[repr(C)]
pub struct PerformanceSample {
    pub(super) ticks: i64,
    pub(super) cpu: f64,
    pub(super) memory: f64,
    pub(super) delay: f64,
    pub(super) fixed_work: f64,
    pub(super) foreground: f64,
    pub(super) temperature: f64,
    pub(super) workload: *const u16,
    pub(super) workload_len: u32,
    pub(super) valid: u8,
    pub(super) temperature_present: u8,
}

// Managed RustNativeCore.AiPerformanceEvidence mirrors this layout field by field.

const _: () = assert!(std::mem::size_of::<PerformanceSample>() == 72);

pub(super) fn sample_blocker(s: &PerformanceSample) -> i32 {
    if s.valid == 0 {
        return 1;
    }
    if s.workload_len == 0 {
        return 2;
    }
    if !s.cpu.is_finite()
        || !s.memory.is_finite()
        || !s.delay.is_finite()
        || !s.fixed_work.is_finite()
        || !s.foreground.is_finite()
        || s.foreground < 0.1
        || s.fixed_work <= 0.0
        || s.memory <= 0.0
        || s.delay < 0.0
    {
        return 3;
    }
    if !(0.5..=35.0).contains(&s.cpu) {
        return 4;
    }
    if s.temperature_present == 0
        || !s.temperature.is_finite()
        || !(-10.0..=125.0).contains(&s.temperature)
    {
        return 5;
    }
    if s.temperature >= 75.0 {
        return 6;
    }
    0
}

pub(super) unsafe fn workload_equal(a: &PerformanceSample, b: &PerformanceSample) -> bool {
    if a.workload_len != b.workload_len {
        return false;
    }
    if a.workload_len == 0 {
        return true;
    }
    // Explicit UTF-16 lengths preserve embedded NULs and unpaired surrogates.
    std::slice::from_raw_parts(a.workload, a.workload_len as usize)
        == std::slice::from_raw_parts(b.workload, b.workload_len as usize)
}

pub(super) unsafe fn window_blocker_prefix(window: &[PerformanceSample]) -> i32 {
    if window.len() < 6 || window[window.len() - 1].ticks - window[0].ticks < 25 * TICKS_PER_SECOND
    {
        return 10;
    }
    if window.iter().any(|s| sample_blocker(s) != 0) {
        return 11;
    }
    if window.windows(2).any(|pair| {
        !(5 * TICKS_PER_SECOND..=45 * TICKS_PER_SECOND).contains(&(pair[1].ticks - pair[0].ticks))
    }) {
        return 12;
    }
    if window
        .iter()
        .skip(1)
        .any(|s| !workload_equal(&window[0], s))
    {
        return 13;
    }
    0
}

pub(super) unsafe fn window_blocker(window: &[PerformanceSample]) -> i32 {
    let blocker = window_blocker_prefix(window);
    if blocker != 0 {
        return blocker;
    }
    if noisy(window) {
        return 14;
    }
    0
}

pub(super) unsafe fn samples<'a>(
    ptr: *const PerformanceSample,
    count: u32,
) -> Option<&'a [PerformanceSample]> {
    if count as usize > MAX_SAMPLES {
        return None;
    }
    if count == 0 {
        return Some(&[]);
    }
    if ptr.is_null() || !ptr.is_aligned() {
        return None;
    }
    let items = std::slice::from_raw_parts(ptr, count as usize);
    if items.iter().any(|s| {
        !(0..=3_155_378_975_999_999_999).contains(&s.ticks)
            || s.valid > 1
            || s.temperature_present > 1
            || (s.workload_len > 0 && (s.workload.is_null() || !s.workload.is_aligned()))
    }) {
        return None;
    }
    Some(items)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_performance_sample_blocker(
    sample: *const PerformanceSample,
) -> i32 {
    match samples(sample, 1) {
        Some(s) => sample_blocker(&s[0]),
        None => -1,
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_performance_window_blocker(
    window: *const PerformanceSample,
    count: u32,
) -> i32 {
    match samples(window, count) {
        Some(s) => window_blocker(s),
        None => -1,
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_performance_window_median(
    window: *const PerformanceSample,
    count: u32,
    metric_index: u32,
    output: *mut f64,
) -> i32 {
    if output.is_null() || !output.is_aligned() || metric_index > 5 {
        return 0;
    }
    let Some(window) = samples(window, count) else {
        return 0;
    };
    if metric_index == 4 && window.iter().any(|s| s.temperature_present == 0) {
        return 0;
    }
    *output = statistics(window, metric_index as usize).0;
    1
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_performance_median(
    input: *const f64,
    count: u32,
    output: *mut f64,
) -> i32 {
    if output.is_null()
        || !output.is_aligned()
        || count as usize > MAX_SAMPLES
        || (count > 0 && (input.is_null() || !input.is_aligned()))
    {
        return 0;
    }
    if count == 0 {
        *output = f64::NAN;
        return 1;
    }
    let input = std::slice::from_raw_parts(input, count as usize);
    if count as usize <= 32 {
        let mut stack = [0.0; 32];
        stack[..count as usize].copy_from_slice(input);
        *output = median(&mut stack[..count as usize]);
        return 1;
    }
    let mut values = input.to_vec();
    *output = median(&mut values);
    1
}
