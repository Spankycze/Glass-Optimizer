//! Pure tweak policy, compatibility, and Windows version matrix evaluation.
//!
//! Mirrors `TweakPolicyService.cs`, `TweakCompatibilityService.cs`, and
//! `TweakVersionMatrixService.cs` with zero OS side effects.

use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::read_bounded_utf16_units;

const MAX_TEXT_UNITS: usize = 4_096;

/// Default upper Windows build validated by Optimizer (`TweakVersionMatrixService.OptimizerTestedThroughBuild`).
pub const OPTIMIZER_TESTED_THROUGH_BUILD: i32 = 26_300;

/// `TweakExecutionState` values matching `Models/TweakDefinition.cs`.
pub const EXEC_UNSUPPORTED: i32 = 0;
#[allow(dead_code)]
pub const EXEC_NOT_APPLIED: i32 = 1;
#[allow(dead_code)]
pub const EXEC_APPLIED: i32 = 2;
pub const EXEC_FAILED: i32 = 3;
pub const EXEC_REQUIRES_RESTART: i32 = 4;
pub const EXEC_REQUIRES_ELEVATION: i32 = 5;

/// `TweakRisk` values matching `Models/TweakRisk.cs`.
pub const RISK_SAFE: i32 = 0;
#[allow(dead_code)]
pub const RISK_OPTIONAL: i32 = 1;
pub const RISK_ADVANCED: i32 = 2;

/// `TweakViewMode` values matching `Services/TweakPolicyService.cs`.
pub const VIEW_MODE_MANUAL: i32 = 0;
pub const VIEW_MODE_DIAGNOSTICS: i32 = 1;

/// Verdict codes returned in [`TweakPolicyEval::verdict_code`].
pub const VERDICT_MANUAL: i32 = 0;
pub const VERDICT_NEEDS_REVALIDATION: i32 = 1;
pub const VERDICT_CHECKING: i32 = 2;
pub const VERDICT_REQUIRES_ELEVATION: i32 = 3;
pub const VERDICT_UNSUPPORTED: i32 = 4;
pub const VERDICT_REQUIRES_RESTART: i32 = 5;
pub const VERDICT_NEEDS_ATTENTION: i32 = 6;
pub const VERDICT_RECOMMENDED: i32 = 7;
pub const VERDICT_ADVANCED: i32 = 8;

/// Static compatibility status codes returned by [`spanky_tweak_compat_check_static`].
pub const COMPAT_STATIC_SUPPORTED: i32 = 0;
pub const COMPAT_STATIC_BUILD_TOO_LOW: i32 = 1;
pub const COMPAT_STATIC_MISSING_PS_MMAGENT: i32 = 2;

/// Hardware scope compatibility status codes returned by [`spanky_tweak_compat_check_hardware_scope`].
pub const COMPAT_HW_SUPPORTED: i32 = 0;
pub const COMPAT_HW_GPU_MISMATCH: i32 = 1;
pub const COMPAT_HW_SCOPE_NOT_FOUND: i32 = 2;

/// Bitmask flags for `hw_flags` passed to [`spanky_tweak_compat_check_hardware_scope`].
pub const HW_FLAG_BLUETOOTH: u32 = 1 << 0;
pub const HW_FLAG_OPTICAL: u32 = 1 << 1;
pub const HW_FLAG_SERIAL: u32 = 1 << 2;
pub const HW_FLAG_FLOPPY: u32 = 1 << 3;
pub const HW_FLAG_NETWORK: u32 = 1 << 4;

/// Version matrix status codes returned in [`TweakVersionMatrixResult::status_code`].
pub const VERSION_UNSUPPORTED: u8 = 0;
pub const VERSION_SUPPORTED_TESTED: u8 = 1;
pub const VERSION_SUPPORTED_NEWER: u8 = 2;

#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct TweakPolicyInput {
    pub execution_state: i32,
    pub risk: i32,
    pub view_mode: i32,
    pub is_loaded: u8,
    pub recommended: u8,
    pub lazy_detect: u8,
    pub needs_revalidation: u8,
    pub has_last_error: u8,
    pub _reserved: [u8; 3],
}

#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct TweakPolicyEval {
    pub verdict_code: i32,
    pub can_edit: u8,
    pub supported: u8,
    pub pending_lazy_check: u8,
    pub revalidate: u8,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct TweakVersionMatrixResult {
    pub supported: u8,
    pub tested: u8,
    pub status_code: u8,
    pub _reserved: u8,
    pub tested_through_build: i32,
}

fn to_ascii_lower(unit: u16) -> u16 {
    if (b'A' as u16..=b'Z' as u16).contains(&unit) {
        unit + 32
    } else {
        unit
    }
}

fn is_ascii_whitespace(unit: u16) -> bool {
    matches!(unit, 0x0009..=0x000D | 0x0020)
}

fn trim_ascii(units: &[u16]) -> &[u16] {
    let start = units
        .iter()
        .position(|&u| !is_ascii_whitespace(u))
        .unwrap_or(units.len());
    let end = units
        .iter()
        .rposition(|&u| !is_ascii_whitespace(u))
        .map_or(start, |pos| pos + 1);
    &units[start..end]
}

fn equals_ascii_ignore_case(units: &[u16], needle: &str) -> bool {
    units.len() == needle.len()
        && units
            .iter()
            .zip(needle.bytes())
            .all(|(&u, b)| to_ascii_lower(u) == u16::from(b))
}

fn starts_with_ascii_ignore_case(units: &[u16], prefix: &str) -> bool {
    units.len() >= prefix.len()
        && units[..prefix.len()]
            .iter()
            .zip(prefix.bytes())
            .all(|(&u, b)| to_ascii_lower(u) == u16::from(b))
}

fn contains_ascii_ignore_case(haystack: &[u16], needle: &str) -> bool {
    let needle_bytes = needle.as_bytes();
    if needle_bytes.is_empty() {
        return true;
    }
    if haystack.len() < needle_bytes.len() {
        return false;
    }
    haystack.windows(needle_bytes.len()).any(|window| {
        window
            .iter()
            .zip(needle_bytes.iter())
            .all(|(&u, &b)| to_ascii_lower(u) == u16::from(b))
    })
}

pub(crate) fn evaluate_policy(input: TweakPolicyInput) -> Option<TweakPolicyEval> {
    if !(EXEC_UNSUPPORTED..=EXEC_REQUIRES_ELEVATION).contains(&input.execution_state)
        || !(RISK_SAFE..=RISK_ADVANCED).contains(&input.risk)
        || !(VIEW_MODE_MANUAL..=VIEW_MODE_DIAGNOSTICS).contains(&input.view_mode)
    {
        return None;
    }

    let is_loaded = input.is_loaded != 0;
    let recommended = input.recommended != 0;
    let lazy_detect = input.lazy_detect != 0;
    let needs_revalidation = input.needs_revalidation != 0;
    let has_last_error = input.has_last_error != 0;

    let supported = is_loaded && input.execution_state != EXEC_UNSUPPORTED;
    let safe_recommended = recommended && input.risk != RISK_ADVANCED;
    let pending_lazy_check = lazy_detect
        && !is_loaded
        && input.execution_state != EXEC_FAILED
        && input.execution_state != EXEC_REQUIRES_ELEVATION;
    let revalidate = supported && needs_revalidation;
    let can_edit = supported && input.view_mode != VIEW_MODE_DIAGNOSTICS;

    let verdict_code = if revalidate {
        VERDICT_NEEDS_REVALIDATION
    } else if pending_lazy_check {
        VERDICT_CHECKING
    } else if input.execution_state == EXEC_REQUIRES_ELEVATION {
        VERDICT_REQUIRES_ELEVATION
    } else if !supported {
        VERDICT_UNSUPPORTED
    } else if input.execution_state == EXEC_REQUIRES_RESTART {
        VERDICT_REQUIRES_RESTART
    } else if has_last_error || input.execution_state == EXEC_FAILED {
        VERDICT_NEEDS_ATTENTION
    } else if safe_recommended {
        VERDICT_RECOMMENDED
    } else if input.risk == RISK_ADVANCED {
        VERDICT_ADVANCED
    } else {
        VERDICT_MANUAL
    };

    Some(TweakPolicyEval {
        verdict_code,
        can_edit: u8::from(can_edit),
        supported: u8::from(supported),
        pending_lazy_check: u8::from(pending_lazy_check),
        revalidate: u8::from(revalidate),
    })
}

pub(crate) fn check_static_compat(
    tweak_id: &[u16],
    min_windows_build: i32,
    current_build: i32,
    ps_mm_agent: bool,
) -> i32 {
    if current_build < min_windows_build {
        return COMPAT_STATIC_BUILD_TOO_LOW;
    }
    if equals_ascii_ignore_case(tweak_id, "mem.compression") && !ps_mm_agent {
        return COMPAT_STATIC_MISSING_PS_MMAGENT;
    }
    COMPAT_STATIC_SUPPORTED
}

pub(crate) fn check_hardware_scope(
    scope_units: &[u16],
    gpu_vendor_units: &[u16],
    has_gpu: bool,
    hw_flags: u32,
) -> Option<i32> {
    if !scope_units.iter().all(|&u| u < 0x0080) {
        return None;
    }
    let scope = trim_ascii(scope_units);
    let is_nvidia = contains_ascii_ignore_case(gpu_vendor_units, "nvidia");
    let is_amd = contains_ascii_ignore_case(gpu_vendor_units, "amd")
        || contains_ascii_ignore_case(gpu_vendor_units, "advanced micro devices");
    let is_intel = contains_ascii_ignore_case(gpu_vendor_units, "intel");

    let ok = if equals_ascii_ignore_case(scope, "gpu") || equals_ascii_ignore_case(scope, "gpu:any")
    {
        has_gpu
    } else if equals_ascii_ignore_case(scope, "nvidia")
        || equals_ascii_ignore_case(scope, "gpu:nvidia")
    {
        is_nvidia
    } else if equals_ascii_ignore_case(scope, "amd") || equals_ascii_ignore_case(scope, "gpu:amd") {
        is_amd
    } else if equals_ascii_ignore_case(scope, "intel")
        || equals_ascii_ignore_case(scope, "gpu:intel")
    {
        is_intel
    } else if equals_ascii_ignore_case(scope, "bluetooth") {
        (hw_flags & HW_FLAG_BLUETOOTH) != 0
    } else if equals_ascii_ignore_case(scope, "optical") {
        (hw_flags & HW_FLAG_OPTICAL) != 0
    } else if equals_ascii_ignore_case(scope, "serial") {
        (hw_flags & HW_FLAG_SERIAL) != 0
    } else if equals_ascii_ignore_case(scope, "floppy") {
        (hw_flags & HW_FLAG_FLOPPY) != 0
    } else if equals_ascii_ignore_case(scope, "network") {
        (hw_flags & HW_FLAG_NETWORK) != 0
    } else {
        true
    };

    if ok {
        return Some(COMPAT_HW_SUPPORTED);
    }

    let is_gpu_scope = starts_with_ascii_ignore_case(scope, "gpu:")
        || equals_ascii_ignore_case(scope, "nvidia")
        || equals_ascii_ignore_case(scope, "amd")
        || equals_ascii_ignore_case(scope, "intel")
        || equals_ascii_ignore_case(scope, "gpu");

    Some(if is_gpu_scope {
        COMPAT_HW_GPU_MISMATCH
    } else {
        COMPAT_HW_SCOPE_NOT_FOUND
    })
}

pub(crate) fn check_version_matrix(
    current_build: i32,
    min_windows_build: i32,
    tested_through_build: i32,
) -> TweakVersionMatrixResult {
    let ceiling = if tested_through_build > 0 {
        tested_through_build
    } else {
        OPTIMIZER_TESTED_THROUGH_BUILD
    };

    if current_build < min_windows_build {
        return TweakVersionMatrixResult {
            supported: 0,
            tested: 0,
            status_code: VERSION_UNSUPPORTED,
            _reserved: 0,
            tested_through_build: ceiling,
        };
    }

    let tested = current_build <= ceiling;
    TweakVersionMatrixResult {
        supported: 1,
        tested: u8::from(tested),
        status_code: if tested {
            VERSION_SUPPORTED_TESTED
        } else {
            VERSION_SUPPORTED_NEWER
        },
        _reserved: 0,
        tested_through_build: ceiling,
    }
}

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

#[cfg(test)]
mod tests {
    use super::*;

    fn wide_nul(s: &str) -> Vec<u16> {
        s.encode_utf16().chain(std::iter::once(0)).collect()
    }

    fn base_policy_input() -> TweakPolicyInput {
        TweakPolicyInput {
            execution_state: EXEC_NOT_APPLIED,
            risk: RISK_SAFE,
            view_mode: VIEW_MODE_MANUAL,
            is_loaded: 1,
            recommended: 0,
            lazy_detect: 0,
            needs_revalidation: 0,
            has_last_error: 0,
            _reserved: [0; 3],
        }
    }

    #[test]
    fn policy_verdict_precedence_matches_managed_rules() {
        // Revalidation takes precedence over everything when supported.
        let mut inp = base_policy_input();
        inp.needs_revalidation = 1;
        inp.recommended = 1;
        let eval = evaluate_policy(inp).expect("valid");
        assert_eq!(eval.verdict_code, VERDICT_NEEDS_REVALIDATION);
        assert_eq!(eval.can_edit, 1);
        assert_eq!(eval.revalidate, 1);

        // Diagnostics view disables editing even when supported.
        inp.view_mode = VIEW_MODE_DIAGNOSTICS;
        let eval_diag = evaluate_policy(inp).expect("valid");
        assert_eq!(eval_diag.can_edit, 0);

        // Pending lazy check when not loaded and not Failed/RequiresElevation.
        let mut lazy = base_policy_input();
        lazy.is_loaded = 0;
        lazy.lazy_detect = 1;
        let eval_lazy = evaluate_policy(lazy).expect("valid");
        assert_eq!(eval_lazy.verdict_code, VERDICT_CHECKING);
        assert_eq!(eval_lazy.pending_lazy_check, 1);
        assert_eq!(eval_lazy.can_edit, 0);

        // RequiresElevation beats Unsupported even when not loaded.
        lazy.execution_state = EXEC_REQUIRES_ELEVATION;
        let eval_elev = evaluate_policy(lazy).expect("valid");
        assert_eq!(eval_elev.verdict_code, VERDICT_REQUIRES_ELEVATION);
        assert_eq!(eval_elev.pending_lazy_check, 0);

        // Recommended + Advanced is NOT safeRecommended -> verdict is Advanced.
        let mut adv_rec = base_policy_input();
        adv_rec.recommended = 1;
        adv_rec.risk = RISK_ADVANCED;
        assert_eq!(
            evaluate_policy(adv_rec).expect("valid").verdict_code,
            VERDICT_ADVANCED
        );

        // Recommended + Safe -> Recommended.
        adv_rec.risk = RISK_SAFE;
        assert_eq!(
            evaluate_policy(adv_rec).expect("valid").verdict_code,
            VERDICT_RECOMMENDED
        );

        // LastError -> Needs attention.
        let mut err = base_policy_input();
        err.has_last_error = 1;
        assert_eq!(
            evaluate_policy(err).expect("valid").verdict_code,
            VERDICT_NEEDS_ATTENTION
        );

        // RequiresRestart -> Requires restart.
        let mut restart = base_policy_input();
        restart.execution_state = EXEC_REQUIRES_RESTART;
        assert_eq!(
            evaluate_policy(restart).expect("valid").verdict_code,
            VERDICT_REQUIRES_RESTART
        );

        // Out-of-range enum rejected.
        let mut bad = base_policy_input();
        bad.risk = 99;
        assert!(evaluate_policy(bad).is_none());
    }

    #[test]
    fn static_compat_checks_build_and_ps_mmagent() {
        let id = wide_nul("MEM.COMPRESSION");
        assert_eq!(
            unsafe { spanky_tweak_compat_check_static(id.as_ptr(), 22000, 19045, 1) },
            COMPAT_STATIC_BUILD_TOO_LOW
        );
        assert_eq!(
            unsafe { spanky_tweak_compat_check_static(id.as_ptr(), 19045, 26100, 0) },
            COMPAT_STATIC_MISSING_PS_MMAGENT
        );
        assert_eq!(
            unsafe { spanky_tweak_compat_check_static(id.as_ptr(), 19045, 26100, 1) },
            COMPAT_STATIC_SUPPORTED
        );
        let other = wide_nul("net.tcp");
        assert_eq!(
            unsafe { spanky_tweak_compat_check_static(other.as_ptr(), 19045, 26100, 0) },
            COMPAT_STATIC_SUPPORTED
        );
        assert_eq!(
            unsafe { spanky_tweak_compat_check_static(std::ptr::null(), 19045, 26100, 1) },
            -1
        );
    }

    #[test]
    fn hardware_scope_matches_gpu_vendors_and_device_flags() {
        let nvidia = wide_nul("NVIDIA Corporation");
        let amd = wide_nul("Advanced Micro Devices, Inc.");
        let intel = wide_nul("Intel Corporation");

        assert_eq!(
            unsafe {
                spanky_tweak_compat_check_hardware_scope(
                    wide_nul("GPU:Nvidia").as_ptr(),
                    nvidia.as_ptr(),
                    1,
                    0,
                )
            },
            COMPAT_HW_SUPPORTED
        );
        assert_eq!(
            unsafe {
                spanky_tweak_compat_check_hardware_scope(
                    wide_nul("gpu:nvidia").as_ptr(),
                    amd.as_ptr(),
                    1,
                    0,
                )
            },
            COMPAT_HW_GPU_MISMATCH
        );
        assert_eq!(
            unsafe {
                spanky_tweak_compat_check_hardware_scope(
                    wide_nul("  AMD  ").as_ptr(),
                    amd.as_ptr(),
                    1,
                    0,
                )
            },
            COMPAT_HW_SUPPORTED
        );
        assert_eq!(
            unsafe {
                spanky_tweak_compat_check_hardware_scope(
                    wide_nul("gpu:intel").as_ptr(),
                    intel.as_ptr(),
                    1,
                    0,
                )
            },
            COMPAT_HW_SUPPORTED
        );
        assert_eq!(
            unsafe {
                spanky_tweak_compat_check_hardware_scope(
                    wide_nul("gpu").as_ptr(),
                    std::ptr::null(),
                    0,
                    0,
                )
            },
            COMPAT_HW_GPU_MISMATCH
        );

        assert_eq!(
            unsafe {
                spanky_tweak_compat_check_hardware_scope(
                    wide_nul("bluetooth").as_ptr(),
                    std::ptr::null(),
                    0,
                    HW_FLAG_BLUETOOTH,
                )
            },
            COMPAT_HW_SUPPORTED
        );
        assert_eq!(
            unsafe {
                spanky_tweak_compat_check_hardware_scope(
                    wide_nul("bluetooth").as_ptr(),
                    std::ptr::null(),
                    0,
                    0,
                )
            },
            COMPAT_HW_SCOPE_NOT_FOUND
        );
        assert_eq!(
            unsafe {
                spanky_tweak_compat_check_hardware_scope(
                    wide_nul("network").as_ptr(),
                    std::ptr::null(),
                    0,
                    HW_FLAG_NETWORK,
                )
            },
            COMPAT_HW_SUPPORTED
        );
        // Unknown or "Any" scope is supported.
        assert_eq!(
            unsafe {
                spanky_tweak_compat_check_hardware_scope(
                    wide_nul("Any").as_ptr(),
                    std::ptr::null(),
                    0,
                    0,
                )
            },
            COMPAT_HW_SUPPORTED
        );
        assert_eq!(
            unsafe {
                spanky_tweak_compat_check_hardware_scope(std::ptr::null(), std::ptr::null(), 0, 0)
            },
            -1
        );
    }

    #[test]
    fn version_matrix_classifies_unsupported_tested_and_newer_builds() {
        let mut out = TweakVersionMatrixResult {
            supported: 0,
            tested: 0,
            status_code: 0,
            _reserved: 0,
            tested_through_build: 0,
        };
        assert_eq!(
            unsafe { spanky_tweak_version_matrix_check(19045, 22000, 26300, &mut out) },
            1
        );
        assert_eq!(out.supported, 0);
        assert_eq!(out.tested, 0);
        assert_eq!(out.status_code, VERSION_UNSUPPORTED);

        assert_eq!(
            unsafe { spanky_tweak_version_matrix_check(26100, 19045, 26300, &mut out) },
            1
        );
        assert_eq!(out.supported, 1);
        assert_eq!(out.tested, 1);
        assert_eq!(out.status_code, VERSION_SUPPORTED_TESTED);

        assert_eq!(
            unsafe { spanky_tweak_version_matrix_check(27500, 19045, 26300, &mut out) },
            1
        );
        assert_eq!(out.supported, 1);
        assert_eq!(out.tested, 0);
        assert_eq!(out.status_code, VERSION_SUPPORTED_NEWER);

        assert_eq!(
            unsafe { spanky_tweak_version_matrix_check(26100, 19045, 26300, std::ptr::null_mut()) },
            -1
        );
    }
}
