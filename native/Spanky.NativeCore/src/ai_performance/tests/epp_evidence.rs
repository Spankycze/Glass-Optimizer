use super::super::epp_evidence::{epp_text, spanky_ai_epp_evidence};
use super::units;

fn evidence(query: u32, value: &[u16]) -> i32 {
    unsafe { spanky_ai_epp_evidence(query, value.as_ptr(), value.len() as i32) }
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
