use super::evidence::{is_service, is_task, read_ev, text, AiItemEvidence, Ev};

use super::policy::has_recent_proven_benefit;

use super::*;

use crate::net_semantics::{add_seconds_ticks, eq_units_str, ordinal_eq_units};


struct QuietAppendOutputs {
    action: *mut i32,
    present: *mut u8,
    ticks: *mut i64,
    kind: *mut u8,
}

struct QuietAppendRequest {
    prev_present: u8,
    prev_ticks: i64,
    prev_kind: u8,
    ticks: *const i64,
    kinds: *const u8,
    loads: *const f64,
    count: u32,
    comparable: u8,
    now_ticks: i64,
    now_kind: u8,
    new_load: f64,
}

mod part1;
mod part2;

#[allow(unused_imports)]
pub(super) use part1::{candidate_observation_seconds, observation_seconds};
#[allow(unused_imports)]
pub use part1::{
    spanky_ai_candidate_observation_seconds, spanky_ai_candidate_observation_start,
    spanky_ai_discovery_interval_ticks, spanky_ai_observation_seconds, spanky_ai_window_status,
};
#[allow(unused_imports)]
#[cfg(test)]
pub(super) use part1::{candidate_observation_start_ticks};
#[allow(unused_imports)]
pub use part2::{spanky_ai_next_quiet_epoch_start, spanky_ai_quiet_sample_and_next_epoch};
