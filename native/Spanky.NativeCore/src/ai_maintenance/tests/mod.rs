pub(super) use super::blocked::*;
pub(super) use super::cooldown::*;
pub(super) use super::danger::*;
pub(super) use super::evidence::*;
pub(super) use super::feedback::*;
pub(super) use super::measured::*;
pub(super) use super::observation::*;
pub(super) use super::observation_state::*;
pub(super) use super::ordering::*;
pub(super) use super::policy::*;
pub(super) use super::ram::*;
pub(super) use super::workload::*;
pub(super) use super::*;

fn units(text: &str) -> Vec<u16> {
    text.encode_utf16().collect()
}

fn tally_ev<'a>(blocked: &'a [u16], last_action: &'a [u16]) -> Ev<'a> {
    Ev {
        kind: &[],
        id: &[],
        blocked,
        last_action,
        pending: &[],
        benefit_abs: 0.0,
        benefit_percent: 0.0,
        ram: None,
        proof: None,
        cooldown: None,
        feat_use: None,
        feat_obs: None,
        managed: false,
        sleeping: false,
        perf_verified: false,
        usage: 0,
        rollbacks: 0,
        failed: 0,
        verif_samples: 0,
        feat_samples: 0,
    }
}

fn reason_of(result: &AiFeedbackResult) -> FeedbackReason {
    result.reason
}

fn danger_sample(state: &[u16], present: u8, updated: i64, cpu: f64, used: f64, free: f64) -> bool {
    danger_sample_at(state, present, updated, cpu, used, free, updated + 10)
}

fn danger_sample_at(
    state: &[u16],
    present: u8,
    updated: i64,
    cpu: f64,
    used: f64,
    free: f64,
    now: i64,
) -> bool {
    super::danger::dangerous_after_applying(
        present, updated, KIND_UTC, cpu, used, free, state, 0, 0.0, 0, 0.0, 0, 0, 0.0, now,
        KIND_UTC,
    )
}


mod policy_tests;
mod rotation_tests;
mod blocked_tests;
mod danger_tests;
mod feedback_tests;
mod measured_tests;
mod observation_tests;
mod ordering_tests;
mod workload_tests;
