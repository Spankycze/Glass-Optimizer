//! Whether a decision may be published to the rest of the app.

use super::{allows_automation, valid_workload};

/// AiSharedDecisionContextService.IsPublishedSnapshotEligible.
#[no_mangle]
pub extern "C" fn spanky_ai_published_eligible(
    workload: i32,
    confidence: i32,
    real_idle: u8,
    game_active: u8,
    load_percent: f64,
    self_pressure: f64,
) -> i32 {
    if !valid_workload(workload) {
        return -1;
    }
    let eligible = (72..=100).contains(&confidence)
        && real_idle != 0
        && game_active == 0
        && load_percent.is_finite()
        && (0.0..70.0).contains(&load_percent)
        && self_pressure.is_finite()
        && (0.0..1.15).contains(&self_pressure)
        && allows_automation(workload);
    i32::from(eligible)
}
