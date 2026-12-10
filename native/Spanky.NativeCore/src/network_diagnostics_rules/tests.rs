use super::part1::*;
use super::part2::*;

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
    assert_eq!(cache_fresh_pure(true, 1000, 1000 + ttl - 1, ttl), Some(true));
    assert_eq!(cache_fresh_pure(true, 1000, 1000 + ttl, ttl), Some(false));
    assert_eq!(cache_fresh_pure(true, 1000, 1000 + ttl + 1, ttl), Some(false));
    assert_eq!(cache_fresh_pure(true, 1000, 1000, -1), None);
}

#[test]
fn transition_snapshot_cacheable_requires_success_and_non_whitespace() {
    let ok = to_utf16_nul("Type : disabled\r\n");
    let blank = to_utf16_nul("   \r\n\t ");
    unsafe {
        assert_eq!(spanky_net_transition_is_snapshot_cacheable(1, ok.as_ptr()), 1);
        assert_eq!(spanky_net_transition_is_snapshot_cacheable(0, ok.as_ptr()), 0);
        assert_eq!(spanky_net_transition_is_snapshot_cacheable(1, blank.as_ptr()), 0);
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
    let samples = [10.0, 20.0, 15.0, 30.0, 25.0, 40.0, 35.0, 50.0, 45.0, 60.0, 55.0, 100.0];
    let mut stats = BufferbloatPhaseStatsFfi::default();
    unsafe {
        assert_eq!(
            spanky_bufferbloat_phase_stats(
                samples.as_ptr(),
                samples.len() as u32,
                &mut stats,
            ),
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
