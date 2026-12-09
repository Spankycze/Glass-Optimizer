use super::types::FeedbackNativeResult;

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub(super) enum FeedbackVerdict {
    Collecting,
    Accepted,
    Rejected,
    Unavailable,
}

#[derive(Clone, Copy, Debug)]
pub(super) struct FeedbackEvaluation {
    pub(super) verdict: FeedbackVerdict,
    pub(super) improvement_percent: f64,
    pub(super) improvement_absolute: f64,
}

pub(super) fn classify_feedback_verdict(
    result: FeedbackNativeResult,
    aba: bool,
) -> FeedbackVerdict {
    if !matches!(result.ready, 0 | 1)
        || !matches!(result.accepted, 0 | 1)
        || ![
            result.improvement_percent,
            result.improvement_absolute,
            result.candidate,
            result.reference,
            result.median_improvement,
            result.spread,
            result.allowed,
        ]
        .into_iter()
        .all(f64::is_finite)
    {
        return FeedbackVerdict::Unavailable;
    }
    let expected_ready = i32::from(!matches!(result.reason, 5 | 15));
    let expected_accepted = i32::from(matches!(result.reason, 9 | 20));
    if result.ready != expected_ready || result.accepted != expected_accepted {
        return FeedbackVerdict::Unavailable;
    }
    if matches!(result.reason, 8 | 18) {
        if !matches!(result.range_reason, 1..=4) {
            return FeedbackVerdict::Unavailable;
        }
    } else if result.range_reason != 0 {
        return FeedbackVerdict::Unavailable;
    }
    if result.ready == 0 {
        FeedbackVerdict::Collecting
    } else if result.accepted == 1 && ((aba && result.reason == 20) || (!aba && result.reason == 9))
    {
        FeedbackVerdict::Accepted
    } else if (1..=21).contains(&result.reason) {
        FeedbackVerdict::Rejected
    } else {
        FeedbackVerdict::Unavailable
    }
}

pub(super) fn classify_feedback(result: FeedbackNativeResult, aba: bool) -> FeedbackEvaluation {
    let verdict = classify_feedback_verdict(result, aba);
    let accepted = verdict == FeedbackVerdict::Accepted;
    FeedbackEvaluation {
        verdict,
        improvement_percent: if accepted {
            result.improvement_percent
        } else {
            0.0
        },
        improvement_absolute: if accepted {
            result.improvement_absolute
        } else {
            0.0
        },
    }
}
