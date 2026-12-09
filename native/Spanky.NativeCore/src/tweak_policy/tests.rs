use super::codes::*;
use super::compat::*;
use super::evaluate::*;
use super::exports::*;
use super::types::*;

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

fn units(text: &str) -> Vec<u16> {
    text.encode_utf16().collect()
}

#[test]
fn a_scope_name_maps_to_exactly_one_rule() {
    assert_eq!(hardware_scope(&units("GPU")), HardwareScope::AnyGpu);
    assert_eq!(hardware_scope(&units("gpu:any")), HardwareScope::AnyGpu);
    assert_eq!(hardware_scope(&units("gpu:nvidia")), HardwareScope::Nvidia);
    assert_eq!(hardware_scope(&units("NVIDIA")), HardwareScope::Nvidia);
    assert_eq!(hardware_scope(&units("GPU:AMD")), HardwareScope::Amd);
    assert_eq!(hardware_scope(&units("intel")), HardwareScope::Intel);
    assert_eq!(
        hardware_scope(&units("bluetooth")),
        HardwareScope::Flag(HW_FLAG_BLUETOOTH)
    );
    assert_eq!(
        hardware_scope(&units("optical")),
        HardwareScope::Flag(HW_FLAG_OPTICAL)
    );
    assert_eq!(
        hardware_scope(&units("serial")),
        HardwareScope::Flag(HW_FLAG_SERIAL)
    );
    assert_eq!(
        hardware_scope(&units("floppy")),
        HardwareScope::Flag(HW_FLAG_FLOPPY)
    );
    assert_eq!(
        hardware_scope(&units("network")),
        HardwareScope::Flag(HW_FLAG_NETWORK)
    );
    assert_eq!(
        hardware_scope(&units("gpu:unknown")),
        HardwareScope::Unknown
    );
    assert_eq!(hardware_scope(&units("")), HardwareScope::Unknown);
}

#[test]
fn a_scope_answers_supported_mismatch_or_not_found() {
    let amd = units("Advanced Micro Devices, Inc.");
    assert_eq!(
        check_hardware_scope(&units("amd"), &amd, true, 0),
        Some(COMPAT_HW_SUPPORTED)
    );
    assert_eq!(
        check_hardware_scope(&units("gpu:amd"), &units("nvidia"), true, 0),
        Some(COMPAT_HW_GPU_MISMATCH)
    );
    assert_eq!(
        check_hardware_scope(&units("gpu"), &amd, false, 0),
        Some(COMPAT_HW_GPU_MISMATCH)
    );
    // A name no rule claims never blocks, but a gpu: prefix still reports a mismatch.
    assert_eq!(
        check_hardware_scope(&units("scope:other"), &amd, false, 0),
        Some(COMPAT_HW_SUPPORTED)
    );
    // An unknown gpu: name is still "not found", never a mismatch.
    assert_eq!(
        check_hardware_scope(&units("gpu:unknown"), &amd, true, 0),
        Some(COMPAT_HW_SUPPORTED)
    );
    assert_eq!(
        check_hardware_scope(&units("gpu:intel"), &amd, true, 0),
        Some(COMPAT_HW_GPU_MISMATCH)
    );
}

#[test]
fn a_hardware_flag_scope_needs_its_flag_and_non_ascii_scope_is_refused() {
    assert_eq!(
        check_hardware_scope(&units("bluetooth"), &[], false, HW_FLAG_BLUETOOTH),
        Some(COMPAT_HW_SUPPORTED)
    );
    assert_eq!(
        check_hardware_scope(&units("bluetooth"), &[], false, 0),
        Some(COMPAT_HW_SCOPE_NOT_FOUND)
    );
    assert_eq!(
        check_hardware_scope(&units("serial"), &[], false, HW_FLAG_NETWORK),
        Some(COMPAT_HW_SCOPE_NOT_FOUND)
    );
    let non_ascii = vec![0x0105];
    assert_eq!(check_hardware_scope(&non_ascii, &[], false, 0), None);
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

#[test]
fn policy_input_ranges_are_validated_before_any_verdict() {
    let valid = base_policy_input();
    assert!(policy_input_is_valid(&valid));

    let mut bad_state = valid;
    bad_state.execution_state = 6;
    assert!(!policy_input_is_valid(&bad_state));
    assert_eq!(evaluate_policy(bad_state), None);

    let mut bad_risk = valid;
    bad_risk.risk = 3;
    assert_eq!(evaluate_policy(bad_risk), None);

    let mut bad_view = valid;
    bad_view.view_mode = 2;
    assert_eq!(evaluate_policy(bad_view), None);
}

#[test]
fn facts_carry_every_derived_flag_the_verdict_uses() {
    let mut input = base_policy_input();
    input.recommended = 1;
    input.needs_revalidation = 1;
    let facts = PolicyFacts::from_input(&input);
    assert!(facts.supported);
    assert!(facts.safe_recommended);
    assert!(facts.revalidate);
    assert!(facts.can_edit());
    assert_eq!(facts.verdict_code(), VERDICT_NEEDS_REVALIDATION);

    input.view_mode = VIEW_MODE_DIAGNOSTICS;
    let diagnostics = PolicyFacts::from_input(&input);
    assert!(!diagnostics.can_edit());

    // Not loaded means unsupported even before any lazy-check answer.
    input.is_loaded = 0;
    input.lazy_detect = 1;
    let lazy = PolicyFacts::from_input(&input);
    assert!(!lazy.supported);
    assert!(lazy.pending_lazy_check);
    assert_eq!(lazy.verdict_code(), VERDICT_CHECKING);
}
