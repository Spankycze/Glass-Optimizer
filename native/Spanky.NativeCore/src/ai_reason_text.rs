// Reason text is policy output: the numeric code selects the wording, so the
// taxonomy lives here and the managed layer only formats a verdict.
const MAX_REASON_TEXT: usize = 1_048_576;
const EVIDENCE_UNAVAILABLE: &str = "NativeCore performance evidence unavailable";
const ACCUMULATOR_UNAVAILABLE: &str = "NativeCore process accumulator unavailable";

const CANDIDATE_DEFERRAL: &[(i32, &str)] = &[
    (0, ""),
    (1, "Excluded by user: Game DVR/App Capture stay manual"),
    (
        2,
        "Protected/manual or no applicable measured performance candidate",
    ),
    (
        3,
        "Performance candidate waits for observable AppCompat workload",
    ),
    (
        4,
        "Explorer candidate waits for measurable Explorer activity",
    ),
    (5, "Search candidate waits for measurable Search activity"),
    (
        6,
        "Shell candidate waits for measurable Start/Shell activity",
    ),
    (
        7,
        "Safe reversible policy; no applicable live CPU/productivity metric (manual preference)",
    ),
];

const PERFORMANCE_REASON: &[(i32, &str)] = &[
    (0, ""),
    (2, "No comparable active workload"),
    (3, "Invalid measurement values"),
    (4, "Idle/high-load measurements not comparable"),
    (5, "Temperature unavailable or implausible"),
    (6, "Thermal guard"),
    (10, "Insufficient observation window"),
    (11, "Missing/unsafe measurements"),
    (12, "Duplicate/out-of-order/gapped measurements"),
    (13, "Workload changed within window"),
    (14, "Measurements too noisy"),
    (15, "Overlapping/out-of-order A/B/A measurements"),
    (16, "Workload changed; reduced activity is not a gain"),
    (
        21,
        "Foreground workload changed; lower activity is not proof of productivity",
    ),
    (22, "CPU regression"),
    (23, "Reference CPU/workload changed"),
    (24, "Memory regression"),
    (25, "Reference memory/workload changed"),
    (
        26,
        "Original-state reference did not recover baseline; inconclusive",
    ),
    (
        27,
        "Temperature changed between A/B/A windows; inconclusive",
    ),
    (28, "Scheduler-delay regression"),
    (29, "Reference scheduler-delay changed; inconclusive"),
    (30, "No significant repeatable fixed-work improvement"),
];

const COVERAGE_REASON: &[(i32, &str)] = &[
    (0, ""),
    (1, "Native CPU counters require a fresh comparable sample"),
    (2, "Physical memory counters unavailable or inconsistent"),
    (3, "Insufficient readable workload coverage"),
    (4, "NativeCore process accumulator unavailable"),
];

fn reason_text(table: u32, code: i32) -> Option<&'static str> {
    let (rows, unknown) = match table {
        0 => (CANDIDATE_DEFERRAL, EVIDENCE_UNAVAILABLE),
        1 => (PERFORMANCE_REASON, EVIDENCE_UNAVAILABLE),
        2 => (COVERAGE_REASON, ACCUMULATOR_UNAVAILABLE),
        _ => return None,
    };
    match rows.iter().find(|(key, _)| *key == code) {
        Some((_, text)) => Some(text),
        None => Some(unknown),
    }
}

/// Two-phase UTF-16 copy of a reason text. `length` is always written first and
/// an unlisted code for a known table still yields its fail-closed wording, so
/// an empty result can never be mistaken for an accepted measurement.
///
/// # Safety
/// `length` must point to writable, aligned u32 storage. `output` must be null
/// or point to at least `capacity` writable, aligned u16 slots.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_reason_text(
    table: u32,
    code: i32,
    output: *mut u16,
    capacity: u32,
    length: *mut u32,
) -> i32 {
    if length.is_null()
        || !length.is_aligned()
        || capacity as usize > MAX_REASON_TEXT
        || (!output.is_null() && !output.is_aligned())
    {
        return 0;
    }
    *length = 0;
    let Some(text) = reason_text(table, code) else {
        return 0;
    };
    let needed = text.encode_utf16().count();
    *length = needed as u32;
    if output.is_null() {
        return i32::from(capacity == 0);
    }
    if (capacity as usize) < needed {
        return 0;
    }
    let target = std::slice::from_raw_parts_mut(output, needed);
    for (index, unit) in text.encode_utf16().enumerate() {
        target[index] = unit;
    }
    1
}
