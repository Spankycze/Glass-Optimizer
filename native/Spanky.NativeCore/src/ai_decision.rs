//! AI workload decision core (NativeCore-only, fail-closed).
//!
//! Pure decision logic ported 1:1 from the managed AI policy layer. No Windows
//! mutation lives here. DateTime values cross the ABI as (ticks, kind) where
//! kind matches System.DateTimeKind: 0 Unspecified, 1 Utc, 2 Local. Reason
//! strings are returned as stable codes mapped back to text by the C# facade;
//! code 255 means "pass through the producer's own context reason".

use crate::net_semantics::{
    borrow_utf16_capped, fold_unit, is_cs_whitespace_unit, ordinal_eq_units, ordinal_eq_units_str,
    round_digits, units_are_blank,
};

const TICKS_PER_SECOND: i64 = 10_000_000;
const MIN_SAMPLE_GAP: i64 = 20 * TICKS_PER_SECOND;
const MAX_SAMPLE_GAP: i64 = 300 * TICKS_PER_SECOND;
const MIN_WINDOW: i64 = 120 * TICKS_PER_SECOND;
const MAX_WINDOW: i64 = 1200 * TICKS_PER_SECOND;
const MAX_QUIET_LOAD: f64 = 5.0;
const REQUIRED_SAMPLES: u32 = 4;
const MAX_SAMPLES: u32 = 4096;
const SMALL_SAMPLE_CAPACITY: usize = 32;
const MAX_NAME_UNITS: usize = 256;

// Workload ordinals match AiWorkloadClass.
const WL_UNKNOWN: i32 = 0;
const WL_IDLE: i32 = 1;
const WL_BACKGROUND: i32 = 2;
const WL_INTERACTIVE: i32 = 3;
const WL_GAME: i32 = 4;

// Reason codes shared with the C# reason table.
const R_STABLE: u8 = 0;
const R_INTERACTIVE: u8 = 1;
const R_GAME: u8 = 2;
const R_USER_ACTIVITY: u8 = 3;
const R_HIGH_LOAD: u8 = 4;
const R_SELF_PRESSURE: u8 = 5;
const R_UNKNOWN_WORKLOAD: u8 = 6;
const R_INVALID_LOAD: u8 = 7;
const R_INVALID_TIMESTAMP: u8 = 8;
const R_SELF_TELEMETRY: u8 = 9;
const R_STABLE_WINDOW: u8 = 10;
const R_ROUNDED_BOUNDARY: u8 = 11;
const R_STALE_CONTEXT: u8 = 12;
const R_INVALID_METADATA: u8 = 13;
const R_INVALID_TELEMETRY: u8 = 14;
const R_SYSTEM_PRESSURE: u8 = 15;
const R_USER_PROTECTED: u8 = 16;
const R_FOREGROUND_PROTECTED: u8 = 17;
const R_EXPERIMENT_ACTIVE: u8 = 18;
const R_MEASURED_WINDOW: u8 = 19;
// 20 = native core unavailable (emitted only by the C# fail-closed facade).
const R_PASSTHROUGH: u8 = 255;

const KIND_UTC: u8 = 1;

fn valid_workload(w: i32) -> bool {
    (WL_UNKNOWN..=WL_GAME).contains(&w)
}

fn allows_automation(w: i32) -> bool {
    w == WL_IDLE || w == WL_BACKGROUND
}

fn normalize_process_units(s: &[u16]) -> &[u16] {
    let start = s
        .iter()
        .position(|&unit| !is_cs_whitespace_unit(unit))
        .unwrap_or(s.len());
    let end = s
        .iter()
        .rposition(|&unit| !is_cs_whitespace_unit(unit))
        .map_or(start, |index| index + 1);
    let trimmed = &s[start..end];
    let n = trimmed.len();
    if n >= 4
        && trimmed[n - 4] == b'.' as u16
        && fold_unit(trimmed[n - 3]) == b'E' as u16
        && fold_unit(trimmed[n - 2]) == b'X' as u16
        && fold_unit(trimmed[n - 1]) == b'E' as u16
    {
        &trimmed[..n - 4]
    } else {
        trimmed
    }
}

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

/// AiWorkloadContextPolicy.Classify. Returns the workload ordinal, or -1 for
/// invalid arguments. A null process pointer means "no process" (empty).
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_classify_workload(
    game_active: u8,
    real_idle: u8,
    foreground: *const u16,
    top_cpu_process: *const u16,
    top_cpu_percent: f64,
    total_load_percent: f64,
) -> i32 {
    if game_active != 0 {
        return WL_GAME;
    }
    if real_idle != 0 {
        return WL_IDLE;
    }
    if !top_cpu_percent.is_finite()
        || !(0.0..=100.0).contains(&top_cpu_percent)
        || !total_load_percent.is_finite()
        || !(0.0..=100.0).contains(&total_load_percent)
    {
        return WL_UNKNOWN;
    }
    let foreground_units = if foreground.is_null() {
        &[][..]
    } else {
        match borrow_utf16_capped(foreground, MAX_NAME_UNITS) {
            Some(units) => units,
            None => return -1,
        }
    };
    let top_units = if top_cpu_process.is_null() {
        &[][..]
    } else {
        match borrow_utf16_capped(top_cpu_process, MAX_NAME_UNITS) {
            Some(units) => units,
            None => return -1,
        }
    };
    let fg = normalize_process_units(foreground_units);
    let top = normalize_process_units(top_units);
    let load = total_load_percent.clamp(0.0, 100.0);
    let top_load = top_cpu_percent.clamp(0.0, 100.0);
    if fg.is_empty() {
        return WL_UNKNOWN;
    }
    // Process-name identity uses the exact .NET OrdinalIgnoreCase fold.
    if !top.is_empty() && ordinal_eq_units(fg, top) {
        return WL_INTERACTIVE;
    }
    let background_dominates =
        !top.is_empty() && !ordinal_eq_units(fg, top) && top_load >= f64::max(3.0, load * 0.45);
    if background_dominates {
        WL_BACKGROUND
    } else {
        WL_INTERACTIVE
    }
}

/// Bundled workload predicates. bit0 RequiresConservativePerformanceThreshold,
/// bit1 AllowsBackgroundAutomation, bit2 IsInteractionSensitive. -1 invalid.
#[no_mangle]
pub extern "C" fn spanky_ai_workload_flags(workload: i32) -> i32 {
    if !valid_workload(workload) {
        return -1;
    }
    let mut flags = 0;
    if workload == WL_BACKGROUND || workload == WL_IDLE {
        flags |= 1;
    }
    if allows_automation(workload) {
        flags |= 2;
    }
    if workload == WL_INTERACTIVE || workload == WL_GAME || workload == WL_UNKNOWN {
        flags |= 4;
    }
    flags
}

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

/// AiSharedDecisionContextService.IsPublishedSnapshotEligible.
#[no_mangle]
pub extern "C" fn spanky_ai_published_eligible(
    workload: i32,
    confidence: i32,
    real_idle: u8,
    game_active: u8,
    load_percent: f64,
    self_pressure: f64,
) -> i32 {
    if !valid_workload(workload) {
        return -1;
    }
    let eligible = (72..=100).contains(&confidence)
        && real_idle != 0
        && game_active == 0
        && load_percent.is_finite()
        && (0.0..70.0).contains(&load_percent)
        && self_pressure.is_finite()
        && (0.0..1.15).contains(&self_pressure)
        && allows_automation(workload);
    i32::from(eligible)
}

/// AiCurrentSelfHealthEvidencePolicy.HasTrustedOverheadSample. The managed
/// original compares DateTime ticks without checking Kind; preserved here.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_trusted_overhead(
    health_present: u8,
    enabled: u8,
    health_ticks: i64,
    now_ticks: i64,
    process_cpu_percent: f64,
    working_set_mb: f64,
    managed_memory_mb: f64,
    pressure_score: f64,
    threads: i32,
    handles: i32,
    maintenance_interval_seconds: i32,
    state: *const u16,
) -> i32 {
    if health_present == 0 || enabled == 0 {
        return 0;
    }
    if health_ticks > now_ticks || now_ticks - health_ticks > 300 * TICKS_PER_SECOND {
        return 0;
    }
    if !process_cpu_percent.is_finite() || !(0.0..=100.0).contains(&process_cpu_percent) {
        return 0;
    }
    if !working_set_mb.is_finite() || working_set_mb < 0.0 {
        return 0;
    }
    if !managed_memory_mb.is_finite() || managed_memory_mb < 0.0 {
        return 0;
    }
    if !pressure_score.is_finite() || !(0.0..=10.0).contains(&pressure_score) {
        return 0;
    }
    if threads < 0 || handles < 0 || !(45..=240).contains(&maintenance_interval_seconds) {
        return 0;
    }
    let state = match borrow_utf16_capped(state, MAX_NAME_UNITS) {
        Some(units) => units,
        None => return 0,
    };
    // Managed compares the untrimmed State against the literals; only the
    // emptiness check uses whitespace trimming.
    if units_are_blank(state)
        || ordinal_eq_units_str(state, "Inicializace")
        || ordinal_eq_units_str(state, "OFF")
        || ordinal_eq_units_str(state, "Unknown")
    {
        return 0;
    }
    1
}

/// Pure computation of AiSharedDecisionContextService.Update. Publication/CAS
/// ordering stays managed. Writes confidence, interval, allow, rounded load,
/// rounded pressure and a reason code. 0 success, -1 invalid arguments.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_decision_compute(
    workload: i32,
    real_idle: u8,
    game_active: u8,
    load_percent: f64,
    now_ticks: i64,
    now_kind: u8,
    health_present: u8,
    health_ticks: i64,
    health_kind: u8,
    health_pressure: f64,
    health_interval: i32,
    require_fresh_self_health: u8,
    trusted_overhead: u8,
    out_confidence: *mut i32,
    out_interval: *mut i32,
    out_allow: *mut u8,
    out_rounded_load: *mut f64,
    out_rounded_pressure: *mut f64,
    out_reason: *mut u8,
) -> i32 {
    if !valid_workload(workload)
        || out_confidence.is_null()
        || out_interval.is_null()
        || out_allow.is_null()
        || out_rounded_load.is_null()
        || out_rounded_pressure.is_null()
        || out_reason.is_null()
    {
        return -1;
    }
    let utc_timestamp = now_kind == KIND_UTC && now_ticks != 0;
    let health_fresh = utc_timestamp
        && health_present != 0
        && health_kind == KIND_UTC
        && health_ticks <= now_ticks
        && now_ticks - health_ticks <= 300 * TICKS_PER_SECOND;
    let mut pressure = if health_fresh { health_pressure } else { 0.0 };
    if !pressure.is_finite() || !(0.0..=10.0).contains(&pressure) {
        pressure = 10.0;
    }
    let mut interval = if health_fresh { health_interval } else { 60 };
    if health_fresh && !(45..=240).contains(&interval) {
        interval = 240;
    }
    let mut confidence: i32 = 100;
    let mut reason = R_STABLE;
    let load_valid = load_percent.is_finite() && (0.0..=100.0).contains(&load_percent);

    if workload == WL_GAME || workload == WL_INTERACTIVE {
        confidence -= 35;
        reason = R_INTERACTIVE;
    }
    if game_active != 0 {
        confidence -= 30;
        reason = R_GAME;
    }
    if real_idle == 0 {
        confidence -= 15;
        reason = R_USER_ACTIVITY;
    }
    if load_percent >= 70.0 {
        confidence -= 20;
        reason = R_HIGH_LOAD;
    } else if load_percent >= 40.0 {
        confidence -= 8;
    }
    if pressure >= 1.15 {
        confidence -= 35;
        reason = R_SELF_PRESSURE;
    } else if pressure >= 0.70 {
        confidence -= 10;
    }
    if workload == WL_UNKNOWN {
        confidence = 0;
        reason = R_UNKNOWN_WORKLOAD;
    }
    if !load_valid {
        confidence = 0;
        reason = R_INVALID_LOAD;
    }
    if !utc_timestamp {
        confidence = 0;
        reason = R_INVALID_TIMESTAMP;
    }
    if require_fresh_self_health != 0 && trusted_overhead == 0 {
        confidence = 0;
        reason = R_SELF_TELEMETRY;
    }
    confidence = confidence.clamp(0, 100);

    let rounded_load = if load_valid {
        round_digits(load_percent, 1)
    } else {
        -1.0
    };
    let rounded_pressure = round_digits(pressure, 1);
    let allow = spanky_ai_published_eligible(
        workload,
        confidence,
        real_idle,
        game_active,
        rounded_load,
        rounded_pressure,
    ) == 1;
    let resolved_reason = if allow {
        R_STABLE_WINDOW
    } else if reason == R_STABLE {
        R_ROUNDED_BOUNDARY
    } else {
        reason
    };

    *out_confidence = confidence;
    *out_interval = interval;
    *out_allow = u8::from(allow);
    *out_rounded_load = rounded_load;
    *out_rounded_pressure = rounded_pressure;
    *out_reason = resolved_reason;
    0
}

/// AiEngine2DecisionPolicy.Evaluate. The experiment-coordinator flag is passed
/// in; reason code 255 tells the facade to pass through context.Reason.
/// 0 success, -1 invalid arguments.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_engine2_evaluate(
    context_present: u8,
    context_ticks: i64,
    context_kind: u8,
    workload: i32,
    real_idle: u8,
    game_active: u8,
    load_percent: f64,
    self_pressure: f64,
    maintenance_interval_seconds: i32,
    confidence: i32,
    allow_background_mutation: u8,
    now_ticks: i64,
    now_kind: u8,
    experiment_active: u8,
    out_phase: *mut i32,
    out_confidence: *mut i32,
    out_interval: *mut i32,
    out_reason: *mut u8,
) -> i32 {
    if !valid_workload(workload)
        || out_phase.is_null()
        || out_confidence.is_null()
        || out_interval.is_null()
        || out_reason.is_null()
    {
        return -1;
    }
    let phase;
    let mut out_conf;
    let mut out_int;
    let reason;
    if context_present == 0
        || now_kind != KIND_UTC
        || context_kind != KIND_UTC
        || context_ticks > now_ticks
        || now_ticks - context_ticks > 15 * TICKS_PER_SECOND
    {
        phase = 0;
        reason = R_STALE_CONTEXT;
        out_conf = 0;
        out_int = 60;
    } else if !(0..=100).contains(&confidence)
        || !(45..=240).contains(&maintenance_interval_seconds)
    {
        phase = 0;
        reason = R_INVALID_METADATA;
        out_conf = 0;
        out_int = 240;
    } else {
        let interval = maintenance_interval_seconds.clamp(45, 240);
        out_conf = confidence;
        out_int = interval;
        if !load_percent.is_finite()
            || !(0.0..=100.0).contains(&load_percent)
            || !self_pressure.is_finite()
            || !(0.0..=10.0).contains(&self_pressure)
        {
            phase = 0;
            reason = R_INVALID_TELEMETRY;
            out_conf = 0;
            out_int = 240;
        } else if self_pressure >= 1.15 || load_percent >= 70.0 {
            phase = 1;
            reason = R_SYSTEM_PRESSURE;
        } else if real_idle == 0 {
            phase = 1;
            reason = R_USER_PROTECTED;
        } else if game_active != 0 || workload == WL_GAME || workload == WL_INTERACTIVE {
            phase = 1;
            reason = R_FOREGROUND_PROTECTED;
        } else if experiment_active != 0 {
            phase = 1;
            reason = R_EXPERIMENT_ACTIVE;
        } else if allow_background_mutation != 0 && confidence >= 72 && allows_automation(workload)
        {
            phase = 2;
            reason = R_MEASURED_WINDOW;
        } else {
            phase = 1;
            reason = R_PASSTHROUGH;
        }
    }
    *out_phase = phase;
    *out_confidence = out_conf;
    *out_interval = out_int;
    *out_reason = reason;
    0
}
