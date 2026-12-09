use super::*;

pub(super) const FEEDBACK_MIN_PERCENT: f64 = 10.0;

pub(super) const FEEDBACK_MIN_ABSOLUTE: f64 = 0.15;

pub(super) const FEEDBACK_MIN_SPREAD: f64 = 0.25;

pub(super) const FEEDBACK_RELATIVE_SPREAD: f64 = 0.45;

pub(super) const FEEDBACK_EPSILON: f64 = 0.000000001;

#[repr(i32)]
#[derive(Clone, Copy)]
pub(super) enum FeedbackReason {
    BaselineNotMeasurable = 1,
    CandidateCountInvalid = 2,
    CandidateTotalInvalid = 3,
    CandidatePartialRangeInconsistent = 4,
    CollectingCandidate = 5,
    CandidateCountInconsistent = 6,
    CandidateInvalidNoisy = 7,
    CandidateNoisy = 8,
    CandidateImproved = 9,
    CandidateNoBenefit = 10,
    AbaInputsNotMeasurable = 11,
    ReferenceCountInvalid = 12,
    ReferenceTotalInvalid = 13,
    ReferencePartialRangeInconsistent = 14,
    CollectingReference = 15,
    ReferenceCountInconsistent = 16,
    ReferenceInvalidNoisy = 17,
    ReferenceNoisy = 18,
    ReferenceDidNotRecover = 19,
    AbaConfirmed = 20,
    ReferenceNotBeaten = 21,
}

#[repr(C)]
pub struct AiFeedbackResult {
    pub(super) ready: i32,
    pub(super) accepted: i32,
    pub(super) reason: FeedbackReason,
    pub(super) range_reason: i32,
    pub(super) improvement_percent: f64,
    pub(super) improvement_absolute: f64,
    pub(super) candidate: f64,
    pub(super) reference: f64,
    pub(super) median_improvement: f64,
    pub(super) spread: f64,
    pub(super) allowed: f64,
}

// Managed RustNativeCore.FeedbackNativeResult mirrors this layout field by field.

const _: () = assert!(std::mem::size_of::<AiFeedbackResult>() == 72);

pub(super) fn feedback_verdict(reason: FeedbackReason) -> AiFeedbackResult {
    AiFeedbackResult {
        ready: i32::from(!matches!(
            reason,
            FeedbackReason::CollectingCandidate | FeedbackReason::CollectingReference
        )),
        accepted: 0,
        reason,
        range_reason: 0,
        improvement_percent: 0.0,
        improvement_absolute: 0.0,
        candidate: 0.0,
        reference: 0.0,
        median_improvement: 0.0,
        spread: 0.0,
        allowed: 0.0,
    }
}

fn bound_is_impossible(bound: f64) -> bool {
    !bound.is_finite() || bound < 0.0 || bound > MAX_QUIET_LOAD
}

fn known_min_impossible(count: i32, total: f64, min: f64) -> bool {
    if bound_is_impossible(min) {
        return true;
    }
    if count == 1 {
        return (total - min).abs() > FEEDBACK_EPSILON;
    }
    if count == 2 {
        return total < 2.0 * min - FEEDBACK_EPSILON
            || total > min + MAX_QUIET_LOAD + FEEDBACK_EPSILON;
    }
    false
}

fn known_max_impossible(count: i32, total: f64, max: f64) -> bool {
    if bound_is_impossible(max) {
        return true;
    }
    if count == 1 {
        return (total - max).abs() > FEEDBACK_EPSILON;
    }
    if count == 2 {
        return total > 2.0 * max + FEEDBACK_EPSILON || total < max - FEEDBACK_EPSILON;
    }
    false
}

fn bounded_pair_impossible(count: i32, total: f64, min: f64, max: f64) -> bool {
    if bound_is_impossible(min) || bound_is_impossible(max) || max < min {
        return true;
    }
    if count == 1 {
        return (total - min).abs() > FEEDBACK_EPSILON || (total - max).abs() > FEEDBACK_EPSILON;
    }
    (total - (min + max)).abs() > FEEDBACK_EPSILON
}

pub(super) fn feedback_impossible_partial_range(
    count: i32,
    total: f64,
    minimum: Option<f64>,
    maximum: Option<f64>,
) -> bool {
    if count == 0 {
        return minimum.is_some() || maximum.is_some();
    }
    if let Some(known_min) = minimum {
        if known_min_impossible(count, total, known_min) {
            return true;
        }
    }
    if let Some(known_max) = maximum {
        if known_max_impossible(count, total, known_max) {
            return true;
        }
    }
    let (Some(min), Some(max)) = (minimum, maximum) else {
        return false;
    };
    bounded_pair_impossible(count, total, min, max)
}

pub(super) fn feedback_stable_window(
    mean: f64,
    sample_count: i32,
    minimum: Option<f64>,
    maximum: Option<f64>,
) -> Result<(), (i32, f64, f64)> {
    let (Some(min), Some(max)) = (minimum, maximum) else {
        return Err((1, 0.0, 0.0));
    };
    if !mean.is_finite()
        || !min.is_finite()
        || !max.is_finite()
        || min < 0.0
        || max < min
        || max > MAX_QUIET_LOAD
        || mean < min - FEEDBACK_EPSILON
        || mean > max + FEEDBACK_EPSILON
    {
        return Err((2, 0.0, 0.0));
    }
    if sample_count < REQUIRED_PHASE_SAMPLES
        || mean < (max + (sample_count as f64 - 1.0) * min) / sample_count as f64 - FEEDBACK_EPSILON
        || mean > (min + (sample_count as f64 - 1.0) * max) / sample_count as f64 + FEEDBACK_EPSILON
    {
        return Err((3, 0.0, 0.0));
    }
    let spread = max - min;
    let allowed = FEEDBACK_MIN_SPREAD.max(mean * FEEDBACK_RELATIVE_SPREAD);
    if spread <= allowed {
        return Ok(());
    }
    Err((4, spread, allowed))
}

pub(super) fn feedback_noisy(reason: FeedbackReason, range: (i32, f64, f64)) -> AiFeedbackResult {
    let mut result = feedback_verdict(reason);
    result.range_reason = range.0;
    result.spread = range.1;
    result.allowed = range.2;
    result
}

pub(super) fn feedback_compare_candidate(baseline: f64, candidate: f64) -> AiFeedbackResult {
    let absolute = baseline - candidate;
    let percent = absolute / baseline * 100.0;
    let accepted = absolute >= FEEDBACK_MIN_ABSOLUTE && percent >= FEEDBACK_MIN_PERCENT;
    let mut result = feedback_verdict(if accepted {
        FeedbackReason::CandidateImproved
    } else {
        FeedbackReason::CandidateNoBenefit
    });
    result.accepted = i32::from(accepted);
    result.improvement_percent = percent;
    result.improvement_absolute = absolute;
    result.candidate = candidate;
    result
}

pub(super) fn feedback_evaluate(
    baseline: f64,
    candidate_samples: i32,
    candidate_total: f64,
    candidate_min: Option<f64>,
    candidate_max: Option<f64>,
) -> AiFeedbackResult {
    if !baseline_measurable(baseline) {
        return feedback_verdict(FeedbackReason::BaselineNotMeasurable);
    }
    if candidate_samples < 0 {
        return feedback_verdict(FeedbackReason::CandidateCountInvalid);
    }
    if !measured_total_valid(candidate_samples, candidate_total) {
        return feedback_verdict(FeedbackReason::CandidateTotalInvalid);
    }
    if candidate_samples < REQUIRED_PHASE_SAMPLES {
        if feedback_impossible_partial_range(
            candidate_samples,
            candidate_total,
            candidate_min,
            candidate_max,
        ) {
            return feedback_verdict(FeedbackReason::CandidatePartialRangeInconsistent);
        }
        return feedback_verdict(FeedbackReason::CollectingCandidate);
    }
    if candidate_samples != REQUIRED_PHASE_SAMPLES {
        return feedback_verdict(FeedbackReason::CandidateCountInconsistent);
    }
    let candidate = candidate_total / candidate_samples as f64;
    if measured_value_invalid(candidate) {
        return feedback_verdict(FeedbackReason::CandidateInvalidNoisy);
    }
    if let Err(range) =
        feedback_stable_window(candidate, candidate_samples, candidate_min, candidate_max)
    {
        return feedback_noisy(FeedbackReason::CandidateNoisy, range);
    }
    feedback_compare_candidate(baseline, candidate)
}

struct AbaPhases {
    candidate: f64,
    reference: f64,
    reference_total: f64,
    reference_samples: i32,
    candidate_range: (Option<f64>, Option<f64>),
    reference_range: (Option<f64>, Option<f64>),
}

struct AbaOutcome {
    accepted: bool,
    percent: f64,
    absolute: f64,
    median: f64,
}

fn baseline_measurable(baseline: f64) -> bool {
    baseline.is_finite() && (0.75..=MAX_QUIET_LOAD).contains(&baseline)
}

fn measured_total_valid(samples: i32, total: f64) -> bool {
    if !total.is_finite() || total < 0.0 {
        return false;
    }
    if samples == 0 {
        return total == 0.0;
    }
    if samples < REQUIRED_PHASE_SAMPLES {
        return total <= samples as f64 * MAX_QUIET_LOAD;
    }
    true
}

fn measured_value_invalid(value: f64) -> bool {
    !value.is_finite() || value < 0.0 || value > MAX_QUIET_LOAD
}

fn aba_inputs_valid(baseline: f64, candidate: f64) -> bool {
    baseline_measurable(baseline) && !measured_value_invalid(candidate)
}

fn aba_partial_reference(
    candidate: f64,
    reference_samples: i32,
    reference_total: f64,
    candidate_min: Option<f64>,
    candidate_max: Option<f64>,
    reference_min: Option<f64>,
    reference_max: Option<f64>,
) -> AiFeedbackResult {
    if let Err(range) = feedback_stable_window(
        candidate,
        REQUIRED_PHASE_SAMPLES,
        candidate_min,
        candidate_max,
    ) {
        return feedback_noisy(FeedbackReason::CandidateNoisy, range);
    }
    if feedback_impossible_partial_range(
        reference_samples,
        reference_total,
        reference_min,
        reference_max,
    ) {
        return feedback_verdict(FeedbackReason::ReferencePartialRangeInconsistent);
    }
    feedback_verdict(FeedbackReason::CollectingReference)
}

fn aba_phase_noise(
    candidate: f64,
    reference: f64,
    candidate_min: Option<f64>,
    candidate_max: Option<f64>,
    reference_min: Option<f64>,
    reference_max: Option<f64>,
) -> Option<AiFeedbackResult> {
    if let Err(range) = feedback_stable_window(
        candidate,
        REQUIRED_PHASE_SAMPLES,
        candidate_min,
        candidate_max,
    ) {
        return Some(feedback_noisy(FeedbackReason::CandidateNoisy, range));
    }
    if let Err(range) = feedback_stable_window(
        reference,
        REQUIRED_PHASE_SAMPLES,
        reference_min,
        reference_max,
    ) {
        return Some(feedback_noisy(FeedbackReason::ReferenceNoisy, range));
    }
    None
}

fn aba_recovery_tolerance(baseline: f64) -> f64 {
    0.20_f64.max(baseline * 0.18)
}

fn aba_outcome(phases: &AbaPhases) -> Option<AbaOutcome> {
    let (Some(cand_min), Some(cand_max), Some(ref_min), Some(ref_max)) = (
        phases.candidate_range.0,
        phases.candidate_range.1,
        phases.reference_range.0,
        phases.reference_range.1,
    ) else {
        return None;
    };
    let candidate_median = 3.0 * phases.candidate - cand_min - cand_max;
    let reference_median = phases.reference_total - ref_min - ref_max;
    let median_improvement = reference_median - candidate_median;
    let repeatable_median_gain = reference_median > 0.0
        && median_improvement >= FEEDBACK_MIN_ABSOLUTE
        && median_improvement / reference_median * 100.0 >= FEEDBACK_MIN_PERCENT;
    let absolute = phases.reference - phases.candidate;
    let percent = if phases.reference > 0.0 {
        absolute / phases.reference * 100.0
    } else {
        0.0
    };
    let accepted = phases.reference_samples == REQUIRED_PHASE_SAMPLES
        && absolute >= FEEDBACK_MIN_ABSOLUTE
        && percent >= FEEDBACK_MIN_PERCENT
        && repeatable_median_gain;
    Some(AbaOutcome {
        accepted,
        percent,
        absolute,
        median: median_improvement,
    })
}

fn aba_final_result(phases: &AbaPhases) -> AiFeedbackResult {
    let Some(outcome) = aba_outcome(phases) else {
        return feedback_verdict(FeedbackReason::ReferenceDidNotRecover);
    };
    let mut result = feedback_verdict(if outcome.accepted {
        FeedbackReason::AbaConfirmed
    } else {
        FeedbackReason::ReferenceNotBeaten
    });
    result.accepted = i32::from(outcome.accepted);
    result.improvement_percent = outcome.percent;
    result.improvement_absolute = outcome.absolute;
    result.candidate = phases.candidate;
    result.reference = phases.reference;
    result.median_improvement = outcome.median;
    result
}

#[allow(clippy::too_many_arguments)]
pub(super) fn feedback_evaluate_aba(
    baseline: f64,
    candidate: f64,
    reference_samples: i32,
    reference_total: f64,
    candidate_min: Option<f64>,
    candidate_max: Option<f64>,
    reference_min: Option<f64>,
    reference_max: Option<f64>,
) -> AiFeedbackResult {
    if !aba_inputs_valid(baseline, candidate) {
        return feedback_verdict(FeedbackReason::AbaInputsNotMeasurable);
    }
    if reference_samples < 0 {
        return feedback_verdict(FeedbackReason::ReferenceCountInvalid);
    }
    if !measured_total_valid(reference_samples, reference_total) {
        return feedback_verdict(FeedbackReason::ReferenceTotalInvalid);
    }
    if reference_samples < REQUIRED_PHASE_SAMPLES {
        return aba_partial_reference(
            candidate,
            reference_samples,
            reference_total,
            candidate_min,
            candidate_max,
            reference_min,
            reference_max,
        );
    }
    if reference_samples != REQUIRED_PHASE_SAMPLES {
        return feedback_verdict(FeedbackReason::ReferenceCountInconsistent);
    }
    let reference = reference_total / reference_samples as f64;
    if measured_value_invalid(reference) {
        return feedback_verdict(FeedbackReason::ReferenceInvalidNoisy);
    }
    if let Some(noisy) = aba_phase_noise(
        candidate,
        reference,
        candidate_min,
        candidate_max,
        reference_min,
        reference_max,
    ) {
        return noisy;
    }
    if (reference - baseline).abs() > aba_recovery_tolerance(baseline) {
        let mut result = feedback_verdict(FeedbackReason::ReferenceDidNotRecover);
        result.reference = reference;
        return result;
    }
    let vs_baseline = feedback_compare_candidate(baseline, candidate);
    if vs_baseline.accepted == 0 {
        return vs_baseline;
    }
    aba_final_result(&AbaPhases {
        candidate,
        reference,
        reference_total,
        reference_samples,
        candidate_range: (candidate_min, candidate_max),
        reference_range: (reference_min, reference_max),
    })
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_feedback_evaluate(
    baseline: f64,
    candidate_samples: i32,
    candidate_total: f64,
    candidate_min_present: u8,
    candidate_min: f64,
    candidate_max_present: u8,
    candidate_max: f64,
    out_result: *mut AiFeedbackResult,
) -> i32 {
    if out_result.is_null() {
        return -1;
    }
    out_result.write(feedback_evaluate(
        baseline,
        candidate_samples,
        candidate_total,
        (candidate_min_present != 0).then_some(candidate_min),
        (candidate_max_present != 0).then_some(candidate_max),
    ));
    0
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_feedback_evaluate_aba(
    baseline: f64,
    candidate: f64,
    reference_samples: i32,
    reference_total: f64,
    candidate_min_present: u8,
    candidate_min: f64,
    candidate_max_present: u8,
    candidate_max: f64,
    reference_min_present: u8,
    reference_min: f64,
    reference_max_present: u8,
    reference_max: f64,
    out_result: *mut AiFeedbackResult,
) -> i32 {
    if out_result.is_null() {
        return -1;
    }
    out_result.write(feedback_evaluate_aba(
        baseline,
        candidate,
        reference_samples,
        reference_total,
        (candidate_min_present != 0).then_some(candidate_min),
        (candidate_max_present != 0).then_some(candidate_max),
        (reference_min_present != 0).then_some(reference_min),
        (reference_max_present != 0).then_some(reference_max),
    ));
    0
}
