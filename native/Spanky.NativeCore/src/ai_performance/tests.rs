use std::cmp::Ordering;

use super::compare::{performance_result, spanky_ai_performance_compare};
use super::epp::{
    spanky_ai_epp_approval, spanky_ai_epp_early_abort, spanky_ai_epp_identity, spanky_ai_epp_time,
};
use super::epp_evidence::{epp_text, spanky_ai_epp_evidence};
use super::samples::{
    sample_blocker, spanky_ai_performance_window_blocker, window_blocker, window_blocker_prefix,
};
use super::sampling::{
    spanky_ai_process_cpu, spanky_ai_sample_coverage, spanky_ai_sample_cpu,
    spanky_ai_sample_cpu_comparable, spanky_ai_sample_temperature, spanky_ai_sample_used_memory_mb,
};
use super::statistics::{
    median, number_order, spanky_ai_performance_median, spanky_ai_performance_window_median,
};
use super::{EppApproval, PerformanceSample, MAX_SAMPLES, TICKS_PER_SECOND};

const TEN_SECONDS: i64 = 10 * TICKS_PER_SECOND;
const MINUTE: i64 = 60 * TICKS_PER_SECOND;

fn units(value: &str) -> Vec<u16> {
    value.encode_utf16().collect()
}

fn sample(workload: &[u16], ticks: i64, fixed_work: f64, cpu: f64) -> PerformanceSample {
    PerformanceSample {
        ticks,
        cpu,
        memory: 1024.0,
        delay: 10.0,
        fixed_work,
        foreground: 5.0,
        temperature: 50.0,
        workload: workload.as_ptr(),
        workload_len: workload.len() as u32,
        valid: 1,
        temperature_present: 1,
    }
}

fn window_at(
    workload: &[u16],
    start: i64,
    count: usize,
    fixed_work: f64,
    cpu: f64,
) -> Vec<PerformanceSample> {
    (0..count)
        .map(|index| {
            sample(
                workload,
                start + index as i64 * TEN_SECONDS,
                fixed_work,
                cpu,
            )
        })
        .collect()
}

fn compare(
    baseline: &[PerformanceSample],
    candidate: &[PerformanceSample],
    reference: &[PerformanceSample],
) -> (i32, f64) {
    let mut improvement = -1.0;
    let result = unsafe {
        spanky_ai_performance_compare(
            baseline.as_ptr(),
            baseline.len() as u32,
            candidate.as_ptr(),
            candidate.len() as u32,
            reference.as_ptr(),
            reference.len() as u32,
            &mut improvement,
        )
    };
    (result, improvement)
}

fn evidence(query: u32, value: &[u16]) -> i32 {
    unsafe { spanky_ai_epp_evidence(query, value.as_ptr(), value.len() as i32) }
}

#[test]
fn median_orders_values_and_averages_the_middle_pair() {
    assert_eq!(median(&mut [3.0, 1.0, 2.0]), 2.0);
    assert_eq!(median(&mut [4.0, 1.0, 3.0, 2.0]), 2.5);
    assert_eq!(median(&mut [7.0]), 7.0);
}

#[test]
fn median_reports_empty_input_as_nan_and_orders_nan_first() {
    assert!(median(&mut []).is_nan());
    assert_eq!(median(&mut [2.0, f64::NAN, 1.0]), 1.0);
    assert_eq!(number_order(&1.0, &1.0), Ordering::Equal);
}

#[test]
fn performance_median_copies_small_inputs_onto_the_stack() {
    let input = [9.0, 1.0, 5.0, 3.0, 7.0];
    let mut output = 0.0;
    assert_eq!(
        unsafe { spanky_ai_performance_median(input.as_ptr(), input.len() as u32, &mut output) },
        1
    );
    assert_eq!(output, 5.0);

    let large: Vec<f64> = (0..33).map(f64::from).collect();
    assert_eq!(
        unsafe { spanky_ai_performance_median(large.as_ptr(), large.len() as u32, &mut output) },
        1
    );
    assert_eq!(output, 16.0);
}

#[test]
fn performance_median_reports_an_empty_window_as_nan() {
    let mut output = 0.0;
    assert_eq!(
        unsafe { spanky_ai_performance_median(std::ptr::null(), 0, &mut output) },
        1
    );
    assert!(output.is_nan());
}

#[test]
fn performance_median_rejects_unreadable_output_and_oversized_input() {
    let input = [1.0];
    let mut output = 0.0;
    assert_eq!(
        unsafe { spanky_ai_performance_median(input.as_ptr(), 1, std::ptr::null_mut()) },
        0
    );
    assert_eq!(
        unsafe {
            spanky_ai_performance_median(input.as_ptr(), MAX_SAMPLES as u32 + 1, &mut output)
        },
        0
    );
}

#[test]
fn sample_blocker_reports_each_gate_in_order() {
    let workload = units("game");
    let valid = sample(&workload, 0, 10.0, 20.0);
    assert_eq!(sample_blocker(&valid), 0);

    let mut broken = sample(&workload, 0, 10.0, 20.0);
    broken.valid = 0;
    assert_eq!(sample_blocker(&broken), 1);

    broken = sample(&workload, 0, 10.0, 20.0);
    broken.workload_len = 0;
    assert_eq!(sample_blocker(&broken), 2);

    broken = sample(&workload, 0, 10.0, f64::NAN);
    assert_eq!(sample_blocker(&broken), 3);

    broken = sample(&workload, 0, f64::NAN, 20.0);
    assert_eq!(sample_blocker(&broken), 3);

    broken = sample(&workload, 0, 10.0, 40.0);
    assert_eq!(sample_blocker(&broken), 4);

    broken = sample(&workload, 0, 10.0, 20.0);
    broken.temperature_present = 0;
    assert_eq!(sample_blocker(&broken), 5);

    broken = sample(&workload, 0, 10.0, 20.0);
    broken.temperature = -11.0;
    assert_eq!(sample_blocker(&broken), 5);

    broken = sample(&workload, 0, 10.0, 20.0);
    broken.temperature = 75.0;
    assert_eq!(sample_blocker(&broken), 6);
}

#[test]
fn window_blocker_reports_length_span_validity_cadence_and_workload() {
    let workload = units("game");
    let short = window_at(&workload, 0, 5, 10.0, 20.0);
    assert_eq!(unsafe { window_blocker(&short) }, 10);

    let narrow: Vec<PerformanceSample> = (0..6)
        .map(|index| sample(&workload, index * 4 * TICKS_PER_SECOND, 10.0, 20.0))
        .collect();
    assert_eq!(unsafe { window_blocker(&narrow) }, 10);

    let mut invalid = window_at(&workload, 0, 6, 10.0, 20.0);
    invalid[2].memory = 0.0;
    assert_eq!(unsafe { window_blocker(&invalid) }, 11);

    let mut wide = window_at(&workload, 0, 6, 10.0, 20.0);
    wide[3].ticks += 40 * TICKS_PER_SECOND;
    assert_eq!(unsafe { window_blocker(&wide) }, 12);

    let mut changed = window_at(&workload, 0, 6, 10.0, 20.0);
    let other = units("browser");
    changed[4].workload = other.as_ptr();
    changed[4].workload_len = other.len() as u32;
    assert_eq!(unsafe { window_blocker(&changed) }, 13);
}

#[test]
fn window_blocker_rejects_a_noisy_fixed_work_window() {
    let workload = units("game");
    let mut window = window_at(&workload, 0, 6, 10.0, 20.0);
    for (index, sample) in window.iter_mut().enumerate() {
        sample.fixed_work = if index % 2 == 0 { 10.0 } else { 12.0 };
    }
    assert_eq!(unsafe { window_blocker(&window) }, 14);
    assert_ne!(unsafe { window_blocker_prefix(&window) }, 14);
}

#[test]
fn performance_window_blocker_guards_the_ffi_boundary() {
    let workload = units("game");
    let window = window_at(&workload, 0, 6, 10.0, 20.0);
    assert_eq!(
        unsafe { spanky_ai_performance_window_blocker(window.as_ptr(), 6) },
        0
    );
    assert_eq!(
        unsafe { spanky_ai_performance_window_blocker(std::ptr::null(), 1) },
        -1
    );
    assert_eq!(
        unsafe { spanky_ai_performance_window_blocker(window.as_ptr(), MAX_SAMPLES as u32 + 1) },
        -1
    );

    let mut untrusted = window_at(&workload, 0, 6, 10.0, 20.0);
    untrusted[0].ticks = -1;
    assert_eq!(
        unsafe { spanky_ai_performance_window_blocker(untrusted.as_ptr(), 6) },
        -1
    );
}

#[test]
fn performance_window_median_uses_the_requested_metric() {
    let workload = units("game");
    let mut window = window_at(&workload, 0, 6, 10.0, 20.0);
    for (index, sample) in window.iter_mut().enumerate() {
        sample.fixed_work = 10.0 + index as f64;
    }
    let mut output = 0.0;
    assert_eq!(
        unsafe { spanky_ai_performance_window_median(window.as_ptr(), 6, 0, &mut output) },
        1
    );
    assert_eq!(output, 12.5);
    assert_eq!(
        unsafe { spanky_ai_performance_window_median(window.as_ptr(), 6, 6, &mut output) },
        0
    );
}

#[test]
fn performance_window_median_refuses_an_absent_temperature() {
    let workload = units("game");
    let mut window = window_at(&workload, 0, 6, 10.0, 20.0);
    window[5].temperature_present = 0;
    let mut output = 0.0;
    assert_eq!(
        unsafe { spanky_ai_performance_window_median(window.as_ptr(), 6, 4, &mut output) },
        0
    );
}

#[test]
fn compare_accepts_a_clean_reference_window_and_reports_the_gain() {
    let workload = units("game");
    let baseline = window_at(&workload, 0, 8, 10.0, 20.0);
    let candidate = window_at(&workload, 1_000 * TEN_SECONDS, 8, 7.5, 20.0);
    let reference = window_at(&workload, 2_000 * TEN_SECONDS, 8, 10.0, 20.0);
    assert_eq!(compare(&baseline, &candidate, &reference), (0, 25.0));
}

#[test]
fn compare_dispatches_windows_above_sixteen_to_the_general_path() {
    let workload = units("game");
    let baseline = window_at(&workload, 0, 17, 10.0, 20.0);
    let candidate = window_at(&workload, 1_000 * TEN_SECONDS, 17, 7.5, 20.0);
    let reference = window_at(&workload, 2_000 * TEN_SECONDS, 17, 10.0, 20.0);
    assert_eq!(compare(&baseline, &candidate, &reference), (0, 25.0));
}

#[test]
fn compare_rejects_overlapping_windows_and_a_changed_workload() {
    let workload = units("game");
    let baseline = window_at(&workload, 0, 8, 10.0, 20.0);
    let overlapping = window_at(&workload, 5 * TEN_SECONDS, 8, 10.0, 20.0);
    let reference = window_at(&workload, 2_000 * TEN_SECONDS, 8, 10.0, 20.0);
    assert_eq!(compare(&baseline, &overlapping, &reference).0, 15);

    let candidate = window_at(&workload, 1_000 * TEN_SECONDS, 8, 10.0, 20.0);
    let other = units("browser");
    let changed = window_at(&other, 2_000 * TEN_SECONDS, 8, 10.0, 20.0);
    assert_eq!(compare(&baseline, &candidate, &changed).0, 16);
}

#[test]
fn compare_rejects_a_regressed_candidate_cpu() {
    let workload = units("game");
    let baseline = window_at(&workload, 0, 8, 10.0, 20.0);
    let mut candidate = window_at(&workload, 1_000 * TEN_SECONDS, 8, 7.5, 20.0);
    for sample in &mut candidate {
        sample.cpu = 30.0;
    }
    let reference = window_at(&workload, 2_000 * TEN_SECONDS, 8, 10.0, 20.0);
    assert_eq!(compare(&baseline, &candidate, &reference).0, 22);
}

#[test]
fn compare_rejects_a_changed_foreground_workload() {
    let workload = units("game");
    let baseline = window_at(&workload, 0, 8, 10.0, 20.0);
    let mut candidate = window_at(&workload, 1_000 * TEN_SECONDS, 8, 7.5, 20.0);
    for sample in &mut candidate {
        sample.foreground = 8.0;
    }
    let reference = window_at(&workload, 2_000 * TEN_SECONDS, 8, 10.0, 20.0);
    assert_eq!(compare(&baseline, &candidate, &reference).0, 21);
}

#[test]
fn performance_result_requires_a_ten_percent_gain_over_noise() {
    let mut stats = [[(10.0, 0.0); 6]; 3];
    stats[1][0] = (9.5, 0.0);
    let mut improvement = 0.0;
    assert_eq!(performance_result(&stats, &mut improvement), 30);
    assert_eq!(improvement, 0.0);

    stats[1][0] = (7.5, 0.0);
    assert_eq!(performance_result(&stats, &mut improvement), 0);
    assert_eq!(improvement, 25.0);
}

#[test]
fn performance_result_rejects_a_reference_that_did_not_recover() {
    let mut stats = [[(10.0, 0.0); 6]; 3];
    stats[1][0] = (7.5, 0.0);
    stats[2][0] = (12.0, 0.0);
    let mut improvement = 0.0;
    assert_eq!(performance_result(&stats, &mut improvement), 26);
}

#[test]
fn sample_cpu_and_process_cpu_report_nan_for_unwarmed_counters() {
    assert_eq!(spanky_ai_sample_cpu(1, 25, 0, 100, 0), 75.0);
    assert!(spanky_ai_sample_cpu(0, 25, 0, 100, 0).is_nan());
    assert!(spanky_ai_sample_cpu(1, 25, 0, 100, 100).is_nan());
    assert_eq!(
        spanky_ai_process_cpu(10 * TICKS_PER_SECOND, 10 * TICKS_PER_SECOND, 8),
        12.5
    );
    assert!(spanky_ai_process_cpu(0, 10 * TICKS_PER_SECOND, 8).is_nan());
    assert!(spanky_ai_process_cpu(10, 10, 0).is_nan());
}

#[test]
fn sample_coverage_orders_its_gates() {
    assert_eq!(spanky_ai_sample_coverage(1, 1, 1, 1, 1, 10.0, 10.0), 0);
    assert_eq!(spanky_ai_sample_coverage(0, 1, 1, 1, 1, 10.0, 10.0), 1);
    assert_eq!(spanky_ai_sample_coverage(1, 1, 0, 1, 1, 10.0, 10.0), 2);
    assert_eq!(spanky_ai_sample_coverage(1, 1, 1, 1, 1, 10.0, 2.0), 3);
    assert_eq!(spanky_ai_sample_coverage(1, 1, 1, 1, 0, 10.0, 10.0), 4);
    assert_eq!(spanky_ai_sample_coverage(2, 1, 1, 1, 1, 10.0, 10.0), -1);
}

#[test]
fn cpu_comparison_requires_a_fresh_monotonic_window() {
    assert_eq!(
        spanky_ai_sample_cpu_comparable(1, 1_000, 2_000, 1_000, 2_000, 100, 200),
        1
    );
    assert_eq!(
        spanky_ai_sample_cpu_comparable(1, 1_000, 1_000 + MINUTE + 1, 1_000, 2_000, 100, 200),
        0
    );
    assert_eq!(
        spanky_ai_sample_cpu_comparable(1, 1_000, 2_000, 1_000, 2_000, 200, 100),
        0
    );
    assert_eq!(
        spanky_ai_sample_cpu_comparable(2, 1_000, 2_000, 1_000, 2_000, 100, 200),
        -1
    );
}

#[test]
fn used_memory_reports_mebibytes_and_rejects_inconsistent_pairs() {
    let mut output = 0.0;
    assert_eq!(
        unsafe { spanky_ai_sample_used_memory_mb(4096 * 1_048_576, 2048 * 1_048_576, &mut output) },
        1
    );
    assert_eq!(output, 2048.0);
    assert_eq!(
        unsafe { spanky_ai_sample_used_memory_mb(4, 8, &mut output) },
        0
    );
    assert!(output.is_nan());
    assert_eq!(
        unsafe { spanky_ai_sample_used_memory_mb(8, 4, std::ptr::null_mut()) },
        -1
    );
}

#[test]
fn temperature_expires_after_thirty_seconds() {
    let mut output = 0.0;
    assert_eq!(
        unsafe { spanky_ai_sample_temperature(2 * TEN_SECONDS, 0, 1, 55.0, &mut output) },
        1
    );
    assert_eq!(output, 55.0);
    assert_eq!(
        unsafe { spanky_ai_sample_temperature(40 * TEN_SECONDS, 0, 1, 55.0, &mut output) },
        0
    );
    assert!(output.is_nan());
    assert_eq!(
        unsafe { spanky_ai_sample_temperature(1_000, 1_000, 0, 55.0, &mut output) },
        0
    );
    assert_eq!(
        unsafe { spanky_ai_sample_temperature(1_000, 1_000, 2, 55.0, &mut output) },
        -1
    );
}

#[test]
fn epp_evidence_accepts_only_a_plausible_verified_improvement() {
    let verified = units(
        "A/B/A fixed-work improvement 25% with stable workload; memory/scheduler guards passed",
    );
    assert_eq!(evidence(3, &verified), 1);

    let comma = units(
        "A/B/A fixed-work improvement 25,5% with stable workload; memory/scheduler guards passed",
    );
    assert_eq!(evidence(3, &comma), 1);

    let mixed = units(
        "A/B/A fixed-work improvement 25,5.0% with stable workload; memory/scheduler guards passed",
    );
    assert_eq!(evidence(3, &mixed), 0);

    let small = units(
        "A/B/A fixed-work improvement 9.9% with stable workload; memory/scheduler guards passed",
    );
    assert_eq!(evidence(3, &small), 0);
}

#[test]
fn epp_inconclusive_evidence_wins_over_every_other_shape() {
    let exact = units("Temperature changed; inconclusive");
    let prefixed = units("Trial inconclusive: Temperature changed; inconclusive");
    assert_eq!(evidence(0, &exact), 1);
    let other = units("Trial interrupted: user request");
    assert_eq!(evidence(1, &prefixed), 1);
    assert_eq!(evidence(1, &exact), 1);
    assert_eq!(evidence(1, &other), 0);
    assert_eq!(evidence(3, &exact), 0);
}

#[test]
fn epp_cooldowns_follow_the_interruption_evidence() {
    let inconclusive = units("Temperature changed; inconclusive");
    assert_eq!(evidence(2, &inconclusive), 1200);

    let early_failure = units("Trial interrupted early: sampler failure");
    assert_eq!(evidence(2, &early_failure), 3600);

    let early = units("Trial interrupted early: cancelled");
    assert_eq!(evidence(2, &early), 300);

    let interrupted_failure = units("Trial interrupted: sampler failure");
    assert_eq!(evidence(2, &interrupted_failure), 3600);

    let interrupted = units("Trial interrupted: user request");
    assert_eq!(evidence(2, &interrupted), 1200);

    let other = units("ok");
    assert_eq!(evidence(2, &other), 86400);
    assert_eq!(evidence(9, &other), -1);
}

#[test]
fn epp_text_rejects_unreadable_buffers_and_zero_lengths_are_empty() {
    assert_eq!(unsafe { epp_text(std::ptr::null(), -1) }, Some(&[][..]));
    assert_eq!(unsafe { epp_text(std::ptr::null(), 0) }, Some(&[][..]));
    assert_eq!(unsafe { epp_text(std::ptr::null(), 4) }, None);
    assert_eq!(unsafe { epp_text(std::ptr::null(), -2) }, None);
}

#[test]
fn epp_approval_compares_the_plan_build_and_evidence() {
    let plan = units("Balanced");
    let current = units("Balanced");
    let cpu = units("Ryzen 7");
    let approval = EppApproval {
        plan: plan.as_ptr(),
        current_plan: current.as_ptr(),
        cpu: cpu.as_ptr(),
        plan_len: plan.len() as i32,
        current_plan_len: current.len() as i32,
        cpu_len: cpu.len() as i32,
        epp: 12,
        build: 7,
        current_build: 7,
        checked: 1_000,
        now: 2_000,
    };
    assert_eq!(unsafe { spanky_ai_epp_approval(&approval) }, 1);
    assert_eq!(unsafe { spanky_ai_epp_approval(std::ptr::null()) }, -1);

    let mut stale = EppApproval {
        plan: plan.as_ptr(),
        current_plan: current.as_ptr(),
        cpu: cpu.as_ptr(),
        plan_len: plan.len() as i32,
        current_plan_len: current.len() as i32,
        cpu_len: cpu.len() as i32,
        epp: 12,
        build: 7,
        current_build: 8,
        checked: 1_000,
        now: 2_000,
    };
    assert_eq!(unsafe { spanky_ai_epp_approval(&stale) }, 0);

    stale.current_build = 7;
    stale.epp = 11;
    assert_eq!(unsafe { spanky_ai_epp_approval(&stale) }, 0);
}

#[test]
fn epp_identity_requires_the_same_cpu_and_verified_evidence() {
    let cpu = units("Ryzen 7");
    let verified = units(
        "A/B/A fixed-work improvement 25% with stable workload; memory/scheduler guards passed",
    );
    let other = units("Ryzen 9");
    assert_eq!(
        unsafe {
            spanky_ai_epp_identity(
                cpu.as_ptr(),
                cpu.len() as i32,
                cpu.as_ptr(),
                cpu.len() as i32,
                verified.as_ptr(),
                verified.len() as i32,
            )
        },
        1
    );
    assert_eq!(
        unsafe {
            spanky_ai_epp_identity(
                cpu.as_ptr(),
                cpu.len() as i32,
                other.as_ptr(),
                other.len() as i32,
                verified.as_ptr(),
                verified.len() as i32,
            )
        },
        0
    );
    assert_eq!(
        unsafe {
            spanky_ai_epp_identity(
                std::ptr::null(),
                -1,
                std::ptr::null(),
                -1,
                verified.as_ptr(),
                verified.len() as i32,
            )
        },
        1
    );
    assert_eq!(
        unsafe {
            spanky_ai_epp_identity(
                std::ptr::null(),
                4,
                std::ptr::null(),
                4,
                verified.as_ptr(),
                verified.len() as i32,
            )
        },
        -1
    );
}

#[test]
fn epp_time_expires_by_the_cooldown_of_the_last_evidence() {
    let evidence_text = units("Temperature changed; inconclusive");
    assert_eq!(
        unsafe { spanky_ai_epp_time(0, 1_000, 2_000, std::ptr::null(), 0) },
        1
    );
    assert_eq!(
        unsafe { spanky_ai_epp_time(0, -1, 2_000, std::ptr::null(), 0) },
        -1
    );
    assert_eq!(
        unsafe {
            spanky_ai_epp_time(
                1,
                0,
                2_000,
                evidence_text.as_ptr(),
                evidence_text.len() as i32,
            )
        },
        0
    );
    assert_eq!(
        unsafe {
            spanky_ai_epp_time(
                1,
                1_000,
                2_000,
                evidence_text.as_ptr(),
                evidence_text.len() as i32,
            )
        },
        1
    );
    assert_eq!(
        unsafe {
            spanky_ai_epp_time(
                1,
                1_000,
                1_000 + 1200 * TICKS_PER_SECOND,
                evidence_text.as_ptr(),
                evidence_text.len() as i32,
            )
        },
        0
    );
}

#[test]
fn epp_early_abort_only_reports_a_clean_first_phase() {
    let phase = units("A1");
    let reason = units("ok");
    assert_eq!(
        unsafe {
            spanky_ai_epp_early_abort(
                phase.as_ptr(),
                phase.len() as i32,
                5,
                0,
                0,
                reason.as_ptr(),
                reason.len() as i32,
            )
        },
        1
    );
    let failure = units("device failure");
    assert_eq!(
        unsafe {
            spanky_ai_epp_early_abort(
                phase.as_ptr(),
                phase.len() as i32,
                5,
                0,
                0,
                failure.as_ptr(),
                failure.len() as i32,
            )
        },
        0
    );
}

#[test]
fn ffi_struct_sizes_stay_pinned_to_the_managed_mirrors() {
    assert_eq!(std::mem::size_of::<PerformanceSample>(), 72);
    assert_eq!(std::mem::size_of::<EppApproval>(), 64);
}
