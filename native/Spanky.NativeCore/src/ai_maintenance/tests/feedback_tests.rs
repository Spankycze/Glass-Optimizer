use super::*;

#[test]
fn aba_inputs_and_reference_totals_are_validated_first() {
    let r = feedback_evaluate_aba(0.5, 1.0, 3, 6.0, None, None, None, None);
    assert!(matches!(
        reason_of(&r),
        FeedbackReason::AbaInputsNotMeasurable
    ));
    let r = feedback_evaluate_aba(1.0, 1.0, -1, 0.0, None, None, None, None);
    assert!(matches!(
        reason_of(&r),
        FeedbackReason::ReferenceCountInvalid
    ));
    let r = feedback_evaluate_aba(1.0, 1.0, 0, 5.0, None, None, None, None);
    assert!(matches!(
        reason_of(&r),
        FeedbackReason::ReferenceTotalInvalid
    ));
    let r = feedback_evaluate_aba(1.0, 1.0, 2, 100.0, None, None, None, None);
    assert!(matches!(
        reason_of(&r),
        FeedbackReason::ReferenceTotalInvalid
    ));
    let r = feedback_evaluate_aba(1.0, 1.0, 4, 12.0, None, None, None, None);
    assert!(matches!(
        reason_of(&r),
        FeedbackReason::ReferenceCountInconsistent
    ));
    let r = feedback_evaluate_aba(1.0, 1.0, 3, 100.0, None, None, None, None);
    assert!(matches!(
        reason_of(&r),
        FeedbackReason::ReferenceInvalidNoisy
    ));
}
#[test]
fn aba_collecting_and_partial_ranges_report_the_reference_phase() {
    let r = feedback_evaluate_aba(1.0, 2.0, 2, 4.0, Some(1.9), Some(2.1), Some(1.9), Some(2.1));
    assert!(matches!(reason_of(&r), FeedbackReason::CollectingReference));
    let r = feedback_evaluate_aba(1.0, 2.0, 0, 0.0, Some(1.9), Some(2.1), Some(1.9), None);
    assert!(matches!(
        reason_of(&r),
        FeedbackReason::ReferencePartialRangeInconsistent
    ));
    let r = feedback_evaluate_aba(1.0, 2.0, 2, 4.0, None, None, None, None);
    assert!(matches!(reason_of(&r), FeedbackReason::CandidateNoisy));
}
#[test]
fn aba_noisy_windows_and_unrecovered_reference_are_distinguished() {
    let r = feedback_evaluate_aba(1.0, 2.0, 3, 6.0, None, None, None, None);
    assert!(matches!(reason_of(&r), FeedbackReason::CandidateNoisy));
    let r = feedback_evaluate_aba(1.0, 2.0, 3, 6.0, Some(1.9), Some(2.1), None, None);
    assert!(matches!(reason_of(&r), FeedbackReason::ReferenceNoisy));
    let r = feedback_evaluate_aba(
        1.0,
        2.0,
        3,
        12.0,
        Some(1.9),
        Some(2.1),
        Some(3.9),
        Some(4.1),
    );
    assert!(matches!(
        reason_of(&r),
        FeedbackReason::ReferenceDidNotRecover
    ));
    assert_eq!(r.reference, 4.0);
}
#[test]
fn aba_outcome_confirms_gain_and_refuses_unbeaten_candidate() {
    let confirmed =
        feedback_evaluate_aba(2.5, 1.0, 3, 7.8, Some(0.9), Some(1.1), Some(2.5), Some(2.7));
    assert!(matches!(
        reason_of(&confirmed),
        FeedbackReason::AbaConfirmed
    ));
    assert_eq!(confirmed.accepted, 1);
    assert_eq!(confirmed.candidate, 1.0);
    assert_eq!(confirmed.reference, 2.6);
    assert!((confirmed.improvement_absolute - 1.6).abs() < 1e-9);
    assert!((confirmed.median_improvement - 1.6).abs() < 1e-9);

    let beaten =
        feedback_evaluate_aba(2.5, 2.0, 3, 6.6, Some(1.9), Some(2.1), Some(2.1), Some(2.3));
    assert!(matches!(
        reason_of(&beaten),
        FeedbackReason::ReferenceNotBeaten
    ));
    assert_eq!(beaten.accepted, 0);
}
#[test]
fn impossible_partial_range_checks_each_bound_and_the_pair() {
    let impossible = feedback_impossible_partial_range;
    assert!(!impossible(0, 0.0, None, None));
    assert!(impossible(0, 0.0, Some(1.0), None));
    assert!(impossible(0, 0.0, None, Some(1.0)));
    assert!(!impossible(1, 1.0, Some(1.0), None));
    assert!(impossible(1, 1.5, Some(1.0), None));
    assert!(!impossible(2, 2.0, Some(1.0), None));
    assert!(impossible(2, 1.0, Some(1.0), None));
    assert!(!impossible(2, 4.0, None, Some(2.0)));
    assert!(impossible(2, 5.0, None, Some(2.0)));
    assert!(impossible(2, 1.0, Some(f64::NAN), None));
    assert!(impossible(2, 1.0, Some(-1.0), None));
    assert!(impossible(2, 1.0, None, Some(MAX_QUIET_LOAD + 1.0)));
    assert!(impossible(2, 1.0, Some(3.0), Some(2.0)));
    assert!(!impossible(2, 4.0, Some(1.0), Some(3.0)));
    assert!(impossible(2, 5.0, Some(1.0), Some(3.0)));
    assert!(!impossible(1, 1.0, Some(1.0), Some(1.0)));
    assert!(impossible(1, 2.0, Some(1.0), Some(1.0)));
}
#[test]
fn single_phase_feedback_reports_reason_for_each_phase() {
    let r = feedback_evaluate(0.5, 3, 6.0, None, None);
    assert!(matches!(
        reason_of(&r),
        FeedbackReason::BaselineNotMeasurable
    ));
    let r = feedback_evaluate(2.0, -1, 0.0, None, None);
    assert!(matches!(
        reason_of(&r),
        FeedbackReason::CandidateCountInvalid
    ));
    let r = feedback_evaluate(2.0, 1, 10.0, None, None);
    assert!(matches!(
        reason_of(&r),
        FeedbackReason::CandidateTotalInvalid
    ));
    let r = feedback_evaluate(2.0, 1, 1.0, None, None);
    assert!(matches!(reason_of(&r), FeedbackReason::CollectingCandidate));
    let r = feedback_evaluate(2.0, 1, 1.0, Some(1.5), None);
    assert!(matches!(
        reason_of(&r),
        FeedbackReason::CandidatePartialRangeInconsistent
    ));
    let r = feedback_evaluate(2.0, 4, 8.0, None, None);
    assert!(matches!(
        reason_of(&r),
        FeedbackReason::CandidateCountInconsistent
    ));
    let r = feedback_evaluate(2.0, 3, 100.0, None, None);
    assert!(matches!(
        reason_of(&r),
        FeedbackReason::CandidateInvalidNoisy
    ));
    let r = feedback_evaluate(2.0, 3, 6.0, None, None);
    assert!(matches!(reason_of(&r), FeedbackReason::CandidateNoisy));
    let r = feedback_evaluate(2.0, 3, 3.0, Some(0.9), Some(1.1));
    assert!(matches!(reason_of(&r), FeedbackReason::CandidateImproved));
    assert_eq!(r.accepted, 1);
    let r = feedback_evaluate(1.0, 3, 3.0, Some(0.9), Some(1.1));
    assert!(matches!(reason_of(&r), FeedbackReason::CandidateNoBenefit));
}
