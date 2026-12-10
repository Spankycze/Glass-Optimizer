use super::part1::*;
use super::part2::*;

use super::*;

#[test]
fn plan_missing_key_refuses_when_original_existed_and_accepts_otherwise() {
    assert_eq!(
        plan_missing_value_restore(Some(true), false, false, 0, false, None),
        ACTION_REFUSE
    );
    assert_eq!(
        plan_missing_value_restore(Some(false), false, false, 0, false, None),
        ACTION_ALREADY_RESTORED
    );
    assert_eq!(
        plan_missing_value_restore(None, false, false, 0, false, None),
        ACTION_ALREADY_RESTORED
    );
}

#[test]
fn plan_refuses_invalid_counts_and_external_dword_mismatch() {
    assert_eq!(
        plan_missing_value_restore(Some(true), true, true, -1, false, Some(true)),
        ACTION_REFUSE
    );
    assert_eq!(
        plan_missing_value_restore(Some(true), true, true, 0, false, Some(true)),
        ACTION_REFUSE
    );
    assert_eq!(
        plan_missing_value_restore(Some(true), true, true, 1, false, Some(false)),
        ACTION_REFUSE
    );
    assert_eq!(
        plan_missing_value_restore(Some(false), true, true, 1, false, Some(false)),
        ACTION_REFUSE
    );
}

#[test]
fn plan_owned_leaf_removal_requires_exact_single_matching_value_and_no_subkeys() {
    assert_eq!(
        plan_missing_value_restore(Some(false), true, true, 1, false, Some(true)),
        ACTION_REMOVE_OWNED_LEAF
    );
    // Multiple values, subkeys, missing value, or unverified expected value must refuse.
    assert_eq!(
        plan_missing_value_restore(Some(false), true, true, 2, false, Some(true)),
        ACTION_REFUSE
    );
    assert_eq!(
        plan_missing_value_restore(Some(false), true, true, 1, true, Some(true)),
        ACTION_REFUSE
    );
    assert_eq!(
        plan_missing_value_restore(Some(false), true, false, 0, false, None),
        ACTION_REFUSE
    );
    assert_eq!(
        plan_missing_value_restore(Some(false), true, true, 1, false, None),
        ACTION_REFUSE
    );
}

#[test]
fn plan_existing_or_unknown_original_key_removes_only_value_or_is_already_restored() {
    assert_eq!(
        plan_missing_value_restore(Some(true), true, true, 3, true, Some(true)),
        ACTION_REMOVE_ONLY_VALUE
    );
    assert_eq!(
        plan_missing_value_restore(None, true, true, 1, false, None),
        ACTION_REMOVE_ONLY_VALUE
    );
    assert_eq!(
        plan_missing_value_restore(Some(true), true, false, 2, false, None),
        ACTION_ALREADY_RESTORED
    );
    assert_eq!(
        plan_missing_value_restore(None, true, false, 0, false, None),
        ACTION_ALREADY_RESTORED
    );
}

#[test]
fn matches_expected_dword_covers_all_cases() {
    assert_eq!(
        spanky_reg_batch_matches_expected_dword(4, 1, 1, 0, 0),
        MATCH_NULL
    );
    assert_eq!(
        spanky_reg_batch_matches_expected_dword(4, 1, 42, 1, 42),
        MATCH_TRUE
    );
    assert_eq!(
        spanky_reg_batch_matches_expected_dword(4, 1, 41, 1, 42),
        MATCH_FALSE
    );
    assert_eq!(
        spanky_reg_batch_matches_expected_dword(1, 1, 42, 1, 42),
        MATCH_FALSE
    );
    assert_eq!(
        spanky_reg_batch_matches_expected_dword(4, 0, 42, 1, 42),
        MATCH_FALSE
    );
    assert_eq!(
        spanky_reg_batch_matches_expected_dword(4, 2, 0, 1, 0),
        MATCH_INVALID
    );
}

#[test]
fn ffi_rejects_invalid_arguments_and_reads_missing_key_as_absent() {
    let mut val = 0i64;
    let subkey = to_wide_nul(r"Software\SpankyhoOptimizer_NonExistent_UnitTest_Key_99999");
    let name = to_wide_nul("MissingValue");
    assert_eq!(
        spanky_reg_batch_read_dword(1, subkey.as_ptr(), name.as_ptr(), &mut val),
        RC_ABSENT_OR_MISMATCH
    );
    assert_eq!(
        spanky_reg_batch_read_dword(99, subkey.as_ptr(), name.as_ptr(), &mut val),
        RC_ERROR
    );
    assert_eq!(
        spanky_reg_batch_read_dword(1, std::ptr::null(), name.as_ptr(), &mut val),
        RC_ERROR
    );
    assert_eq!(
        spanky_reg_batch_read_dword_handle(0, name.as_ptr(), &mut val),
        RC_ERROR
    );

    let mut buf = [0u16; 16];
    let mut out_len = 0u32;
    assert_eq!(
        spanky_reg_batch_read_string(
            1,
            subkey.as_ptr(),
            name.as_ptr(),
            buf.as_mut_ptr(),
            buf.len() as u32,
            &mut out_len
        ),
        RC_ABSENT_OR_MISMATCH
    );
    assert_eq!(
        spanky_reg_batch_plan_missing_value_restore(2, 1, 1, 1, 0, 1),
        RC_ERROR
    );
}

#[test]
fn trim_trailing_nuls_strips_terminators_only() {
    let mut units = vec![b'A' as u16, 0, b'B' as u16, 0, 0];
    trim_trailing_nuls(&mut units);
    assert_eq!(units, vec![b'A' as u16, 0, b'B' as u16]);
}
