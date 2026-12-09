//! `spanky_tweak_*` entry points exported to the managed side.

use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::read_bounded_utf16_units;

use super::codes::*;
use super::compat::*;
use super::evaluate::*;
use super::types::*;
use super::version::*;

/// Evaluates `TweakPolicyService.Evaluate` state/verdict flags.
///
/// Returns `1` on success, `-1` on invalid input or panic.
///
/// # Safety
/// `input` must point to a valid [`TweakPolicyInput`], and `out_eval` must be a valid
/// writable pointer to [`TweakPolicyEval`].
#[no_mangle]
pub unsafe extern "C" fn spanky_tweak_policy_evaluate(
    input: *const TweakPolicyInput,
    out_eval: *mut TweakPolicyEval,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if input.is_null() || out_eval.is_null() {
            return -1;
        }
        let Some(eval) = evaluate_policy(*input) else {
            return -1;
        };
        *out_eval = eval;
        1
    }))
    .unwrap_or(-1)
}

/// Evaluates `TweakCompatibilityService.CheckStatic`.
///
/// Returns:
/// - `0`: supported
/// - `1`: build below `min_windows_build`
/// - `2`: `mem.compression` requires `PS_MMAgent`
/// - `-1`: invalid pointer/input or panic
///
/// # Safety
/// `tweak_id` must point to a NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_tweak_compat_check_static(
    tweak_id: *const u16,
    min_windows_build: i32,
    current_build: i32,
    ps_mm_agent: u8,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let Some(id_units) = read_bounded_utf16_units(tweak_id, MAX_TEXT_UNITS) else {
            return -1;
        };
        check_static_compat(
            &id_units,
            min_windows_build,
            current_build,
            ps_mm_agent != 0,
        )
    }))
    .unwrap_or(-1)
}

/// Evaluates `TweakCompatibilityService.CheckHardwareScope`.
///
/// Returns:
/// - `0`: supported
/// - `1`: unsupported GPU scope
/// - `2`: unsupported non-GPU hardware scope
/// - `-1`: invalid pointer, non-ASCII scope requiring managed fallback, or panic
///
/// # Safety
/// `scope` must point to a NUL-terminated UTF-16 string.
/// `gpu_vendor`, when non-null, must point to a NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_tweak_compat_check_hardware_scope(
    scope: *const u16,
    gpu_vendor: *const u16,
    has_gpu: u8,
    hw_flags: u32,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let Some(scope_units) = read_bounded_utf16_units(scope, MAX_TEXT_UNITS) else {
            return -1;
        };
        let vendor_units = if gpu_vendor.is_null() {
            Vec::new()
        } else {
            let Some(v) = read_bounded_utf16_units(gpu_vendor, MAX_TEXT_UNITS) else {
                return -1;
            };
            v
        };
        check_hardware_scope(&scope_units, &vendor_units, has_gpu != 0, hw_flags).unwrap_or(-1)
    }))
    .unwrap_or(-1)
}

/// Evaluates `TweakVersionMatrixService.Check`.
///
/// Returns `1` on success, `-1` on null pointer or panic.
///
/// # Safety
/// `out_result` must be a valid writable pointer to [`TweakVersionMatrixResult`].
#[no_mangle]
pub unsafe extern "C" fn spanky_tweak_version_matrix_check(
    current_build: i32,
    min_windows_build: i32,
    tested_through_build: i32,
    out_result: *mut TweakVersionMatrixResult,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if out_result.is_null() {
            return -1;
        }
        *out_result = check_version_matrix(current_build, min_windows_build, tested_through_build);
        1
    }))
    .unwrap_or(-1)
}
