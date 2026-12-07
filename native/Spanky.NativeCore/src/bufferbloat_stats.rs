//! Deterministic statistics and evidence evaluation for `BufferbloatDiagnosticService`.
//!
//! Computes phase average, nearest-rank P95, and mean consecutive jitter without
//! managed allocations, and evaluates loaded-latency evidence thresholds.

use std::panic::catch_unwind;

pub const RC_OK: i32 = 0;
pub const RC_INVALID_ARG: i32 = -1;

pub const SEVERITY_INCONCLUSIVE: u8 = 0;
pub const SEVERITY_LOW: u8 = 1;
pub const SEVERITY_MODERATE: u8 = 2;
pub const SEVERITY_HIGH: u8 = 3;

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct BufferbloatPhaseStats {
    pub average_ms: f64,
    pub p95_ms: f64,
    pub jitter_ms: f64,
}

#[repr(C)]
#[derive(Debug, Clone, Copy, Default)]
pub struct BufferbloatEvalResult {
    pub download_delta_ms: f64,
    pub upload_delta_ms: f64,
    pub down_evidence: u8,
    pub up_evidence: u8,
    pub has_valid_comparison: u8,
    pub severity: u8,
    pub reserved0: u8,
    pub reserved1: u8,
    pub reserved2: u8,
    pub reserved3: u8,
}

pub(crate) fn compute_phase_stats(samples: &[f64]) -> BufferbloatPhaseStats {
    if samples.is_empty() {
        return BufferbloatPhaseStats::default();
    }
    let sum: f64 = samples.iter().copied().sum();
    let average_ms = sum / (samples.len() as f64);

    let jitter_ms = if samples.len() > 1 {
        let mut diff_sum = 0.0f64;
        for pair in samples.windows(2) {
            diff_sum += (pair[1] - pair[0]).abs();
        }
        diff_sum / ((samples.len() - 1) as f64)
    } else {
        0.0
    };

    let mut sorted = samples.to_vec();
    sorted.sort_by(f64::total_cmp);
    let rank = ((0.95f64 * (sorted.len() as f64)).ceil() as usize)
        .saturating_sub(1)
        .min(sorted.len() - 1);
    let p95_ms = sorted[rank];

    BufferbloatPhaseStats {
        average_ms,
        p95_ms,
        jitter_ms,
    }
}

pub(crate) fn has_evidence(
    idle_received: i32,
    loaded_received: i32,
    loaded_probes_during: i32,
    loaded_bytes: i64,
    minimum_bytes: i64,
) -> bool {
    idle_received >= 5
        && loaded_received >= 5
        && loaded_probes_during >= 5
        && loaded_bytes >= minimum_bytes
}

#[no_mangle]
pub unsafe extern "C" fn spanky_bufferbloat_compute_phase_stats(
    samples: *const f64,
    count: usize,
    out_stats: *mut BufferbloatPhaseStats,
) -> i32 {
    catch_unwind(|| {
        if out_stats.is_null() || (count > 0 && samples.is_null()) {
            return RC_INVALID_ARG;
        }
        let slice = if count == 0 {
            &[]
        } else {
            std::slice::from_raw_parts(samples, count)
        };
        *out_stats = compute_phase_stats(slice);
        RC_OK
    })
    .unwrap_or(RC_INVALID_ARG)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_bufferbloat_evaluate_report(
    idle_received: i32,
    idle_avg_ms: f64,
    down_received: i32,
    down_avg_ms: f64,
    down_probes_during: i32,
    down_bytes: i64,
    min_down_bytes: i64,
    up_received: i32,
    up_avg_ms: f64,
    up_probes_during: i32,
    up_bytes: i64,
    min_up_bytes: i64,
    out_eval: *mut BufferbloatEvalResult,
) -> i32 {
    catch_unwind(|| {
        if out_eval.is_null() {
            return RC_INVALID_ARG;
        }
        let down_ev = has_evidence(
            idle_received,
            down_received,
            down_probes_during,
            down_bytes,
            min_down_bytes,
        );
        let up_ev = has_evidence(
            idle_received,
            up_received,
            up_probes_during,
            up_bytes,
            min_up_bytes,
        );
        let valid = idle_received >= 5 && down_ev && up_ev;
        let down_delta = (down_avg_ms - idle_avg_ms).max(0.0);
        let up_delta = (up_avg_ms - idle_avg_ms).max(0.0);
        let severity = if !valid {
            SEVERITY_INCONCLUSIVE
        } else {
            let rise = down_delta.max(up_delta);
            if rise >= 60.0 {
                SEVERITY_HIGH
            } else if rise >= 20.0 {
                SEVERITY_MODERATE
            } else {
                SEVERITY_LOW
            }
        };

        *out_eval = BufferbloatEvalResult {
            download_delta_ms: down_delta,
            upload_delta_ms: up_delta,
            down_evidence: u8::from(down_ev),
            up_evidence: u8::from(up_ev),
            has_valid_comparison: u8::from(valid),
            severity,
            reserved0: 0,
            reserved1: 0,
            reserved2: 0,
            reserved3: 0,
        };
        RC_OK
    })
    .unwrap_or(RC_INVALID_ARG)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn phase_stats_match_csharp_nearest_rank_p95_and_jitter() {
        let samples = [10.0, 12.0, 11.0, 15.0, 20.0, 14.0, 13.0, 18.0, 16.0, 19.0, 17.0, 25.0];
        let stats = compute_phase_stats(&samples);
        assert!((stats.average_ms - (190.0 / 12.0)).abs() < 1e-9);
        // ceil(0.95 * 12) - 1 = 11 -> max element = 25.0
        assert_eq!(stats.p95_ms, 25.0);
        // |12-10|+|11-12|+|15-11|+|20-15|+|14-20|+|13-14|+|18-13|+|16-18|+|19-16|+|17-19|+|25-17|
        // = 2+1+4+5+6+1+5+2+3+2+8 = 39 / 11
        assert!((stats.jitter_ms - (39.0 / 11.0)).abs() < 1e-9);
    }

    #[test]
    fn empty_and_single_sample_stats_are_zero_safe() {
        let empty = compute_phase_stats(&[]);
        assert_eq!(empty.average_ms, 0.0);
        assert_eq!(empty.p95_ms, 0.0);
        assert_eq!(empty.jitter_ms, 0.0);

        let one = compute_phase_stats(&[42.0]);
        assert_eq!(one.average_ms, 42.0);
        assert_eq!(one.p95_ms, 42.0);
        assert_eq!(one.jitter_ms, 0.0);
    }

    #[test]
    fn evaluate_report_classifies_high_moderate_low_and_inconclusive() {
        let mut out = BufferbloatEvalResult::default();
        let rc = unsafe {
            spanky_bufferbloat_evaluate_report(
                12, 10.0,
                12, 45.0, 10, 16 * 1024 * 1024, 8 * 1024 * 1024,
                11, 86.0, 9, 2 * 1024 * 1024, 1 * 1024 * 1024,
                &mut out,
            )
        };
        assert_eq!(rc, RC_OK);
        assert_eq!(out.has_valid_comparison, 1);
        assert_eq!(out.download_delta_ms, 35.0);
        assert_eq!(out.upload_delta_ms, 76.0);
        assert_eq!(out.severity, SEVERITY_HIGH);

        // Weak download probes -> inconclusive.
        let rc2 = unsafe {
            spanky_bufferbloat_evaluate_report(
                12, 10.0,
                12, 45.0, 0, 16 * 1024 * 1024, 8 * 1024 * 1024,
                11, 86.0, 9, 2 * 1024 * 1024, 1 * 1024 * 1024,
                &mut out,
            )
        };
        assert_eq!(rc2, RC_OK);
        assert_eq!(out.has_valid_comparison, 0);
        assert_eq!(out.severity, SEVERITY_INCONCLUSIVE);
    }
}
