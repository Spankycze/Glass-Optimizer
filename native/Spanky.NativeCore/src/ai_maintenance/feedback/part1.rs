use super::*;

pub(in super::super) fn feedback_verdict(reason: FeedbackReason) -> AiFeedbackResult {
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

pub(super) fn bound_is_impossible(bound: f64) -> bool {
    !bound.is_finite() || bound < 0.0 || bound > MAX_QUIET_LOAD
}

pub(super) fn known_min_impossible(count: i32, total: f64, min: f64) -> bool {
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

pub(super) fn known_max_impossible(count: i32, total: f64, max: f64) -> bool {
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

pub(super) fn bounded_pair_impossible(count: i32, total: f64, min: f64, max: f64) -> bool {
    if bound_is_impossible(min) || bound_is_impossible(max) || max < min {
        return true;
    }
    if count == 1 {
        return (total - min).abs() > FEEDBACK_EPSILON || (total - max).abs() > FEEDBACK_EPSILON;
    }
    (total - (min + max)).abs() > FEEDBACK_EPSILON
}

pub(in super::super) fn feedback_impossible_partial_range(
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

pub(in super::super) fn feedback_stable_window(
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

pub(in super::super) fn feedback_noisy(reason: FeedbackReason, range: (i32, f64, f64)) -> AiFeedbackResult {
    let mut result = feedback_verdict(reason);
    result.range_reason = range.0;
    result.spread = range.1;
    result.allowed = range.2;
    result
}

pub(in super::super) fn feedback_compare_candidate(baseline: f64, candidate: f64) -> AiFeedbackResult {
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

pub(in super::super) fn feedback_evaluate(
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

pub(super) fn baseline_measurable(baseline: f64) -> bool {
    baseline.is_finite() && (0.75..=MAX_QUIET_LOAD).contains(&baseline)
}

pub(super) fn measured_total_valid(samples: i32, total: f64) -> bool {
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

pub(super) fn measured_value_invalid(value: f64) -> bool {
    !value.is_finite() || value < 0.0 || value > MAX_QUIET_LOAD
}

pub(super) fn aba_inputs_valid(baseline: f64, candidate: f64) -> bool {
    baseline_measurable(baseline) && !measured_value_invalid(candidate)
}

pub(super) fn aba_partial_reference(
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
