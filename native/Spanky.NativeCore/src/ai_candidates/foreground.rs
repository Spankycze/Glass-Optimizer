use super::priority::{priority_indexer, priority_search_ui};
use super::text::{exact_ascii, text};
use super::MAX_NAME;

#[repr(C)]
#[derive(Clone, Copy)]
pub struct ForegroundResponseProbeInput {
    pub(crate) updated_ticks: i64,
    pub(crate) now_ticks: i64,
    pub(crate) workload: i32,
    pub(crate) foreground_pid: i32,
    pub(crate) enabled: u8,
    pub(crate) present: u8,
    pub(crate) updated_kind: u8,
    pub(crate) now_kind: u8,
    pub(crate) game_active: u8,
}

#[repr(C)]
#[derive(Clone, Copy)]
pub struct ForegroundResponseSnapshot {
    pub(crate) observed_ticks: i64,
    pub(crate) window_handle: i64,
    pub(crate) round_trip_ms: f64,
    pub(crate) foreground_pid: i32,
    pub(crate) present: u8,
    pub(crate) round_trip_present: u8,
}

#[repr(C)]
#[derive(Clone, Copy)]
pub struct ForegroundResponseWindow {
    pub(crate) total_ms: f64,
    pub(crate) minimum_ms: f64,
    pub(crate) maximum_ms: f64,
    pub(crate) last_updated_ticks: i64,
    pub(crate) window_handle: i64,
    pub(crate) count: i32,
}

const _: [(); 32] = [(); std::mem::size_of::<ForegroundResponseProbeInput>()];

const _: [(); 32] = [(); std::mem::size_of::<ForegroundResponseSnapshot>()];

const _: [(); 48] = [(); std::mem::size_of::<ForegroundResponseWindow>()];

pub(crate) fn foreground_response_date(ticks: i64) -> bool {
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

pub(crate) fn foreground_response_sample_abi(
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

pub(crate) fn foreground_response_recent(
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

pub(crate) fn foreground_response_fresh(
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

pub(crate) fn foreground_response_average(window: &ForegroundResponseWindow) -> f64 {
    if window.count > 0 {
        window.total_ms / window.count as f64
    } else {
        f64::NAN
    }
}

pub(crate) fn foreground_response_stable(window: &ForegroundResponseWindow) -> bool {
    let average = foreground_response_average(window);
    window.count >= 2
        && window.window_handle != 0
        && average.is_finite()
        && window.maximum_ms >= window.minimum_ms
        && window.maximum_ms - window.minimum_ms <= 12.0_f64.max(average * 1.5)
}

// Called only after both windows are stable and refer to the same HWND.

pub(crate) fn foreground_response_regressed(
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

pub(crate) fn foreground_response_min(left: f64, right: f64) -> f64 {
    if left < right || left.is_nan() || (left == right && left.is_sign_negative()) {
        left
    } else {
        right
    }
}

pub(crate) fn foreground_response_max(left: f64, right: f64) -> f64 {
    if left > right || left.is_nan() || (left == right && !left.is_sign_negative()) {
        left
    } else {
        right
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
    if !foreground_response_add_pointers_ok(current, sample, output) {
        return -1;
    }
    let (current, sample) = (*current, *sample);
    if !foreground_response_add_shaped(&current, &sample, phase_since, now) {
        return -1;
    }
    if !foreground_response_add_accepted(&current, &sample, expected_pid, phase_since, now) {
        return 0;
    }
    *output = foreground_response_accumulated(&current, &sample);
    1
}

fn foreground_response_add_pointers_ok(
    current: *const ForegroundResponseWindow,
    sample: *const ForegroundResponseSnapshot,
    output: *mut ForegroundResponseWindow,
) -> bool {
    !(current.is_null()
        || !current.is_aligned()
        || sample.is_null()
        || !sample.is_aligned()
        || output.is_null()
        || !output.is_aligned())
}

fn foreground_response_add_shaped(
    current: &ForegroundResponseWindow,
    sample: &ForegroundResponseSnapshot,
    phase_since: i64,
    now: i64,
) -> bool {
    foreground_response_sample_abi(sample, phase_since, now)
        && foreground_response_date(current.last_updated_ticks)
}

fn foreground_response_add_accepted(
    current: &ForegroundResponseWindow,
    sample: &ForegroundResponseSnapshot,
    expected_pid: i32,
    phase_since: i64,
    now: i64,
) -> bool {
    foreground_response_fresh(sample, expected_pid, phase_since, now)
        && sample.observed_ticks > current.last_updated_ticks
        && (current.count == 0 || foreground_response_add_continues(current, sample))
}

fn foreground_response_add_continues(
    current: &ForegroundResponseWindow,
    sample: &ForegroundResponseSnapshot,
) -> bool {
    sample.window_handle == current.window_handle
        && sample.observed_ticks - current.last_updated_ticks <= 1_000_000_000
}

fn foreground_response_accumulated(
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
