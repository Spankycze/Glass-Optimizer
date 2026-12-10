use super::*;

/// Total ordering on `f64` matching `.NET` `double.CompareTo` (NaN sorts before all numbers).
pub(super) fn compare_doubles(left: f64, right: f64) -> Ordering {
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

/// Mirrors `.NET` `Math.Max(double, double)` (propagates NaN).
pub(super) fn csharp_max_f64(a: f64, b: f64) -> f64 {
    if a.is_nan() || b.is_nan() {
        f64::NAN
    } else if a >= b {
        a
    } else {
        b
    }
}

// ============================================================================
// NetworkTransitionStateService pure rules
// ============================================================================

pub(super) fn cache_fresh_pure(
    has_cache: bool,
    cache_at_ticks: i64,
    now_ticks: i64,
    ttl_ticks: i64,
) -> Option<bool> {
    if ttl_ticks < 0 {
        return None;
    }
    if !has_cache {
        return Some(false);
    }
    let elapsed = (now_ticks as i128) - (cache_at_ticks as i128);
    Some(elapsed < (ttl_ticks as i128))
}

pub(super) fn is_snapshot_cacheable_units(success: bool, stdout_units: &[u16]) -> bool {
    success && stdout_units.iter().any(|&u| !is_whitespace(u))
}

pub(super) fn trim_utf16_whitespace(units: &[u16]) -> &[u16] {
    let mut start = 0usize;
    while start < units.len() && is_whitespace(units[start]) {
        start += 1;
    }
    let mut end = units.len();
    while end > start && is_whitespace(units[end - 1]) {
        end -= 1;
    }
    &units[start..end]
}

pub(super) fn contains_ascii_ci(haystack: &[u16], needle: &[u8]) -> bool {
    if needle.is_empty() {
        return true;
    }
    if haystack.len() < needle.len() {
        return false;
    }
    haystack.windows(needle.len()).any(|window| {
        window.iter().zip(needle).all(|(&u, &b)| {
            u <= 0x7F && (u as u8).eq_ignore_ascii_case(&b)
        })
    })
}

pub(super) fn starts_with_ascii(haystack: &[u16], prefix: &[u8]) -> bool {
    haystack.len() >= prefix.len()
        && haystack[..prefix.len()]
            .iter()
            .zip(prefix)
            .all(|(&u, &b)| u == b as u16)
}

pub(super) fn find_parity_marker_units(standalone: &[u16]) -> Option<&[u16]> {
    for line in standalone.split(|&u| u == 0x000D || u == 0x000A) {
        if line.is_empty() {
            continue;
        }
        let trimmed = trim_utf16_whitespace(line);
        if trimmed.len() >= 7
            && !contains_ascii_ci(trimmed, b"Querying")
            && !contains_ascii_ci(trimmed, b"Dotaz")
            && !contains_ascii_ci(trimmed, b"Random Time")
            && !starts_with_ascii(trimmed, b"---")
        {
            return Some(trimmed);
        }
    }
    None
}

pub(super) fn contains_units_ordinal_ci(haystack: &[u16], needle: &[u16]) -> bool {
    if needle.is_empty() {
        return true;
    }
    if haystack.len() < needle.len() {
        return false;
    }
    if needle.iter().all(|&u| u <= 0x7F) {
        return haystack.windows(needle.len()).any(|window| {
            window.iter().zip(needle).all(|(&h, &n)| {
                h <= 0x7F && (h as u8).eq_ignore_ascii_case(&(n as u8))
            })
        });
    }
    let hay_lower = String::from_utf16_lossy(haystack).to_lowercase();
    let needle_lower = String::from_utf16_lossy(needle).to_lowercase();
    hay_lower.contains(&needle_lower)
}

pub(super) fn check_batch_parity_units(standalone: &[u16], batch: &[u16]) -> (i32, Option<String>) {
    let Some(marker) = find_parity_marker_units(standalone) else {
        return (NET_PARITY_NO_MARKER, None);
    };
    if contains_units_ordinal_ci(batch, marker) {
        (NET_PARITY_MATCH, None)
    } else {
        (NET_PARITY_MISMATCH, Some(String::from_utf16_lossy(marker)))
    }
}

// ============================================================================
// BufferbloatDiagnosticService pure rules
// ============================================================================

pub(super) fn compute_bufferbloat_phase_stats(samples: &[f64]) -> Option<BufferbloatPhaseStatsFfi> {
    if samples.len() > MAX_BUFFERBLOAT_SAMPLES as usize {
        return None;
    }
    if samples.is_empty() {
        return Some(BufferbloatPhaseStatsFfi::default());
    }
    let n = samples.len();
    let mut sum = 0.0f64;
    for &v in samples {
        sum += v;
    }
    let average_ms = sum / (n as f64);

    let mut jitter = 0.0f64;
    for pair in samples.windows(2) {
        jitter += (pair[1] - pair[0]).abs();
    }
    if n > 1 {
        jitter /= (n - 1) as f64;
    }

    let mut sorted = samples.to_vec();
    sorted.sort_by(|&a, &b| compare_doubles(a, b));
    let p95_idx = ((0.95 * (n as f64)).ceil() as usize)
        .saturating_sub(1)
        .min(n - 1);

    Some(BufferbloatPhaseStatsFfi {
        average_ms,
        p95_ms: sorted[p95_idx],
        jitter_ms: jitter,
    })
}

pub(super) fn has_bufferbloat_evidence(
    idle_received: i32,
    loaded_received: i32,
    probes_during_traffic: i32,
    transfer_bytes: i64,
    minimum_bytes: i64,
) -> bool {
    idle_received >= MIN_BUFFERBLOAT_PROBES
        && loaded_received >= MIN_BUFFERBLOAT_PROBES
        && probes_during_traffic >= MIN_BUFFERBLOAT_PROBES
        && transfer_bytes >= minimum_bytes
}

pub(super) fn evaluate_bufferbloat_report(input: &BufferbloatReportInputFfi) -> BufferbloatReportEvalFfi {
    let download_delta_ms = csharp_max_f64(0.0, input.download_average_ms - input.idle_average_ms);
    let upload_delta_ms = csharp_max_f64(0.0, input.upload_average_ms - input.idle_average_ms);
    let has_valid = input.idle_received >= MIN_BUFFERBLOAT_PROBES
        && input.down_evidence != 0
        && input.up_evidence != 0;
    let max_rise_ms = csharp_max_f64(download_delta_ms, upload_delta_ms);
    let grade = if !has_valid {
        BUFFERBLOAT_GRADE_INSUFFICIENT
    } else if max_rise_ms >= 60.0 {
        BUFFERBLOAT_GRADE_SEVERE
    } else if max_rise_ms >= 20.0 {
        BUFFERBLOAT_GRADE_MODERATE
    } else {
        BUFFERBLOAT_GRADE_LOW
    };
    BufferbloatReportEvalFfi {
        download_delta_ms,
        upload_delta_ms,
        max_rise_ms,
        grade,
        has_valid_comparison: u8::from(has_valid),
        reserved0: 0,
        reserved1: 0,
        reserved2: 0,
    }
}
