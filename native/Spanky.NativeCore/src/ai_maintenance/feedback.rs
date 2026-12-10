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

mod part1;
mod part2;

#[allow(unused_imports)]
pub(super) use part1::{
    feedback_compare_candidate, feedback_evaluate, feedback_impossible_partial_range,
    feedback_noisy, feedback_stable_window, feedback_verdict,
};
#[allow(unused_imports)]
pub(super) use part2::{feedback_evaluate_aba};
#[allow(unused_imports)]
pub use part2::{spanky_ai_feedback_evaluate, spanky_ai_feedback_evaluate_aba};
