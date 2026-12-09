//! Pure cache-freshness, parity-marker, phase-statistics, evidence, and scoring rules for
//! `NetworkTransitionStateService.cs` and `BufferbloatDiagnosticService.cs`
//! (Wave 12a, ABI `0x000D9000`).
//!
//! Basic min/avg/max/jitter/loss latency summaries remain in `network_latency.rs`
//! (no duplication). This module covers:
//! - `NetworkTransitionStateService`:
//!   - `spanky_net_transition_cache_fresh`
//!   - `spanky_net_transition_is_snapshot_cacheable`
//!   - `spanky_net_transition_check_batch_parity`
//! - `BufferbloatDiagnosticService`:
//!   - `spanky_bufferbloat_phase_stats` (average, P95, jitter)
//!   - `spanky_bufferbloat_has_evidence`
//!   - `spanky_bufferbloat_evaluate_report` (deltas, comparison validity, grade)

use std::cmp::Ordering;
use std::mem::size_of;
use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::power_guard::is_whitespace;
use crate::{read_bounded_utf16_units, TOOL_OUTPUT_LIMIT};

const MAX_BUFFERBLOAT_SAMPLES: u32 = 256;
const MIN_BUFFERBLOAT_PROBES: i32 = 5;

/// `spanky_net_transition_check_batch_parity` status codes.
pub const NET_PARITY_NO_MARKER: i32 = 0;
pub const NET_PARITY_MATCH: i32 = 1;
pub const NET_PARITY_MISMATCH: i32 = 2;

/// `spanky_bufferbloat_evaluate_report` severity grade codes.
pub const BUFFERBLOAT_GRADE_INSUFFICIENT: i32 = 0;
pub const BUFFERBLOAT_GRADE_LOW: i32 = 1;
pub const BUFFERBLOAT_GRADE_MODERATE: i32 = 2;
pub const BUFFERBLOAT_GRADE_SEVERE: i32 = 3;

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct BufferbloatPhaseStatsFfi {
    pub average_ms: f64,
    pub p95_ms: f64,
    pub jitter_ms: f64,
}

const _: () = assert!(size_of::<BufferbloatPhaseStatsFfi>() == 24);

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct BufferbloatReportInputFfi {
    pub idle_average_ms: f64,
    pub download_average_ms: f64,
    pub upload_average_ms: f64,
    pub idle_received: i32,
    pub down_evidence: u8,
    pub up_evidence: u8,
    pub reserved0: u8,
    pub reserved1: u8,
}

const _: () = assert!(size_of::<BufferbloatReportInputFfi>() == 32);

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct BufferbloatReportEvalFfi {
    pub download_delta_ms: f64,
    pub upload_delta_ms: f64,
    pub max_rise_ms: f64,
    pub grade: i32,
    pub has_valid_comparison: u8,
    pub reserved0: u8,
    pub reserved1: u8,
    pub reserved2: u8,
}

const _: () = assert!(size_of::<BufferbloatReportEvalFfi>() == 32);

/// Total ordering on `f64` matching `.NET` `double.CompareTo` (NaN sorts before all numbers).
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

/// Mirrors `.NET` `Math.Max(double, double)` (propagates NaN).
fn csharp_max_f64(a: f64, b: f64) -> f64 {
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

fn cache_fresh_pure(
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

fn is_snapshot_cacheable_units(success: bool, stdout_units: &[u16]) -> bool {
    success && stdout_units.iter().any(|&u| !is_whitespace(u))
}

fn trim_utf16_whitespace(units: &[u16]) -> &[u16] {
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

fn contains_ascii_ci(haystack: &[u16], needle: &[u8]) -> bool {
    if needle.is_empty() {
        return true;
    }
    if haystack.len() < needle.len() {
        return false;
    }
    haystack.windows(needle.len()).any(|window| {
        window
            .iter()
            .zip(needle)
            .all(|(&u, &b)| u <= 0x7F && (u as u8).eq_ignore_ascii_case(&b))
    })
}

fn starts_with_ascii(haystack: &[u16], prefix: &[u8]) -> bool {
    haystack.len() >= prefix.len()
        && haystack[..prefix.len()]
            .iter()
            .zip(prefix)
            .all(|(&u, &b)| u == b as u16)
}

fn find_parity_marker_units(standalone: &[u16]) -> Option<&[u16]> {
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

fn contains_units_ordinal_ci(haystack: &[u16], needle: &[u16]) -> bool {
    if needle.is_empty() {
        return true;
    }
    if haystack.len() < needle.len() {
        return false;
    }
    if needle.iter().all(|&u| u <= 0x7F) {
        return haystack.windows(needle.len()).any(|window| {
            window
                .iter()
                .zip(needle)
                .all(|(&h, &n)| h <= 0x7F && (h as u8).eq_ignore_ascii_case(&(n as u8)))
        });
    }
    let hay_lower = String::from_utf16_lossy(haystack).to_lowercase();
    let needle_lower = String::from_utf16_lossy(needle).to_lowercase();
    hay_lower.contains(&needle_lower)
}

fn check_batch_parity_units(standalone: &[u16], batch: &[u16]) -> (i32, Option<String>) {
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

fn compute_bufferbloat_phase_stats(samples: &[f64]) -> Option<BufferbloatPhaseStatsFfi> {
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

fn has_bufferbloat_evidence(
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

fn evaluate_bufferbloat_report(input: &BufferbloatReportInputFfi) -> BufferbloatReportEvalFfi {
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

// ============================================================================
// FFI Exports (ABI 0x000D9000)
// ============================================================================

/// Returns `1` if the network transition cache entry is fresh, `0` if stale/absent,
/// or `-1` on invalid TTL or panic.
#[no_mangle]
pub extern "C" fn spanky_net_transition_cache_fresh(
    has_cache: u8,
    cache_at_ticks: i64,
    now_ticks: i64,
    ttl_ticks: i64,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        match cache_fresh_pure(has_cache != 0, cache_at_ticks, now_ticks, ttl_ticks) {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        }
    }))
    .unwrap_or(-1)
}

/// Returns `1` if a network transition snapshot is eligible for memory/persistent cache,
/// `0` if not, or `-1` on over-limit string or panic.
///
/// # Safety
/// `stdout_text` may be null (treated as empty) or a NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_net_transition_is_snapshot_cacheable(
    success: u8,
    stdout_text: *const u16,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if success == 0 || stdout_text.is_null() {
            return 0;
        }
        let Some(units) = read_bounded_utf16_units(stdout_text, TOOL_OUTPUT_LIMIT) else {
            return -1;
        };
        i32::from(is_snapshot_cacheable_units(true, &units))
    }))
    .unwrap_or(-1)
}

/// Extracts the first characteristic non-volatile line from `standalone_stdout` and checks
/// whether `batch_stdout` contains it (case-insensitive).
///
/// Return values:
/// - `1` (`NET_PARITY_MATCH`): marker found and matched in `batch_stdout`.
/// - `0` (`NET_PARITY_NO_MARKER`): no qualifying marker found in `standalone_stdout`.
/// - `2` (`NET_PARITY_MISMATCH`): marker found but missing from `batch_stdout`; if `marker_buf`
///   is non-null and `marker_cap > 0`, copies as many UTF-8 bytes as fit (on a UTF-8 char
///   boundary) and writes the copied byte count to `out_marker_len`.
/// - `-1`: invalid pointer / over-limit / panic.
///
/// # Safety
/// `standalone_stdout` and `batch_stdout` must be NUL-terminated UTF-16 strings.
/// `marker_buf` must be writable for `marker_cap` bytes unless null.
/// `out_marker_len` must be aligned and writable unless null.
#[no_mangle]
pub unsafe extern "C" fn spanky_net_transition_check_batch_parity(
    standalone_stdout: *const u16,
    batch_stdout: *const u16,
    marker_buf: *mut u8,
    marker_cap: usize,
    out_marker_len: *mut usize,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if standalone_stdout.is_null() || batch_stdout.is_null() {
            return -1;
        }
        if !out_marker_len.is_null() {
            if !out_marker_len.is_aligned() {
                return -1;
            }
            *out_marker_len = 0;
        }
        let Some(standalone_units) = read_bounded_utf16_units(standalone_stdout, TOOL_OUTPUT_LIMIT)
        else {
            return -1;
        };
        let Some(batch_units) = read_bounded_utf16_units(batch_stdout, TOOL_OUTPUT_LIMIT) else {
            return -1;
        };
        let (code, maybe_marker) = check_batch_parity_units(&standalone_units, &batch_units);
        if code == NET_PARITY_MISMATCH {
            if let Some(marker) = maybe_marker {
                if !marker_buf.is_null() && marker_cap > 0 {
                    let bytes = marker.as_bytes();
                    let mut copy_len = bytes.len().min(marker_cap);
                    while copy_len > 0 && !marker.is_char_boundary(copy_len) {
                        copy_len -= 1;
                    }
                    if copy_len > 0 {
                        std::ptr::copy_nonoverlapping(bytes.as_ptr(), marker_buf, copy_len);
                    }
                    if !out_marker_len.is_null() {
                        *out_marker_len = copy_len;
                    }
                }
            }
        }
        code
    }))
    .unwrap_or(-1)
}

/// Computes `average_ms`, `p95_ms`, and `jitter_ms` for a bufferbloat phase.
///
/// Returns `1` on success or `-1` on invalid buffers/arguments or panic.
///
/// # Safety
/// `values` must be aligned and readable for `count` entries unless `count == 0`.
/// `result` must be aligned and writable and must not overlap `values`.
#[no_mangle]
pub unsafe extern "C" fn spanky_bufferbloat_phase_stats(
    values: *const f64,
    count: u32,
    result: *mut BufferbloatPhaseStatsFfi,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if result.is_null() || !result.is_aligned() || count > MAX_BUFFERBLOAT_SAMPLES {
            return -1;
        }
        if count > 0 && (values.is_null() || !values.is_aligned()) {
            return -1;
        }
        let samples = if count == 0 {
            &[]
        } else {
            std::slice::from_raw_parts(values, count as usize)
        };
        let Some(stats) = compute_bufferbloat_phase_stats(samples) else {
            return -1;
        };
        result.write(stats);
        1
    }))
    .unwrap_or(-1)
}

/// Returns `1` if a loaded bufferbloat phase has sufficient ICMP and transfer evidence,
/// `0` otherwise, or `-1` on panic.
#[no_mangle]
pub extern "C" fn spanky_bufferbloat_has_evidence(
    idle_received: i32,
    loaded_received: i32,
    probes_during_traffic: i32,
    transfer_bytes: i64,
    minimum_bytes: i64,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        i32::from(has_bufferbloat_evidence(
            idle_received,
            loaded_received,
            probes_during_traffic,
            transfer_bytes,
            minimum_bytes,
        ))
    }))
    .unwrap_or(-1)
}

/// Evaluates a bufferbloat report's latency deltas, comparison validity, and severity grade.
///
/// Returns `1` on success or `-1` on null/unaligned pointer or panic.
///
/// # Safety
/// `input` must be aligned and readable. `result` must be aligned and writable.
#[no_mangle]
pub unsafe extern "C" fn spanky_bufferbloat_evaluate_report(
    input: *const BufferbloatReportInputFfi,
    result: *mut BufferbloatReportEvalFfi,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if input.is_null() || !input.is_aligned() || result.is_null() || !result.is_aligned() {
            return -1;
        }
        let eval = evaluate_bufferbloat_report(&*input);
        result.write(eval);
        1
    }))
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn to_utf16_nul(s: &str) -> Vec<u16> {
        let mut out: Vec<u16> = s.encode_utf16().collect();
        out.push(0);
        out
    }

    #[test]
    fn transition_cache_freshness_respects_ttl_and_absence() {
        let ttl = 90 * 10_000_000i64;
        assert_eq!(cache_fresh_pure(false, 1000, 1000, ttl), Some(false));
        assert_eq!(
            cache_fresh_pure(true, 1000, 1000 + ttl - 1, ttl),
            Some(true)
        );
        assert_eq!(cache_fresh_pure(true, 1000, 1000 + ttl, ttl), Some(false));
        assert_eq!(
            cache_fresh_pure(true, 1000, 1000 + ttl + 1, ttl),
            Some(false)
        );
        assert_eq!(cache_fresh_pure(true, 1000, 1000, -1), None);
    }

    #[test]
    fn transition_snapshot_cacheable_requires_success_and_non_whitespace() {
        let ok = to_utf16_nul("Type : disabled\r\n");
        let blank = to_utf16_nul("   \r\n\t ");
        unsafe {
            assert_eq!(
                spanky_net_transition_is_snapshot_cacheable(1, ok.as_ptr()),
                1
            );
            assert_eq!(
                spanky_net_transition_is_snapshot_cacheable(0, ok.as_ptr()),
                0
            );
            assert_eq!(
                spanky_net_transition_is_snapshot_cacheable(1, blank.as_ptr()),
                0
            );
            assert_eq!(
                spanky_net_transition_is_snapshot_cacheable(1, std::ptr::null()),
                0
            );
        }
    }

    #[test]
    fn transition_batch_parity_skips_volatile_headers_and_matches_case_insensitively() {
        let standalone = to_utf16_nul(
            "Querying active state...\r\n\
             Dotaz na aktivni stav...\r\n\
             ---\r\n\
             short\r\n\
             Random Time : 12s\r\n\
             Teredo Parameters\r\n\
             Type : disabled\r\n",
        );
        let batch_ok = to_utf16_nul("header\r\nteredo parameters\r\nType : disabled\r\n");
        let batch_miss = to_utf16_nul("header\r\nsomething else\r\n");
        let mut buf = [0u8; 64];
        let mut len = 0usize;
        unsafe {
            assert_eq!(
                spanky_net_transition_check_batch_parity(
                    standalone.as_ptr(),
                    batch_ok.as_ptr(),
                    buf.as_mut_ptr(),
                    buf.len(),
                    &mut len,
                ),
                NET_PARITY_MATCH
            );
            assert_eq!(len, 0);

            assert_eq!(
                spanky_net_transition_check_batch_parity(
                    standalone.as_ptr(),
                    batch_miss.as_ptr(),
                    buf.as_mut_ptr(),
                    buf.len(),
                    &mut len,
                ),
                NET_PARITY_MISMATCH
            );
            assert_eq!(
                std::str::from_utf8(&buf[..len]).unwrap_or(""),
                "Teredo Parameters"
            );
        }
    }

    #[test]
    fn transition_batch_parity_reports_no_marker_when_only_excluded_lines_exist() {
        let standalone = to_utf16_nul("Querying...\r\n---\r\nshort\r\n");
        let batch = to_utf16_nul("anything");
        unsafe {
            assert_eq!(
                spanky_net_transition_check_batch_parity(
                    standalone.as_ptr(),
                    batch.as_ptr(),
                    std::ptr::null_mut(),
                    0,
                    std::ptr::null_mut(),
                ),
                NET_PARITY_NO_MARKER
            );
        }
    }

    #[test]
    fn bufferbloat_phase_stats_matches_csharp_p95_avg_and_jitter() {
        let samples = [
            10.0, 20.0, 15.0, 30.0, 25.0, 40.0, 35.0, 50.0, 45.0, 60.0, 55.0, 100.0,
        ];
        let mut stats = BufferbloatPhaseStatsFfi::default();
        unsafe {
            assert_eq!(
                spanky_bufferbloat_phase_stats(samples.as_ptr(), samples.len() as u32, &mut stats,),
                1
            );
        }
        let expected_avg: f64 = samples.iter().sum::<f64>() / 12.0;
        // ceil(0.95 * 12) - 1 = ceil(11.4) - 1 = 12 - 1 = 11 -> sorted[11] = 100.0
        assert!((stats.average_ms - expected_avg).abs() < 1e-12);
        assert_eq!(stats.p95_ms, 100.0);
        // jitter: |20-10|+|15-20|+|30-15|+|25-30|+|40-25|+|35-40|+|50-35|+|45-50|+|60-45|+|55-60|+|100-55|
        // = 10+5+15+5+15+5+15+5+15+5+45 = 140 / 11
        assert!((stats.jitter_ms - (140.0 / 11.0)).abs() < 1e-12);

        // Empty sample list -> all zeros.
        unsafe {
            assert_eq!(
                spanky_bufferbloat_phase_stats(std::ptr::null(), 0, &mut stats),
                1
            );
        }
        assert_eq!(stats.average_ms, 0.0);
        assert_eq!(stats.p95_ms, 0.0);
        assert_eq!(stats.jitter_ms, 0.0);
    }

    #[test]
    fn bufferbloat_evidence_and_report_grading_match_policy_smoke() {
        assert_eq!(
            spanky_bufferbloat_has_evidence(12, 12, 10, 16 * 1024 * 1024, 8 * 1024 * 1024),
            1
        );
        assert_eq!(
            spanky_bufferbloat_has_evidence(12, 12, 0, 16 * 1024 * 1024, 8 * 1024 * 1024),
            0
        );
        assert_eq!(
            spanky_bufferbloat_has_evidence(4, 12, 10, 16 * 1024 * 1024, 8 * 1024 * 1024),
            0
        );

        // Severe: idle=10, down=45 (delta=35), up=86 (delta=76) -> max=76 >= 60 -> SEVERE
        let severe_in = BufferbloatReportInputFfi {
            idle_average_ms: 10.0,
            download_average_ms: 45.0,
            upload_average_ms: 86.0,
            idle_received: 12,
            down_evidence: 1,
            up_evidence: 1,
            reserved0: 0,
            reserved1: 0,
        };
        let mut out = BufferbloatReportEvalFfi::default();
        unsafe {
            assert_eq!(spanky_bufferbloat_evaluate_report(&severe_in, &mut out), 1);
        }
        assert_eq!(out.has_valid_comparison, 1);
        assert_eq!(out.download_delta_ms, 35.0);
        assert_eq!(out.upload_delta_ms, 76.0);
        assert_eq!(out.max_rise_ms, 76.0);
        assert_eq!(out.grade, BUFFERBLOAT_GRADE_SEVERE);

        // Moderate: rise = 25 -> MODERATE
        let mod_in = BufferbloatReportInputFfi {
            upload_average_ms: 30.0,
            download_average_ms: 35.0,
            ..severe_in
        };
        unsafe {
            assert_eq!(spanky_bufferbloat_evaluate_report(&mod_in, &mut out), 1);
        }
        assert_eq!(out.grade, BUFFERBLOAT_GRADE_MODERATE);

        // Low: rise = 5 (clamped negative delta to 0) -> LOW
        let low_in = BufferbloatReportInputFfi {
            download_average_ms: 8.0,
            upload_average_ms: 15.0,
            ..severe_in
        };
        unsafe {
            assert_eq!(spanky_bufferbloat_evaluate_report(&low_in, &mut out), 1);
        }
        assert_eq!(out.download_delta_ms, 0.0);
        assert_eq!(out.upload_delta_ms, 5.0);
        assert_eq!(out.grade, BUFFERBLOAT_GRADE_LOW);

        // Insufficient: missing down_evidence -> INSUFFICIENT
        let weak_in = BufferbloatReportInputFfi {
            down_evidence: 0,
            ..severe_in
        };
        unsafe {
            assert_eq!(spanky_bufferbloat_evaluate_report(&weak_in, &mut out), 1);
        }
        assert_eq!(out.has_valid_comparison, 0);
        assert_eq!(out.grade, BUFFERBLOAT_GRADE_INSUFFICIENT);
    }
}
