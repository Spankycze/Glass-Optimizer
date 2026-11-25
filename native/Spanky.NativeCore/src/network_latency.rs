use std::cmp::Ordering;
use std::mem::size_of;
use std::panic::catch_unwind;

const MAX_NETWORK_LATENCY_SAMPLES: u32 = 64;

#[derive(Clone, Copy)]
struct NetworkLatencySummary {
    min_ms: f64,
    avg_ms: f64,
    max_ms: f64,
    jitter_ms: f64,
    loss_percent: f64,
}

#[repr(C)]
pub(crate) struct NetworkLatencySummaryFfi {
    min_ms: f64,
    avg_ms: f64,
    max_ms: f64,
    jitter_ms: f64,
    loss_percent: f64,
}

const _: () = assert!(size_of::<NetworkLatencySummaryFfi>() == 40);

fn compare_doubles(left: f64, right: f64) -> Ordering {
    if left.is_nan() {
        if right.is_nan() {
            Ordering::Equal
        } else {
            Ordering::Less
        }
    } else if right.is_nan() {
        Ordering::Greater
    } else if left < right {
        Ordering::Less
    } else if left > right {
        Ordering::Greater
    } else {
        Ordering::Equal
    }
}

fn network_latency_summary(samples: &[f64], sent: i32) -> Option<NetworkLatencySummary> {
    if sent <= 0
        || samples.len() > MAX_NETWORK_LATENCY_SAMPLES as usize
        || samples.len() > sent as usize
    {
        return None;
    }
    if samples.is_empty() {
        return Some(NetworkLatencySummary {
            min_ms: 0.0,
            avg_ms: 0.0,
            max_ms: 0.0,
            jitter_ms: 0.0,
            loss_percent: 100.0,
        });
    }

    let mut min_ms = samples[0];
    let mut max_ms = samples[0];
    let mut sum = 0.0;
    for &value in samples {
        if compare_doubles(value, min_ms) == Ordering::Less {
            min_ms = value;
        }
        if compare_doubles(value, max_ms) == Ordering::Greater {
            max_ms = value;
        }
        sum += value;
    }

    let mut jitter_sum = 0.0;
    for pair in samples.windows(2) {
        jitter_sum += (pair[1] - pair[0]).abs();
    }

    Some(NetworkLatencySummary {
        min_ms,
        avg_ms: sum / samples.len() as f64,
        max_ms,
        jitter_ms: if samples.len() > 1 {
            jitter_sum / (samples.len() - 1) as f64
        } else {
            0.0
        },
        loss_percent: 100.0 * (sent - samples.len() as i32) as f64 / sent as f64,
    })
}

/// Returns 1 after writing a summary, or -1 for invalid buffers or arguments.
///
/// # Safety
/// `values` must be aligned and readable for `count` entries unless `count` is zero.
/// `result` must be aligned and writable and must not overlap `values`.
#[no_mangle]
pub unsafe extern "C" fn spanky_network_latency_summary(
    values: *const f64,
    count: u32,
    sent: i32,
    result: *mut NetworkLatencySummaryFfi,
) -> i32 {
    catch_unwind(|| {
        if result.is_null()
            || !result.is_aligned()
            || sent <= 0
            || count > MAX_NETWORK_LATENCY_SAMPLES
            || count > sent as u32
        {
            return -1;
        }
        if count > 0 && (values.is_null() || !values.is_aligned()) {
            return -1;
        }

        let samples = if count == 0 {
            &[]
        } else {
            // SAFETY: The caller owns `count` aligned, live `f64` values for the full call.
            unsafe { std::slice::from_raw_parts(values, count as usize) }
        };
        let Some(summary) = network_latency_summary(samples, sent) else {
            return -1;
        };
        // SAFETY: The caller owns an aligned, writable result slot that does not alias the input.
        unsafe {
            result.write(NetworkLatencySummaryFfi {
                min_ms: summary.min_ms,
                avg_ms: summary.avg_ms,
                max_ms: summary.max_ms,
                jitter_ms: summary.jitter_ms,
                loss_percent: summary.loss_percent,
            });
        }
        1
    })
    .unwrap_or(-1)
}
