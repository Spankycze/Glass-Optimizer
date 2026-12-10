use super::part1::*;
use super::part2::*;

use super::*;

#[test]
fn first_run_starts_clean_unless_forced() {
    let eval = evaluate_transition("13.95.0", None, false);
    assert_eq!(eval.consecutive_failures, 0);
    assert_eq!(eval.safe_mode, 0);
    assert_eq!(eval.previous_incomplete, 0);
    assert_eq!(eval.version_matched, 0);

    let forced = evaluate_transition("13.95.0", None, true);
    assert_eq!(forced.consecutive_failures, 0);
    assert_eq!(forced.safe_mode, 1);
}

#[test]
fn incomplete_same_version_escalates_and_triggers_safe_mode_at_three() {
    let e1 = evaluate_transition("13.95.0", Some(("13.95.0", 0, 1000, None)), false);
    assert_eq!(e1.consecutive_failures, 1);
    assert_eq!(e1.safe_mode, 0);
    assert_eq!(e1.previous_incomplete, 1);
    assert_eq!(e1.version_matched, 1);

    let e2 = evaluate_transition("13.95.0", Some(("13.95.0", 1, 2000, Some(1500))), false);
    assert_eq!(e2.consecutive_failures, 2);
    assert_eq!(e2.safe_mode, 0);
    assert_eq!(e2.previous_incomplete, 1);

    let e3 = evaluate_transition("13.95.0", Some(("13.95.0", 2, 3000, Some(1500))), false);
    assert_eq!(e3.consecutive_failures, 3);
    assert_eq!(e3.safe_mode, 1);
    assert_eq!(e3.previous_incomplete, 1);
}

#[test]
fn completed_run_and_equal_timestamps_reset_failures() {
    let exact_equal =
        evaluate_transition("13.95.0", Some(("13.95.0", 2, 5000, Some(5000))), false);
    assert_eq!(exact_equal.consecutive_failures, 0);
    assert_eq!(exact_equal.safe_mode, 0);
    assert_eq!(exact_equal.previous_incomplete, 0);
    assert_eq!(exact_equal.version_matched, 1);

    let later = evaluate_transition("13.95.0", Some(("13.95.0", 4, 5000, Some(5001))), false);
    assert_eq!(later.consecutive_failures, 0);
    assert_eq!(later.safe_mode, 0);
}

#[test]
fn version_comparison_is_case_insensitive_and_version_change_resets() {
    let same_case_folded =
        evaluate_transition("13.95.0-BETA", Some(("13.95.0-beta", 2, 1000, None)), false);
    assert_eq!(same_case_folded.consecutive_failures, 3);
    assert_eq!(same_case_folded.safe_mode, 1);
    assert_eq!(same_case_folded.version_matched, 1);

    let upgraded = evaluate_transition("13.96.0", Some(("13.95.0", 5, 1000, None)), false);
    assert_eq!(upgraded.consecutive_failures, 0);
    assert_eq!(upgraded.safe_mode, 0);
    assert_eq!(upgraded.version_matched, 0);
}

#[test]
fn registry_value_decoders_handle_unaligned_bytes_safely() {
    let wide_hello = to_wide_nul("13.95.0");
    let mut raw = Vec::new();
    for u in &wide_hello {
        raw.extend_from_slice(&u.to_le_bytes());
    }
    assert_eq!(
        String::from_utf16_lossy(&decode_reg_sz_utf16(&raw)),
        "13.95.0"
    );
    // Odd trailing byte is ignored cleanly without panic.
    raw.push(0xAA);
    assert_eq!(
        String::from_utf16_lossy(&decode_reg_sz_utf16(&raw)),
        "13.95.0"
    );

    let dword_bytes = 2i32.to_le_bytes();
    assert_eq!(decode_reg_dword(REG_DWORD, &dword_bytes), Some(2));
    assert_eq!(decode_reg_dword(REG_DWORD, &[1, 2]), None);

    let binary_utc: i64 = 0x48DC_1234_5678_9ABC_u64 as i64;
    let qword_bytes = binary_utc.to_le_bytes();
    assert_eq!(decode_reg_qword(REG_QWORD, &qword_bytes), Some(binary_utc));
    assert_eq!(decode_reg_qword(REG_QWORD, &[0; 4]), None);
}

#[test]
fn ffi_evaluate_roundtrip_and_invalid_argument_rejection() {
    let cur = to_wide_nul("13.95.0");
    let prev = to_wide_nul("13.95.0");
    let mut out = CrashLoopEvaluation::default();

    let rc = spanky_crash_loop_evaluate(
        cur.as_ptr(),
        1,
        prev.as_ptr(),
        2,
        10_000,
        1,
        9_000,
        0,
        &mut out,
    );
    assert_eq!(rc, RC_OK);
    assert_eq!(out.consecutive_failures, 3);
    assert_eq!(out.safe_mode, 1);
    assert_eq!(out.previous_incomplete, 1);
    assert_eq!(out.version_matched, 1);

    // Null output pointer or invalid boolean flag must return RC_ERROR.
    assert_eq!(
        spanky_crash_loop_evaluate(
            cur.as_ptr(),
            0,
            std::ptr::null(),
            0,
            0,
            0,
            0,
            0,
            std::ptr::null_mut()
        ),
        RC_ERROR
    );
    assert_eq!(
        spanky_crash_loop_evaluate(cur.as_ptr(), 2, std::ptr::null(), 0, 0, 0, 0, 0, &mut out),
        RC_ERROR
    );
    assert_eq!(
        spanky_crash_loop_write_hkcu(std::ptr::null(), cur.as_ptr(), 0, 1, 0),
        RC_ERROR
    );
}
