//! Pure measurement history window, sample guard, and trial-phase rules
//! for `AiTweakMeasuredRuntime`.

use std::panic::catch_unwind;

const MAX_PHASE_UNITS: usize = 64;
const TICKS_PER_SECOND: i64 = 10_000_000;
const STALE_SAMPLE_TICKS: i64 = 15 * TICKS_PER_SECOND;
const MIN_SAMPLE_GAP_TICKS: i64 = 5 * TICKS_PER_SECOND;
const TRIAL_TIMEOUT_TICKS: i64 = 10 * 60 * TICKS_PER_SECOND;
const MAX_HISTORY_ENTRIES: i32 = 32;
const DEFAULT_OBSERVATION_SECONDS: i32 = 180;
const MAX_SECONDS_CLAMP: i32 = 3600;

pub const RC_INVALID: i32 = -1;

pub const GUARD_CLEAR: i32 = 0;
pub const GUARD_STALE_OR_FUTURE: i32 = 1;
pub const GUARD_GAME_ACTIVE: i32 = 2;
pub const GUARD_HIGH_LOAD: i32 = 3;

pub const SAMPLE_PROCEED: i32 = 0;
pub const SAMPLE_WINDOW_READY: i32 = 1;
pub const SAMPLE_SKIP_TOO_SOON: i32 = 2;
pub const SAMPLE_ABORT_DUPLICATE_OR_ORDER: i32 = 3;
pub const SAMPLE_ABORT_TIMED_OUT: i32 = 4;
pub const SAMPLE_ABORT_WORKLOAD_CHANGED: i32 = 5;

/// Input for evaluating whether a new live sample should be admitted into an active measured trial.
#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct TrialSampleInput {
    pub sample_utc_ticks: i64,
    pub trial_started_utc_ticks: i64,
    pub max_prior_utc_ticks: i64,
    pub last_phase_sample_utc_ticks: i64,
    pub phase_sample_count: i32,
    pub samples_per_window: i32,
    pub has_prior_samples: u8,
    pub has_baseline_workload: u8,
    pub workload_matches_baseline: u8,
    pub _reserved: u8,
}

fn parse_flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

pub(crate) fn classify_trial_phase(phase: &str) -> i32 {
    match phase {
        "Baseline A" => 0,
        "Applying B" => 1,
        "Candidate B" => 2,
        "Reference A" => 3,
        "Accepting B" => 4,
        "Recovery" => 5,
        _ => RC_INVALID,
    }
}

pub(crate) fn evaluate_sample_guard(
    now_utc_ticks: i64,
    sample_utc_ticks: i64,
    game_active: bool,
    load: f64,
) -> i32 {
    let delta = (now_utc_ticks as i128 - sample_utc_ticks as i128).abs();
    if delta > STALE_SAMPLE_TICKS as i128 {
        return GUARD_STALE_OR_FUTURE;
    }
    if game_active {
        return GUARD_GAME_ACTIVE;
    }
    if load > 35.0 {
        return GUARD_HIGH_LOAD;
    }
    GUARD_CLEAR
}

pub(crate) fn evaluate_trial_sample(input: &TrialSampleInput) -> Option<i32> {
    let has_prior = parse_flag(input.has_prior_samples)?;
    let has_baseline = parse_flag(input.has_baseline_workload)?;
    let workload_matches = parse_flag(input.workload_matches_baseline)?;
    if input.phase_sample_count < 0 || input.samples_per_window <= 0 {
        return None;
    }

    if has_prior && input.sample_utc_ticks <= input.max_prior_utc_ticks {
        return Some(SAMPLE_ABORT_DUPLICATE_OR_ORDER);
    }
    let elapsed_since_start =
        input.sample_utc_ticks as i128 - input.trial_started_utc_ticks as i128;
    if elapsed_since_start > TRIAL_TIMEOUT_TICKS as i128 {
        return Some(SAMPLE_ABORT_TIMED_OUT);
    }
    if has_baseline && !workload_matches {
        return Some(SAMPLE_ABORT_WORKLOAD_CHANGED);
    }
    if input.phase_sample_count > 0 {
        let gap = input.sample_utc_ticks as i128 - input.last_phase_sample_utc_ticks as i128;
        if gap < MIN_SAMPLE_GAP_TICKS as i128 {
            return Some(SAMPLE_SKIP_TOO_SOON);
        }
    }
    let next_count = input.phase_sample_count.saturating_add(1);
    if next_count >= input.samples_per_window {
        Some(SAMPLE_WINDOW_READY)
    } else {
        Some(SAMPLE_PROCEED)
    }
}

pub(crate) fn clamp_observation_seconds(configured: i32) -> i32 {
    let base = if configured > 0 {
        configured
    } else {
        DEFAULT_OBSERVATION_SECONDS
    };
    base.clamp(0, MAX_SECONDS_CLAMP)
}

pub(crate) fn clamp_cooldown_seconds(configured: i32) -> i32 {
    configured.clamp(0, MAX_SECONDS_CLAMP)
}

pub(crate) fn history_trim_count(current_count: i32) -> i32 {
    if current_count < 0 {
        RC_INVALID
    } else {
        (current_count - MAX_HISTORY_ENTRIES).max(0)
    }
}

/// Validates a persisted measured-trial phase string.
/// Returns `0..=5` for known phases or `-1` for invalid/null.
#[no_mangle]
pub extern "C" fn spanky_ai_tweak_trial_phase_valid(phase: *const u16) -> i32 {
    catch_unwind(|| {
        let Some(text) = (unsafe { crate::read_bounded_utf16(phase, MAX_PHASE_UNITS) }) else {
            return RC_INVALID;
        };
        classify_trial_phase(&text)
    })
    .unwrap_or(RC_INVALID)
}

/// Evaluates the live sample freshness/game/load blocker.
/// Returns `0` (clear), `1` (stale/future), `2` (game), `3` (high load), or `-1` (invalid).
#[no_mangle]
pub extern "C" fn spanky_ai_tweak_evaluate_sample_guard(
    now_utc_ticks: i64,
    sample_utc_ticks: i64,
    game_active: u8,
    load: f64,
) -> i32 {
    catch_unwind(|| {
        let Some(game) = parse_flag(game_active) else {
            return RC_INVALID;
        };
        evaluate_sample_guard(now_utc_ticks, sample_utc_ticks, game, load)
    })
    .unwrap_or(RC_INVALID)
}

/// Evaluates sample ordering, timeout, workload stability, cadence, and window completion.
/// Returns `0..=5` or `-1` on invalid input.
#[no_mangle]
pub extern "C" fn spanky_ai_tweak_evaluate_trial_sample(input: *const TrialSampleInput) -> i32 {
    catch_unwind(|| {
        if input.is_null() {
            return RC_INVALID;
        }
        // SAFETY: `input` was verified non-null and points to a caller-owned `TrialSampleInput`.
        let data = unsafe { *input };
        evaluate_trial_sample(&data).unwrap_or(RC_INVALID)
    })
    .unwrap_or(RC_INVALID)
}

/// Clamps observation window seconds with the 180s default when non-positive.
#[no_mangle]
pub extern "C" fn spanky_ai_tweak_clamp_observation_seconds(configured: i32) -> i32 {
    catch_unwind(|| clamp_observation_seconds(configured)).unwrap_or(DEFAULT_OBSERVATION_SECONDS)
}

/// Clamps action cooldown seconds to `[0, 3600]`.
#[no_mangle]
pub extern "C" fn spanky_ai_tweak_clamp_cooldown_seconds(configured: i32) -> i32 {
    catch_unwind(|| clamp_cooldown_seconds(configured)).unwrap_or(0)
}

/// Returns how many oldest history records to trim to enforce the 32-entry cap (`-1` on negative input).
#[no_mangle]
pub extern "C" fn spanky_ai_tweak_history_trim_count(current_count: i32) -> i32 {
    catch_unwind(|| history_trim_count(current_count)).unwrap_or(RC_INVALID)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn to_wide_nul(text: &str) -> Vec<u16> {
        text.encode_utf16().chain(std::iter::once(0)).collect()
    }

    #[test]
    fn trial_phase_validation_matches_exact_six_phases() {
        for (expected, phase) in [
            (0, "Baseline A"),
            (1, "Applying B"),
            (2, "Candidate B"),
            (3, "Reference A"),
            (4, "Accepting B"),
            (5, "Recovery"),
        ] {
            let wide = to_wide_nul(phase);
            assert_eq!(spanky_ai_tweak_trial_phase_valid(wide.as_ptr()), expected);
        }
        let invalid = to_wide_nul("baseline a");
        assert_eq!(
            spanky_ai_tweak_trial_phase_valid(invalid.as_ptr()),
            RC_INVALID
        );
        assert_eq!(
            spanky_ai_tweak_trial_phase_valid(std::ptr::null()),
            RC_INVALID
        );
    }

    #[test]
    fn sample_guard_prioritizes_staleness_then_game_then_load() {
        let now = 1_000_000_000i64;
        assert_eq!(
            spanky_ai_tweak_evaluate_sample_guard(now, now - STALE_SAMPLE_TICKS - 1, 1, 90.0),
            GUARD_STALE_OR_FUTURE
        );
        assert_eq!(
            spanky_ai_tweak_evaluate_sample_guard(now, now + STALE_SAMPLE_TICKS + 1, 0, 10.0),
            GUARD_STALE_OR_FUTURE
        );
        assert_eq!(
            spanky_ai_tweak_evaluate_sample_guard(now, now - STALE_SAMPLE_TICKS, 1, 90.0),
            GUARD_GAME_ACTIVE
        );
        assert_eq!(
            spanky_ai_tweak_evaluate_sample_guard(now, now, 0, 35.1),
            GUARD_HIGH_LOAD
        );
        assert_eq!(
            spanky_ai_tweak_evaluate_sample_guard(now, now, 0, 35.0),
            GUARD_CLEAR
        );
        assert_eq!(
            spanky_ai_tweak_evaluate_sample_guard(now, now, 2, 10.0),
            RC_INVALID
        );
    }

    #[test]
    fn trial_sample_window_rules_cover_order_timeout_workload_cadence_and_completion() {
        let base = 10_000_000_000i64;
        let mut input = TrialSampleInput {
            sample_utc_ticks: base + 10 * TICKS_PER_SECOND,
            trial_started_utc_ticks: base,
            max_prior_utc_ticks: base + 10 * TICKS_PER_SECOND,
            last_phase_sample_utc_ticks: base + 10 * TICKS_PER_SECOND,
            phase_sample_count: 1,
            samples_per_window: 3,
            has_prior_samples: 1,
            has_baseline_workload: 1,
            workload_matches_baseline: 1,
            _reserved: 0,
        };
        assert_eq!(
            spanky_ai_tweak_evaluate_trial_sample(&input),
            SAMPLE_ABORT_DUPLICATE_OR_ORDER
        );

        input.sample_utc_ticks = base + TRIAL_TIMEOUT_TICKS + 1;
        assert_eq!(
            spanky_ai_tweak_evaluate_trial_sample(&input),
            SAMPLE_ABORT_TIMED_OUT
        );

        input.sample_utc_ticks = base + 20 * TICKS_PER_SECOND;
        input.workload_matches_baseline = 0;
        assert_eq!(
            spanky_ai_tweak_evaluate_trial_sample(&input),
            SAMPLE_ABORT_WORKLOAD_CHANGED
        );

        input.workload_matches_baseline = 1;
        input.sample_utc_ticks = base + 14 * TICKS_PER_SECOND;
        assert_eq!(
            spanky_ai_tweak_evaluate_trial_sample(&input),
            SAMPLE_SKIP_TOO_SOON
        );

        input.sample_utc_ticks = base + 15 * TICKS_PER_SECOND;
        assert_eq!(
            spanky_ai_tweak_evaluate_trial_sample(&input),
            SAMPLE_PROCEED
        );

        input.phase_sample_count = 2;
        assert_eq!(
            spanky_ai_tweak_evaluate_trial_sample(&input),
            SAMPLE_WINDOW_READY
        );

        assert_eq!(
            spanky_ai_tweak_evaluate_trial_sample(std::ptr::null()),
            RC_INVALID
        );
    }

    #[test]
    fn clamp_and_history_trim_helpers_match_bounds() {
        assert_eq!(spanky_ai_tweak_clamp_observation_seconds(0), 180);
        assert_eq!(spanky_ai_tweak_clamp_observation_seconds(-5), 180);
        assert_eq!(spanky_ai_tweak_clamp_observation_seconds(60), 60);
        assert_eq!(spanky_ai_tweak_clamp_observation_seconds(9999), 3600);

        assert_eq!(spanky_ai_tweak_clamp_cooldown_seconds(-10), 0);
        assert_eq!(spanky_ai_tweak_clamp_cooldown_seconds(120), 120);
        assert_eq!(spanky_ai_tweak_clamp_cooldown_seconds(7200), 3600);

        assert_eq!(spanky_ai_tweak_history_trim_count(32), 0);
        assert_eq!(spanky_ai_tweak_history_trim_count(33), 1);
        assert_eq!(spanky_ai_tweak_history_trim_count(40), 8);
        assert_eq!(spanky_ai_tweak_history_trim_count(-1), RC_INVALID);
    }
}
