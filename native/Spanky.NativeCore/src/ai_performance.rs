use std::cmp::Ordering;

const MAX_SAMPLES: usize = 4096;
const TICKS_PER_SECOND: i64 = 10_000_000;
const MAX_DATETIME_TICKS: i64 = 3_155_378_975_999_999_999;
const CPU_COMPARISON_WINDOW_TICKS: i64 = 60 * TICKS_PER_SECOND;
const TELEMETRY_FRESH_TICKS: i64 = 30 * TICKS_PER_SECOND;

fn valid_datetime_ticks(ticks: i64) -> bool {
    (0..=MAX_DATETIME_TICKS).contains(&ticks)
}

#[repr(C)]
pub struct PerformanceSample {
    ticks: i64,
    cpu: f64,
    memory: f64,
    delay: f64,
    fixed_work: f64,
    foreground: f64,
    temperature: f64,
    workload: *const u16,
    workload_len: u32,
    valid: u8,
    temperature_present: u8,
}

// Managed RustNativeCore.AiPerformanceEvidence mirrors this layout field by field.
const _: () = assert!(std::mem::size_of::<PerformanceSample>() == 72);

fn sample_blocker(s: &PerformanceSample) -> i32 {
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

fn number_order(a: &f64, b: &f64) -> Ordering {
    match (a.is_nan(), b.is_nan()) {
        (true, true) => Ordering::Equal,
        (true, false) => Ordering::Less,
        (false, true) => Ordering::Greater,
        (false, false) => a.partial_cmp(b).unwrap_or(Ordering::Equal),
    }
}

fn median(values: &mut [f64]) -> f64 {
    if values.is_empty() {
        return f64::NAN;
    }
    values.sort_by(number_order);
    let mid = values.len() / 2;
    if values.len().is_multiple_of(2) {
        (values[mid - 1] + values[mid]) / 2.0
    } else {
        values[mid]
    }
}

fn median_mad(values: &mut [f64]) -> (f64, f64) {
    let med = median(values);
    for value in values.iter_mut() {
        *value = (*value - med).abs();
    }
    (med, median(values))
}

fn metric(s: &PerformanceSample, index: usize) -> f64 {
    match index {
        0 => s.fixed_work,
        1 => s.cpu,
        2 => s.memory,
        3 => s.foreground,
        4 => s.temperature,
        5 => s.delay,
        _ => unreachable!(),
    }
}

fn statistics(window: &[PerformanceSample], index: usize) -> (f64, f64) {
    let mut stack = [0.0; 32];
    let mut heap = Vec::new();
    let values = if window.len() <= stack.len() {
        &mut stack[..window.len()]
    } else {
        heap.resize(window.len(), 0.0);
        &mut heap
    };
    for (value, sample) in values.iter_mut().zip(window) {
        *value = metric(sample, index);
    }
    median_mad(values)
}

fn noisy(window: &[PerformanceSample]) -> bool {
    let (fixed, fixed_mad) = statistics(window, 0);
    let (cpu, cpu_mad) = statistics(window, 3);
    fixed_mad > fixed * 0.08 || cpu_mad > 0.5_f64.max(cpu * 0.15)
}

unsafe fn workload_equal(a: &PerformanceSample, b: &PerformanceSample) -> bool {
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

unsafe fn window_blocker_prefix(window: &[PerformanceSample]) -> i32 {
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

unsafe fn window_blocker(window: &[PerformanceSample]) -> i32 {
    let blocker = window_blocker_prefix(window);
    if blocker != 0 {
        return blocker;
    }
    if noisy(window) {
        return 14;
    }
    0
}

unsafe fn samples<'a>(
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

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_performance_compare(
    baseline: *const PerformanceSample,
    baseline_count: u32,
    candidate: *const PerformanceSample,
    candidate_count: u32,
    reference: *const PerformanceSample,
    reference_count: u32,
    improvement: *mut f64,
) -> i32 {
    if baseline_count > 16 || candidate_count > 16 || reference_count > 16 {
        return compare_general(
            baseline,
            baseline_count,
            candidate,
            candidate_count,
            reference,
            reference_count,
            improvement,
        );
    }
    if improvement.is_null() || !improvement.is_aligned() {
        return -1;
    }
    *improvement = 0.0;
    let (Some(baseline), Some(candidate), Some(reference)) = (
        samples(baseline, baseline_count),
        samples(candidate, candidate_count),
        samples(reference, reference_count),
    ) else {
        return -1;
    };
    let mut stats = [[(0.0, 0.0); 6]; 3];
    for (w, window) in [baseline, candidate, reference].iter().enumerate() {
        let blocker = window_blocker_prefix(window);
        if blocker != 0 {
            return blocker;
        }
        let fixed = statistics(window, 0);
        let foreground = statistics(window, 3);
        if fixed.1 > fixed.0 * 0.08 || foreground.1 > 0.5_f64.max(foreground.0 * 0.15) {
            return 14;
        }
        stats[w][0] = fixed;
        stats[w][3] = foreground;
    }
    if baseline[baseline.len() - 1].ticks >= candidate[0].ticks
        || candidate[candidate.len() - 1].ticks >= reference[0].ticks
    {
        return 15;
    }
    if !workload_equal(&baseline[0], &candidate[0]) || !workload_equal(&baseline[0], &reference[0])
    {
        return 16;
    }
    for (w, window) in [baseline, candidate, reference].iter().enumerate() {
        let stat = stats[w][0];
        if !stat.0.is_finite() || !stat.1.is_finite() {
            return -1;
        }
        stats[w][1] = statistics(window, 1);
        let stat = stats[w][1];
        if !stat.0.is_finite() || !stat.1.is_finite() {
            return -1;
        }
        stats[w][2] = statistics(window, 2);
        let stat = stats[w][2];
        if !stat.0.is_finite() || !stat.1.is_finite() {
            return -1;
        }
        let stat = stats[w][3];
        if !stat.0.is_finite() || !stat.1.is_finite() {
            return -1;
        }
        stats[w][4] = statistics(window, 4);
        let stat = stats[w][4];
        if !stat.0.is_finite() || !stat.1.is_finite() {
            return -1;
        }
        stats[w][5] = statistics(window, 5);
        let stat = stats[w][5];
        if !stat.0.is_finite() || !stat.1.is_finite() {
            return -1;
        }
    }
    performance_result(&stats, &mut *improvement)
}

fn performance_result(stats: &[[(f64, f64); 6]; 3], improvement: &mut f64) -> i32 {
    let med = |w: usize, m: usize| stats[w][m].0;
    let (a, b, r) = (med(0, 0), med(1, 0), med(2, 0));
    let (cpu_a, cpu_b, cpu_r) = (med(0, 1), med(1, 1), med(2, 1));
    let (mem_a, mem_b, mem_r) = (med(0, 2), med(1, 2), med(2, 2));
    let (fg_a, fg_b, fg_r) = (med(0, 3), med(1, 3), med(2, 3));
    if (fg_b - fg_a).abs() > 1.0_f64.max(fg_a * 0.2)
        || (fg_r - fg_a).abs() > 1.0_f64.max(fg_a * 0.2)
    {
        return 21;
    }
    if cpu_b > cpu_a + 2.0_f64.max(cpu_a * 0.15) {
        return 22;
    }
    if (cpu_r - cpu_a).abs() > 2.0_f64.max(cpu_a * 0.2) {
        return 23;
    }
    if mem_b > mem_a + 128.0_f64.max(mem_a * 0.03) {
        return 24;
    }
    if (mem_r - mem_a).abs() > 128.0_f64.max(mem_a * 0.03) {
        return 25;
    }
    if (r - a).abs() > a * 0.07 {
        return 26;
    }
    if (med(2, 4) - med(0, 4)).abs() > 3.0 || (med(1, 4) - med(0, 4)).abs() > 5.0 {
        return 27;
    }
    if med(1, 5) > med(0, 5) + 1.0_f64.max(med(0, 5) * 0.15) {
        return 28;
    }
    if (med(2, 5) - med(0, 5)).abs() > 1.0_f64.max(med(0, 5) * 0.20) {
        return 29;
    }
    let noise = stats[0][0].1.max(stats[1][0].1).max(stats[2][0].1);
    let gain = (a.min(r) - b) / a.min(r) * 100.0;
    if !gain.is_finite() {
        return -1;
    }
    if gain < 10.0 || a.min(r) - b < 0.25_f64.max(noise * 4.0) {
        return 30;
    }
    *improvement = gain;
    0
}

unsafe fn compare_general(
    baseline: *const PerformanceSample,
    baseline_count: u32,
    candidate: *const PerformanceSample,
    candidate_count: u32,
    reference: *const PerformanceSample,
    reference_count: u32,
    improvement: *mut f64,
) -> i32 {
    if improvement.is_null() || !improvement.is_aligned() {
        return -1;
    }
    *improvement = 0.0;
    let (Some(baseline), Some(candidate), Some(reference)) = (
        samples(baseline, baseline_count),
        samples(candidate, candidate_count),
        samples(reference, reference_count),
    ) else {
        return -1;
    };
    for window in [baseline, candidate, reference] {
        let blocker = window_blocker(window);
        if blocker != 0 {
            return blocker;
        }
    }
    if baseline[baseline.len() - 1].ticks >= candidate[0].ticks
        || candidate[candidate.len() - 1].ticks >= reference[0].ticks
    {
        return 15;
    }
    if !workload_equal(&baseline[0], &candidate[0]) || !workload_equal(&baseline[0], &reference[0])
    {
        return 16;
    }
    let mut stats = [[(0.0, 0.0); 6]; 3];
    for (w, window) in [baseline, candidate, reference].iter().enumerate() {
        for (m, stat) in stats[w].iter_mut().enumerate() {
            *stat = statistics(window, m);
            if !stat.0.is_finite() || !stat.1.is_finite() {
                return -1;
            }
        }
    }
    performance_result(&stats, &mut *improvement)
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

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_epp_preflight(
    first: *const PerformanceSample,
    first_kind: u8,
    second: *const PerformanceSample,
    second_kind: u8,
    monotonic: u8,
) -> i32 {
    if first_kind > 2 || second_kind > 2 || monotonic > 1 {
        return -1;
    }
    let (Some(first), Some(second)) = (samples(first, 1), samples(second, 1)) else {
        return -1;
    };
    let (first, second) = (&first[0], &second[0]);
    if sample_blocker(first) != 0
        || sample_blocker(second) != 0
        || first_kind != 1
        || second_kind != 1
    {
        return 0;
    }
    if monotonic == 0 {
        const MAX_DATE: i64 = 3_155_378_975_999_999_999;
        if first.ticks > MAX_DATE - 50_000_000 {
            return -3;
        }
        if second.ticks < first.ticks + 50_000_000 {
            return 0;
        }
        if first.ticks > MAX_DATE - 350_000_000 {
            return -3;
        }
        if second.ticks > first.ticks + 350_000_000 {
            return 0;
        }
    }
    i32::from(
        workload_equal(first, second)
            && (second.foreground - first.foreground).abs() <= 1.0_f64.max(first.foreground * 0.20)
            && (second.cpu - first.cpu).abs() <= 4.0_f64.max(first.cpu * 0.25)
            && (second.fixed_work - first.fixed_work).abs()
                <= 0.15_f64.max(first.fixed_work * 0.15),
    )
}

#[no_mangle]
pub extern "C" fn spanky_ai_epp_opportunity_timing(
    query: u32,
    first: i64,
    now: i64,
    frequency: i64,
    desired: u8,
    actual: u8,
    first_kind: u8,
    now_kind: u8,
) -> i32 {
    if desired > 1 || actual > 1 || first_kind > 2 || now_kind > 2 {
        return -1;
    }
    let elapsed = (now as f64 - first as f64) / frequency as f64;
    match query {
        0 => {
            i32::from(first > 0 && frequency > 0 && now >= first && (5.0..=35.0).contains(&elapsed))
        }
        1 => i32::from(now > 0 && first >= 0 && (first == 0 || now >= first)),
        2 => i32::from(
            desired == 1
                && actual == 1
                && first > 0
                && frequency > 0
                && now >= first
                && elapsed >= 15.0,
        ),
        3 => i32::from(
            desired == 1
                && actual == 1
                && first_kind == 1
                && now_kind == 1
                && first != 0
                && now >= first
                && (now as i128 - first as i128) >= 150_000_000,
        ),
        _ => -1,
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_epp_preflight_deadline(
    current: i64,
    frequency: i64,
    delay_ticks: i64,
) -> i64 {
    if current > 0 && frequency > 0 && delay_ticks > 0 {
        let offset = delay_ticks as f64 / 10_000_000.0 * frequency as f64;
        if offset < (i64::MAX - current) as f64 {
            return current.wrapping_add(offset.ceil() as i64);
        }
    }
    i64::MAX
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_epp_preflight_delay(
    valid: u8,
    cpu: f64,
    reason: *const u16,
    reason_len: i32,
) -> i32 {
    if valid > 1 {
        return -1;
    }
    let Some(reason) = epp_text(reason, reason_len) else {
        return -1;
    };
    if valid == 0
        && cpu.is_nan()
        && epp_exact(
            reason,
            b"Native CPU counters require a fresh comparable sample",
        )
    {
        5
    } else {
        60
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_epp_opportunity(
    query: u32,
    flags: u32,
    cpu: f64,
    temperature: f64,
) -> i32 {
    if flags & !0x1ff != 0 {
        return -1;
    }
    let enabled = flags & 1 != 0;
    let balanced = flags & 2 != 0;
    let game = flags & 4 != 0;
    let idle = flags & 8 != 0;
    let scheme = flags & 16 != 0;
    let stable = flags & 32 != 0;
    let cooldown = flags & 64 != 0;
    let trial = flags & 128 != 0;
    let has_temperature = flags & 256 != 0;
    if query == 1 {
        return i32::from(
            enabled
                && balanced
                && !game
                && !idle
                && scheme
                && cpu.is_finite()
                && (3.0..=35.0).contains(&cpu)
                && has_temperature
                && temperature < 70.0
                && crate::ai_power::spanky_ai_power_usable_cpu_temperature(temperature) == 1,
        );
    }
    if query != 0 {
        return -1;
    }
    if !scheme {
        1
    } else if !enabled {
        2
    } else if game {
        3
    } else if !balanced {
        4
    } else if idle {
        5
    } else if !cpu.is_finite() || !(3.0..=35.0).contains(&cpu) {
        6
    } else if !has_temperature || !temperature.is_finite() || temperature >= 70.0 {
        7
    } else if trial {
        8
    } else if cooldown {
        9
    } else if !stable {
        10
    } else {
        0
    }
}

unsafe fn epp_text<'a>(value: *const u16, length: i32) -> Option<&'a [u16]> {
    if length == -1 || length == 0 {
        return Some(&[]);
    }
    if !(0..=1_048_576).contains(&length) || value.is_null() || !value.is_aligned() {
        return None;
    }
    Some(std::slice::from_raw_parts(value, length as usize))
}

fn epp_exact(value: &[u16], expected: &[u8]) -> bool {
    value.len() == expected.len() && value.iter().zip(expected).all(|(&a, &b)| a == b as u16)
}

fn epp_prefix(value: &[u16], prefix: &[u8]) -> bool {
    value.len() >= prefix.len() && epp_exact(&value[..prefix.len()], prefix)
}

fn epp_failure(value: &[u16]) -> bool {
    value.windows(7).any(|part| {
        part.iter()
            .zip(b"failure")
            .all(|(&a, b)| a <= 127 && (a as u8).eq_ignore_ascii_case(b))
    })
}

fn epp_inconclusive(value: &[u16]) -> bool {
    [
        b"Reference CPU/workload changed".as_slice(),
        b"Reference memory/workload changed",
        b"Workload changed; reduced activity is not a gain",
        b"Foreground workload changed; lower activity is not proof of productivity",
        b"Original-state reference did not recover baseline; inconclusive",
        b"Temperature changed; inconclusive",
        b"Temperature changed between A/B/A windows; inconclusive",
        b"Reference scheduler-delay changed; inconclusive",
    ]
    .iter()
    .any(|reason| epp_exact(value, reason))
}

fn epp_inconclusive_evidence(value: &[u16]) -> bool {
    const PREFIX: &[u8] = b"Trial inconclusive: ";
    epp_inconclusive(value)
        || (epp_prefix(value, PREFIX) && epp_inconclusive(&value[PREFIX.len()..]))
}

fn epp_cooldown(value: &[u16]) -> i32 {
    if epp_inconclusive_evidence(value) {
        1200
    } else if epp_prefix(value, b"Trial interrupted early: ") {
        if epp_failure(value) {
            3600
        } else {
            300
        }
    } else if epp_prefix(value, b"Trial interrupted:") {
        if epp_failure(value) {
            3600
        } else {
            1200
        }
    } else {
        86400
    }
}

fn parse_epp_number(number: &[u16]) -> Option<f64> {
    if number.len() <= 64 {
        let mut bytes = [0u8; 64];
        for (index, &unit) in number.iter().enumerate() {
            if unit > 127 {
                return None;
            }
            bytes[index] = if unit == u16::from(b',') {
                b'.'
            } else {
                unit as u8
            };
        }
        return std::str::from_utf8(&bytes[..number.len()])
            .ok()?
            .parse()
            .ok();
    }
    let mut numeric = String::with_capacity(number.len());
    for &unit in number {
        if unit > 127 {
            return None;
        }
        numeric.push(if unit == u16::from(b',') {
            '.'
        } else {
            unit as u8 as char
        });
    }
    numeric.parse().ok()
}

fn epp_verified(value: &[u16]) -> bool {
    const PREFIX: &[u8] = b"A/B/A fixed-work improvement ";
    const SUFFIX: &[u8] = b"% with stable workload; memory/scheduler guards passed";
    if value.len() < PREFIX.len() + SUFFIX.len()
        || !epp_prefix(value, PREFIX)
        || !epp_exact(&value[value.len() - SUFFIX.len()..], SUFFIX)
    {
        return false;
    }
    let mut number = &value[PREFIX.len()..value.len() - SUFFIX.len()];
    while number.last() == Some(&0) {
        number = &number[..number.len() - 1];
    }
    let white = |c: &u16| *c == 32 || (9..=13).contains(c);
    while number.first().is_some_and(white) {
        number = &number[1..];
    }
    while number.last().is_some_and(white) {
        number = &number[..number.len() - 1];
    }
    if number.is_empty() {
        return false;
    }
    // The two .NET cultures permit one decimal separator, never a mixed pair.
    if number.contains(&u16::from(b',')) && number.contains(&u16::from(b'.')) {
        return false;
    }
    parse_epp_number(number).is_some_and(|v| v.is_finite() && (10.0..100.0).contains(&v))
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_epp_evidence(query: u32, value: *const u16, length: i32) -> i32 {
    let Some(value) = epp_text(value, length) else {
        return -1;
    };
    match query {
        0 => i32::from(epp_inconclusive(value)),
        1 => i32::from(epp_inconclusive_evidence(value)),
        2 => epp_cooldown(value),
        3 => i32::from(epp_verified(value)),
        4 => i32::from(epp_exact(
            value,
            b"Native process sampler busy; stale queued read skipped",
        )),
        5 => i32::from(
            epp_prefix(value, b"Trial interrupted:")
                || epp_prefix(value, b"Trial interrupted early:"),
        ),
        _ => -1,
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_epp_timing(query: u32, previous: i64, now: i64, frequency: i64) -> i32 {
    match query {
        0 => i32::from(
            previous <= 0
                || frequency <= 0
                || now < previous
                || (now as f64 - previous as f64) / frequency as f64 > 360.0,
        ),
        1 => i32::from(
            frequency > 0
                && now >= 0
                && (previous <= 0
                    || (now >= previous
                        && (now as f64 - previous as f64) / frequency as f64 >= 5.0)),
        ),
        _ => -1,
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_epp_activate(statistical: u8, thermal: u8, persisted: u8) -> i32 {
    if statistical > 1 || thermal > 1 || persisted > 1 {
        return -1;
    }
    i32::from(statistical == 1 && thermal == 1 && persisted == 1)
}

#[no_mangle]
pub extern "C" fn spanky_ai_epp_thermal(baseline: f64, candidate: f64, reference: f64) -> i32 {
    i32::from(
        !baseline.is_nan() && !reference.is_nan() && candidate <= baseline.min(reference) + 3.0,
    )
}

fn epp_plausible(checked: i64, now: i64) -> i32 {
    const MAX_DATE: i64 = 3_155_378_975_999_999_999;
    const FIVE_MINUTES: i64 = 3_000_000_000;
    if !(0..=MAX_DATE).contains(&checked) || !(0..=MAX_DATE).contains(&now) {
        return -1;
    }
    if checked == 0 {
        return 0;
    }
    if now > MAX_DATE - FIVE_MINUTES {
        return -3;
    }
    i32::from(checked <= now + FIVE_MINUTES)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_epp_time(
    query: u32,
    checked: i64,
    now: i64,
    evidence: *const u16,
    evidence_len: i32,
) -> i32 {
    let plausible = epp_plausible(checked, now);
    if query == 0 || plausible != 1 {
        return plausible;
    }
    if query != 1 {
        return -1;
    }
    let Some(evidence) = epp_text(evidence, evidence_len) else {
        return -1;
    };
    i32::from(now - checked < i64::from(epp_cooldown(evidence)) * TICKS_PER_SECOND)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_epp_early_abort(
    phase: *const u16,
    phase_len: i32,
    baseline: i32,
    candidate: i32,
    reference: i32,
    reason: *const u16,
    reason_len: i32,
) -> i32 {
    let (Some(phase), Some(reason)) = (epp_text(phase, phase_len), epp_text(reason, reason_len))
    else {
        return -1;
    };
    if baseline < 0 || candidate < 0 || reference < 0 {
        return -1;
    }
    i32::from(
        epp_exact(phase, b"A1")
            && baseline < 6
            && candidate == 0
            && reference == 0
            && !epp_failure(reason),
    )
}

#[repr(C)]
pub struct EppApproval {
    plan: *const u16,
    current_plan: *const u16,
    cpu: *const u16,
    plan_len: i32,
    current_plan_len: i32,
    cpu_len: i32,
    epp: i32,
    build: i32,
    current_build: i32,
    checked: i64,
    now: i64,
}

// Managed RustNativeCore.EppApproval mirrors this layout field by field.
const _: () = assert!(std::mem::size_of::<EppApproval>() == 64);

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_epp_approval(value: *const EppApproval) -> i32 {
    if value.is_null() || !value.is_aligned() {
        return -1;
    }
    let value = &*value;
    if value.epp != 12 || value.build != value.current_build {
        return 0;
    }
    let time = epp_plausible(value.checked, value.now);
    if time != 1 {
        return time;
    }
    let (Some(plan), Some(current), Some(cpu)) = (
        epp_text(value.plan, value.plan_len),
        epp_text(value.current_plan, value.current_plan_len),
        epp_text(value.cpu, value.cpu_len),
    ) else {
        return -1;
    };
    i32::from(
        (value.plan_len == -1) == (value.current_plan_len == -1)
            && crate::ai_candidates::ordinal_equal(plan, current)
            && !cpu.iter().all(|&c| {
                char::from_u32(c as u32).is_some_and(crate::net_semantics::is_cs_whitespace)
            }),
    )
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_epp_identity(
    cpu: *const u16,
    cpu_len: i32,
    current: *const u16,
    current_len: i32,
    evidence: *const u16,
    evidence_len: i32,
) -> i32 {
    let (Some(cpu), Some(current), Some(evidence)) = (
        epp_text(cpu, cpu_len),
        epp_text(current, current_len),
        epp_text(evidence, evidence_len),
    ) else {
        return -1;
    };
    i32::from((cpu_len == -1) == (current_len == -1) && cpu == current && epp_verified(evidence))
}

#[cfg(test)]
mod tests;
