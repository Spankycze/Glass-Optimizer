use super::*;
use super::part1::*;

pub(super) fn aba_phase_noise(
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

pub(super) fn aba_recovery_tolerance(baseline: f64) -> f64 {
    0.20_f64.max(baseline * 0.18)
}

pub(super) fn aba_outcome(phases: &AbaPhases) -> Option<AbaOutcome> {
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

pub(super) fn aba_final_result(phases: &AbaPhases) -> AiFeedbackResult {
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
pub(in super::super) fn feedback_evaluate_aba(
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
