//! Foreground WM_NULL round-trip probe and its sliding-window evidence.

use super::priority::{priority_indexer, priority_search_ui};
use super::text::{exact_ascii, text};
use super::MAX_NAME;

#[repr(C)]
#[derive(Clone, Copy)]
pub struct ForegroundResponseProbeInput {
    updated_ticks: i64,
    now_ticks: i64,
    workload: i32,
    foreground_pid: i32,
    enabled: u8,
    present: u8,
    updated_kind: u8,
    now_kind: u8,
    game_active: u8,
}

#[repr(C)]
#[derive(Clone, Copy)]
pub struct ForegroundResponseSnapshot {
    observed_ticks: i64,
    window_handle: i64,
    round_trip_ms: f64,
    foreground_pid: i32,
    present: u8,
    round_trip_present: u8,
}

#[repr(C)]
#[derive(Clone, Copy)]
pub struct ForegroundResponseWindow {
    total_ms: f64,
    minimum_ms: f64,
    maximum_ms: f64,
    last_updated_ticks: i64,
    window_handle: i64,
    count: i32,
}

const _: [(); 32] = [(); std::mem::size_of::<ForegroundResponseProbeInput>()];
const _: [(); 32] = [(); std::mem::size_of::<ForegroundResponseSnapshot>()];
const _: [(); 48] = [(); std::mem::size_of::<ForegroundResponseWindow>()];

fn foreground_response_date(ticks: i64) -> bool {
    (0..=3_155_378_975_999_999_999).contains(&ticks)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_foreground_response_can_probe(
    input: *const ForegroundResponseProbeInput,
    foreground: *const u16,
    foreground_length: u32,
) -> i32 {
    if input.is_null() || !input.is_aligned() {
        return -1;
    }
    let input = &*input;
    if input.enabled > 1 || input.present > 1 || input.game_active > 1 {
        return -1;
    }
    if input.enabled == 0 || input.workload != 3 {
        return 0;
    }
    let fresh = crate::ai_power::spanky_ai_power_status_fresh(
        input.present,
        input.updated_ticks,
        input.updated_kind,
        input.now_ticks,
        input.now_kind,
        200_000_000,
    );
    if fresh != 1 {
        return fresh;
    }
    if input.present == 0 || input.game_active != 0 || input.foreground_pid <= 0 {
        return 0;
    }
    let foreground = if foreground_length == 0 {
        &[]
    } else {
        let Some(value) = text(foreground, foreground_length, i32::MAX as usize) else {
            return -1;
        };
        value
    };
    let blank = foreground
        .iter()
        .all(|&c| char::from_u32(c as u32).is_some_and(crate::net_semantics::is_cs_whitespace));
    i32::from(!blank && !priority_indexer(foreground) && !priority_search_ui(foreground))
}

fn foreground_response_sample_abi(
    sample: &ForegroundResponseSnapshot,
    phase_since: i64,
    now: i64,
) -> bool {
    sample.present <= 1
        && sample.round_trip_present <= 1
        && foreground_response_date(sample.observed_ticks)
        && foreground_response_date(phase_since)
        && foreground_response_date(now)
}

fn foreground_response_recent(
    sample: &ForegroundResponseSnapshot,
    expected_pid: i32,
    phase_since: i64,
    now: i64,
) -> bool {
    sample.present == 1
        && expected_pid > 0
        && sample.foreground_pid == expected_pid
        && sample.observed_ticks > phase_since
        && sample.observed_ticks <= now
        && now - sample.observed_ticks <= 650_000_000
}

fn foreground_response_fresh(
    sample: &ForegroundResponseSnapshot,
    expected_pid: i32,
    phase_since: i64,
    now: i64,
) -> bool {
    foreground_response_recent(sample, expected_pid, phase_since, now)
        && sample.window_handle != 0
        && sample.round_trip_present == 1
        && sample.round_trip_ms.is_finite()
        && (0.0..=80.0).contains(&sample.round_trip_ms)
}

// Queries: FreshValid, NativeProbeFailedDuringTrial, WindowSwitched, display.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_foreground_response_sample(
    query: u32,
    sample: *const ForegroundResponseSnapshot,
    expected_pid: i32,
    expected_window_handle: i64,
    phase_since: i64,
    now: i64,
    reason: *const u16,
    reason_length: u32,
) -> i32 {
    if sample.is_null() || !sample.is_aligned() || query > 3 {
        return -1;
    }
    let sample = &*sample;
    if !foreground_response_sample_abi(sample, phase_since, now) {
        return -1;
    }
    match query {
        0 => i32::from(foreground_response_fresh(
            sample,
            expected_pid,
            phase_since,
            now,
        )),
        2 => i32::from(
            expected_window_handle != 0
                && foreground_response_fresh(sample, expected_pid, phase_since, now)
                && sample.window_handle != expected_window_handle,
        ),
        _ => {
            let eligible = if query == 1 {
                foreground_response_recent(sample, expected_pid, phase_since, now)
                    && sample.round_trip_present == 0
            } else {
                foreground_response_fresh(sample, expected_pid, 0, now)
            };
            if !eligible || reason_length == 0 || reason_length as usize > MAX_NAME {
                return 0;
            }
            let Some(reason) = text(reason, reason_length, MAX_NAME) else {
                return -1;
            };
            i32::from(if query == 1 {
                [
                    b"native-timeout-or-unavailable".as_slice(),
                    b"probe-unavailable",
                    b"foreground-switched-before-probe",
                    b"foreground-switched-after-probe",
                ]
                .iter()
                .any(|expected| exact_ascii(reason, expected))
            } else {
                exact_ascii(reason, b"WM_NULL-roundtrip")
            })
        }
    }
}

fn foreground_response_average(window: &ForegroundResponseWindow) -> f64 {
    if window.count > 0 {
        window.total_ms / window.count as f64
    } else {
        f64::NAN
    }
}

fn foreground_response_stable(window: &ForegroundResponseWindow) -> bool {
    let average = foreground_response_average(window);
    window.count >= 2
        && window.window_handle != 0
        && average.is_finite()
        && window.maximum_ms >= window.minimum_ms
        && window.maximum_ms - window.minimum_ms <= 12.0_f64.max(average * 1.5)
}

// Called only after both windows are stable and refer to the same HWND.
fn foreground_response_regressed(
    baseline: &ForegroundResponseWindow,
    candidate: &ForegroundResponseWindow,
) -> bool {
    let average = foreground_response_average(baseline);
    average >= 0.0 && foreground_response_average(candidate) > average + 15.0_f64.max(average * 2.0)
}

// Queries: StableWindow, SignificantRegression, ComparableAba. WM_NULL is only a proxy.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_foreground_response_windows(
    query: u32,
    baseline: *const ForegroundResponseWindow,
    candidate: *const ForegroundResponseWindow,
    restored: *const ForegroundResponseWindow,
) -> i32 {
    if baseline.is_null()
        || !baseline.is_aligned()
        || candidate.is_null()
        || !candidate.is_aligned()
        || restored.is_null()
        || !restored.is_aligned()
        || query > 2
    {
        return -1;
    }
    let (baseline, candidate, restored) = (&*baseline, &*candidate, &*restored);
    if !foreground_response_stable(baseline) {
        return 0;
    }
    if query == 0 {
        return 1;
    }
    if !foreground_response_stable(candidate) || baseline.window_handle != candidate.window_handle {
        return 0;
    }
    let average = foreground_response_average(baseline);
    i32::from(if query == 1 {
        foreground_response_regressed(baseline, candidate)
    } else {
        foreground_response_stable(restored)
            && baseline.window_handle == restored.window_handle
            && (foreground_response_average(restored) - average).abs()
                <= 10.0_f64.max(average * 0.5)
    })
}

// .NET Math.Min/Max propagate NaN and distinguish signed zero.
fn foreground_response_min(left: f64, right: f64) -> f64 {
    if left < right || left.is_nan() || (left == right && left.is_sign_negative()) {
        left
    } else {
        right
    }
}

fn foreground_response_max(left: f64, right: f64) -> f64 {
    if left > right || left.is_nan() || (left == right && !left.is_sign_negative()) {
        left
    } else {
        right
    }
}

unsafe fn foreground_response_readable<T>(value: *const T) -> bool {
    !value.is_null() && value.is_aligned()
}

// A populated window only accepts samples of the same HWND within one second.
fn foreground_response_window_continues(
    current: &ForegroundResponseWindow,
    sample: &ForegroundResponseSnapshot,
) -> bool {
    current.count <= 0
        || (sample.window_handle == current.window_handle
            && sample.observed_ticks - current.last_updated_ticks <= 1_000_000_000)
}

fn foreground_response_extends(
    current: &ForegroundResponseWindow,
    sample: &ForegroundResponseSnapshot,
    expected_pid: i32,
    phase_since: i64,
    now: i64,
) -> bool {
    foreground_response_fresh(sample, expected_pid, phase_since, now)
        && sample.observed_ticks > current.last_updated_ticks
        && foreground_response_window_continues(current, sample)
}

// -1: unreadable evidence, 0: the sample does not extend the window, 1: it does.
fn foreground_response_add_status(
    current: &ForegroundResponseWindow,
    sample: &ForegroundResponseSnapshot,
    expected_pid: i32,
    phase_since: i64,
    now: i64,
) -> i32 {
    if !foreground_response_sample_abi(sample, phase_since, now)
        || !foreground_response_date(current.last_updated_ticks)
    {
        return -1;
    }
    i32::from(foreground_response_extends(
        current,
        sample,
        expected_pid,
        phase_since,
        now,
    ))
}

fn foreground_response_advance(
    current: &ForegroundResponseWindow,
    sample: &ForegroundResponseSnapshot,
) -> ForegroundResponseWindow {
    let first = current.count == 0;
    ForegroundResponseWindow {
        count: current.count.wrapping_add(1),
        total_ms: current.total_ms + sample.round_trip_ms,
        minimum_ms: if first {
            sample.round_trip_ms
        } else {
            foreground_response_min(current.minimum_ms, sample.round_trip_ms)
        },
        maximum_ms: if first {
            sample.round_trip_ms
        } else {
            foreground_response_max(current.maximum_ms, sample.round_trip_ms)
        },
        last_updated_ticks: sample.observed_ticks,
        window_handle: sample.window_handle,
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_foreground_response_add(
    current: *const ForegroundResponseWindow,
    sample: *const ForegroundResponseSnapshot,
    expected_pid: i32,
    phase_since: i64,
    now: i64,
    output: *mut ForegroundResponseWindow,
) -> i32 {
    if !foreground_response_readable(current)
        || !foreground_response_readable(sample)
        || !foreground_response_readable(output)
    {
        return -1;
    }
    let (current, sample) = (*current, *sample);
    let status = foreground_response_add_status(&current, &sample, expected_pid, phase_since, now);
    if status != 1 {
        return status;
    }
    *output = foreground_response_advance(&current, &sample);
    1
}

#[cfg(test)]
mod tests {
    use super::*;

    const NOW: i64 = 638_000_000_000_000_000;
    const PHASE_SINCE: i64 = NOW - 1_000_000;
    const OBSERVED: i64 = NOW - 500_000;
    const HANDLE: i64 = 0x1234;
    const PID: i32 = 42;
    // A sentinel count proves the output stays untouched unless the call advances.
    const SENTINEL: i32 = -7;

    fn sample(observed_ticks: i64, round_trip_ms: f64) -> ForegroundResponseSnapshot {
        ForegroundResponseSnapshot {
            observed_ticks,
            window_handle: HANDLE,
            round_trip_ms,
            foreground_pid: PID,
            present: 1,
            round_trip_present: 1,
        }
    }

    fn window(
        count: i32,
        total_ms: f64,
        minimum_ms: f64,
        maximum_ms: f64,
        last_updated_ticks: i64,
    ) -> ForegroundResponseWindow {
        ForegroundResponseWindow {
            total_ms,
            minimum_ms,
            maximum_ms,
            last_updated_ticks,
            window_handle: HANDLE,
            count,
        }
    }

    fn add(
        current: &ForegroundResponseWindow,
        sample: &ForegroundResponseSnapshot,
        expected_pid: i32,
        phase_since: i64,
        now: i64,
    ) -> (i32, ForegroundResponseWindow) {
        let mut output = window(SENTINEL, 0.0, 0.0, 0.0, 0);
        let result = unsafe {
            spanky_ai_foreground_response_add(
                current,
                sample,
                expected_pid,
                phase_since,
                now,
                &mut output,
            )
        };
        (result, output)
    }

    #[test]
    fn the_first_sample_seeds_every_component() {
        let current = window(0, 0.0, 0.0, 0.0, 0);
        let (result, next) = add(&current, &sample(OBSERVED, 7.5), PID, PHASE_SINCE, NOW);
        assert_eq!(result, 1);
        assert_eq!(next.count, 1);
        assert_eq!(next.total_ms, 7.5);
        assert_eq!((next.minimum_ms, next.maximum_ms), (7.5, 7.5));
        assert_eq!(
            (next.last_updated_ticks, next.window_handle),
            (OBSERVED, HANDLE)
        );
    }

    #[test]
    fn a_matching_sample_moves_the_bounds_that_it_exceeds() {
        let current = window(2, 30.0, 5.0, 25.0, OBSERVED - 1_000);
        let (result, next) = add(&current, &sample(OBSERVED, 9.0), PID, PHASE_SINCE, NOW);
        assert_eq!(result, 1);
        assert_eq!(next.count, 3);
        assert_eq!(next.total_ms, 39.0);
        assert_eq!((next.minimum_ms, next.maximum_ms), (5.0, 25.0));

        let (result, next) = add(&current, &sample(OBSERVED, 1.0), PID, PHASE_SINCE, NOW);
        assert_eq!((result, next.minimum_ms, next.maximum_ms), (1, 1.0, 25.0));
        let (result, next) = add(&current, &sample(OBSERVED, 40.0), PID, PHASE_SINCE, NOW);
        assert_eq!((result, next.minimum_ms, next.maximum_ms), (1, 5.0, 40.0));
    }

    #[test]
    fn a_switched_hwnd_or_a_long_gap_does_not_extend_the_window() {
        let current = window(2, 30.0, 5.0, 25.0, OBSERVED - 1_000);
        let switched = ForegroundResponseSnapshot {
            window_handle: HANDLE + 1,
            ..sample(OBSERVED, 9.0)
        };
        let gapped = window(2, 30.0, 5.0, 25.0, OBSERVED - 1_000_000_001);
        let cases = [(&current, switched), (&gapped, sample(OBSERVED, 9.0))];
        for (window, fresh) in cases {
            let (result, next) = add(window, &fresh, PID, PHASE_SINCE, NOW);
            assert_eq!(result, 0);
            assert_eq!(next.count, SENTINEL);
        }
    }

    #[test]
    fn an_ineligible_sample_does_not_extend_the_window() {
        let current = window(2, 30.0, 5.0, 25.0, OBSERVED);
        let cases = [
            (sample(OBSERVED, 9.0), PID, PHASE_SINCE, NOW),
            (sample(OBSERVED + 1, 9.0), PID + 1, PHASE_SINCE, NOW),
            (
                ForegroundResponseSnapshot {
                    present: 0,
                    ..sample(OBSERVED, 9.0)
                },
                PID,
                PHASE_SINCE,
                NOW,
            ),
            (sample(OBSERVED, 80.5), PID, PHASE_SINCE, NOW),
            (sample(OBSERVED, f64::NAN), PID, PHASE_SINCE, NOW),
            (sample(OBSERVED, 9.0), PID, PHASE_SINCE, NOW - 650_000_001),
        ];
        for (fresh, pid, phase_since, now) in cases {
            let (result, next) = add(&current, &fresh, pid, phase_since, now);
            assert_eq!(result, 0);
            assert_eq!(next.count, SENTINEL);
        }
    }

    #[test]
    fn unreadable_evidence_is_rejected_without_touching_the_output() {
        let current = window(0, 0.0, 0.0, 0.0, 0);
        let fresh = sample(OBSERVED, 9.0);
        let mut output = window(SENTINEL, 0.0, 0.0, 0.0, 0);
        let call = |current: *const ForegroundResponseWindow,
                    sample: *const ForegroundResponseSnapshot,
                    output: *mut ForegroundResponseWindow| unsafe {
            spanky_ai_foreground_response_add(current, sample, PID, PHASE_SINCE, NOW, output)
        };
        assert_eq!(call(std::ptr::null(), &fresh, &mut output), -1);
        assert_eq!(call(&current, std::ptr::null(), &mut output), -1);
        assert_eq!(call(&current, &fresh, std::ptr::null_mut()), -1);
        // The present flag is a 0/1 ABI; anything else is unreadable evidence.
        let poisoned = ForegroundResponseSnapshot {
            present: 2,
            ..sample(OBSERVED, 9.0)
        };
        assert_eq!(call(&current, &poisoned, &mut output), -1);
        let poisoned = window(0, 0.0, 0.0, 0.0, -1);
        assert_eq!(call(&poisoned, &fresh, &mut output), -1);
        assert_eq!(output.count, SENTINEL);
    }
}
