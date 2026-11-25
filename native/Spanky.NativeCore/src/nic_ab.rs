use std::mem::size_of;
use std::panic::catch_unwind;

#[derive(Clone, Copy)]
struct NicAbEvaluation {
    baseline_score: f64,
    trial_score: f64,
    required_gain: f64,
    improved: bool,
}

#[repr(C)]
pub(crate) struct NicAbEvaluationFfi {
    baseline_score: f64,
    trial_score: f64,
    required_gain: f64,
    improved: u32,
}

const _: () = assert!(size_of::<NicAbEvaluationFfi>() == 32);

fn score(avg_ms: f64, jitter_ms: f64, loss_percent: f64) -> f64 {
    avg_ms + (jitter_ms * 1.5) + (loss_percent * 10.0)
}

fn required_gain(baseline_score: f64) -> f64 {
    let scaled = baseline_score * 0.03;
    if baseline_score.is_nan() || scaled.is_nan() {
        f64::NAN
    } else if 0.5 > scaled {
        0.5
    } else {
        scaled
    }
}

fn evaluate_nic_ab(
    baseline_avg_ms: f64,
    baseline_jitter_ms: f64,
    baseline_loss_percent: f64,
    trial_avg_ms: f64,
    trial_jitter_ms: f64,
    trial_loss_percent: f64,
) -> NicAbEvaluation {
    let baseline_score = score(baseline_avg_ms, baseline_jitter_ms, baseline_loss_percent);
    let trial_score = score(trial_avg_ms, trial_jitter_ms, trial_loss_percent);
    let required_gain = required_gain(baseline_score);
    NicAbEvaluation {
        baseline_score,
        trial_score,
        required_gain,
        improved: trial_loss_percent <= baseline_loss_percent
            && trial_score + required_gain < baseline_score,
    }
}

/// Returns 1 after writing an evaluation, or -1 for an invalid result pointer.
///
/// # Safety
/// `result` must be aligned and writable and must remain valid for the full call.
#[no_mangle]
pub unsafe extern "C" fn spanky_evaluate_nic_ab(
    baseline_avg_ms: f64,
    baseline_jitter_ms: f64,
    baseline_loss_percent: f64,
    trial_avg_ms: f64,
    trial_jitter_ms: f64,
    trial_loss_percent: f64,
    result: *mut NicAbEvaluationFfi,
) -> i32 {
    catch_unwind(|| {
        if result.is_null() || !result.is_aligned() {
            return -1;
        }
        let evaluation = evaluate_nic_ab(
            baseline_avg_ms,
            baseline_jitter_ms,
            baseline_loss_percent,
            trial_avg_ms,
            trial_jitter_ms,
            trial_loss_percent,
        );
        // SAFETY: The caller owns an aligned, writable result slot for the full call.
        unsafe {
            result.write(NicAbEvaluationFfi {
                baseline_score: evaluation.baseline_score,
                trial_score: evaluation.trial_score,
                required_gain: evaluation.required_gain,
                improved: u32::from(evaluation.improved),
            });
        }
        1
    })
    .unwrap_or(-1)
}
