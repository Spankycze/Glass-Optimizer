use super::*;
use crate::net_semantics::round_digits;

pub(super) fn sample_mean_consistent(mean: f64, count: i32, minimum: f64, maximum: f64) -> bool {
    count >= 2
        && mean.is_finite()
        && minimum.is_finite()
        && maximum.is_finite()
        && minimum > 0.0
        && maximum >= minimum
        && mean >= (maximum + (count as f64 - 1.0) * minimum) / count as f64 - 0.000001
        && mean <= (minimum + (count as f64 - 1.0) * maximum) / count as f64 + 0.000001
}

pub(super) fn ram_value_valid(v: f64) -> bool {
    v.is_finite() && v > 0.0 && v <= MAX_HISTORICAL_RAM
}

pub(super) fn ram_range_valid(min_present: u8, min: f64, max_present: u8, max: f64) -> bool {
    min_present != 0
        && max_present != 0
        && ram_value_valid(min)
        && ram_value_valid(max)
        && min <= max
}

pub(super) struct RamPhase {
    pub(super) count: i32,
    pub(super) total: f64,
    pub(super) min_present: u8,
    pub(super) min: f64,
    pub(super) max_present: u8,
    pub(super) max: f64,
}

pub(super) fn ram_gates(
    baseline_present: u8,
    baseline: f64,
    candidate: &RamPhase,
    reference: &RamPhase,
) -> Result<(f64, f64), ()> {
    if baseline_present == 0
        || !ram_value_valid(baseline)
        || candidate.count != REQUIRED_PHASE_SAMPLES
        || reference.count != REQUIRED_PHASE_SAMPLES
        || !ram_value_valid(candidate.total)
        || !ram_value_valid(reference.total)
        || !ram_range_valid(
            candidate.min_present,
            candidate.min,
            candidate.max_present,
            candidate.max,
        )
        || !ram_range_valid(
            reference.min_present,
            reference.min,
            reference.max_present,
            reference.max,
        )
    {
        return Err(());
    }
    let cand = candidate.total / candidate.count as f64;
    let refr = reference.total / reference.count as f64;
    Ok((cand, refr))
}

/// 0 success; out_reason maps to the fixed managed reason strings.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_passive_ram_evaluate(
    baseline_present: u8,
    baseline: f64,
    cand_count: i32,
    cand_total: f64,
    cand_min_present: u8,
    cand_min: f64,
    cand_max_present: u8,
    cand_max: f64,
    ref_count: i32,
    ref_total: f64,
    ref_min_present: u8,
    ref_min: f64,
    ref_max_present: u8,
    ref_max: f64,
    out_confirmed: *mut u8,
    out_benefit: *mut f64,
    out_reason: *mut i32,
) -> i32 {
    if out_confirmed.is_null() || out_benefit.is_null() || out_reason.is_null() {
        return -1;
    }
    let candidate = RamPhase {
        count: cand_count,
        total: cand_total,
        min_present: cand_min_present,
        min: cand_min,
        max_present: cand_max_present,
        max: cand_max,
    };
    let reference = RamPhase {
        count: ref_count,
        total: ref_total,
        min_present: ref_min_present,
        min: ref_min,
        max_present: ref_max_present,
        max: ref_max,
    };
    let emit = |confirmed: bool, benefit: f64, reason: i32| {
        *out_confirmed = u8::from(confirmed);
        *out_benefit = benefit;
        *out_reason = reason;
        0
    };
    let (cand, refr) = match ram_gates(baseline_present, baseline, &candidate, &reference) {
        Ok(v) => v,
        Err(()) => return emit(false, 0.0, 0),
    };
    if !ram_value_valid(cand)
        || !ram_value_valid(refr)
        || !sample_mean_consistent(cand, cand_count, cand_min, cand_max)
        || !sample_mean_consistent(refr, ref_count, ref_min, ref_max)
    {
        return emit(false, 0.0, 1);
    }
    if cand_max - cand_min > MAX_PHASE_SPREAD || ref_max - ref_min > MAX_PHASE_SPREAD {
        return emit(false, 0.0, 2);
    }
    if (refr - baseline).abs() > MAX_BASELINE_DRIFT {
        return emit(false, 0.0, 3);
    }
    let observed = cand - refr;
    if observed < MIN_OBSERVED_DIFF {
        return emit(false, 0.0, 4);
    }
    emit(true, round_digits(observed, 1), 5)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_passive_ram_regression(
    baseline_present: u8,
    baseline: f64,
    cand_count: i32,
    cand_total: f64,
    cand_min_present: u8,
    cand_min: f64,
    cand_max_present: u8,
    cand_max: f64,
    ref_count: i32,
    ref_total: f64,
    ref_min_present: u8,
    ref_min: f64,
    ref_max_present: u8,
    ref_max: f64,
    out_confirmed: *mut u8,
    out_lost: *mut f64,
    out_reason: *mut i32,
) -> i32 {
    if out_confirmed.is_null() || out_lost.is_null() || out_reason.is_null() {
        return -1;
    }
    let candidate = RamPhase {
        count: cand_count,
        total: cand_total,
        min_present: cand_min_present,
        min: cand_min,
        max_present: cand_max_present,
        max: cand_max,
    };
    let reference = RamPhase {
        count: ref_count,
        total: ref_total,
        min_present: ref_min_present,
        min: ref_min,
        max_present: ref_max_present,
        max: ref_max,
    };
    let emit = |confirmed: bool, lost: f64, reason: i32| {
        *out_confirmed = u8::from(confirmed);
        *out_lost = lost;
        *out_reason = reason;
        0
    };
    let (cand, refr) = match ram_gates(baseline_present, baseline, &candidate, &reference) {
        Ok(v) => v,
        Err(()) => return emit(false, 0.0, 0),
    };
    if !ram_value_valid(cand)
        || !ram_value_valid(refr)
        || !sample_mean_consistent(cand, cand_count, cand_min, cand_max)
        || !sample_mean_consistent(refr, ref_count, ref_min, ref_max)
        || cand_max - cand_min > MAX_PHASE_SPREAD
        || ref_max - ref_min > MAX_PHASE_SPREAD
        || (refr - baseline).abs() > MAX_BASELINE_DRIFT
    {
        return emit(false, 0.0, 1);
    }
    let lost = refr - cand;
    if lost < MIN_CONFIRMED_REGRESSION {
        return emit(false, 0.0, 2);
    }
    emit(true, round_digits(lost, 1), 3)
}

#[no_mangle]
pub extern "C" fn spanky_ai_ram_outweighs_cpu(
    ready: u8,
    accepted: u8,
    regression_confirmed: u8,
) -> i32 {
    i32::from(ready != 0 && accepted != 0 && regression_confirmed != 0)
}

// ---------------------------------------------------------------------------
// Smoothness danger gate and fresh passive RAM availability
// ---------------------------------------------------------------------------
