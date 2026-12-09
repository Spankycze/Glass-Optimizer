use super::super::epp::{
    spanky_ai_epp_approval, spanky_ai_epp_early_abort, spanky_ai_epp_identity, spanky_ai_epp_time,
};
use super::super::{EppApproval, TICKS_PER_SECOND};
use super::units;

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
