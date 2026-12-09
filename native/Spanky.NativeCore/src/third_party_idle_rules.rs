//! Pure eligibility, budget, cadence, telemetry-validation, startup-identity,
//! and journal-stamp rules for `AiThirdPartyIdleAutomationService` (`.cs`,
//! `.Part03.cs`, `.Part06.cs`, `.Part11.cs`) — Wave 11c, ABI `0x000D8F00`.
//!
//! Split along its seams: the tick/flag primitives, ABI structs and return codes stay
//! here, next to the text matching, the startup identity, the policy/cadence and the
//! journal rules. Every export and its ABI stays unchanged.

mod rules {
    pub(super) mod identity;
    pub(super) mod journal;
    pub(super) mod policies;
    pub(super) mod text;
}

#[cfg(test)]
mod tests;

const MAX_DATE_TICKS: i64 = 3_155_378_975_999_999_999;
const TICKS_PER_SECOND: i128 = 10_000_000;
const TICKS_PER_MINUTE: i128 = 60 * TICKS_PER_SECOND;
const TICKS_PER_HOUR: i128 = 60 * TICKS_PER_MINUTE;
const TICKS_PER_DAY: i128 = 24 * TICKS_PER_HOUR;

const DATE_KIND_UTC: u8 = 1;
const MAX_TEXT_UNITS: usize = 4_096;

/// `spanky_third_party_classify_restore_reason` return codes.
pub const RESTORE_REASON_AI_OFF_OR_HOLD_EXPIRED: i32 = 0;
pub const RESTORE_REASON_USER_KEEPS_APP: i32 = 1;
pub const RESTORE_REASON_NO_MEASURABLE_TREND: i32 = 2;
pub const RESTORE_REASON_APP_IN_USE: i32 = 3;
pub const RESTORE_REASON_EXTERNAL_NATIVE_OVERRIDE: i32 = 4;

/// `spanky_third_party_feedback_prune_action` return codes.
pub const FEEDBACK_PRUNE_KEEP: i32 = 0;
pub const FEEDBACK_PRUNE_EVICT_PASS2_7D: i32 = 1;
pub const FEEDBACK_PRUNE_EVICT_PASS1_30D: i32 = 2;

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct ThirdPartyPassiveReferenceInput {
    pub enabled: u8,
    pub services_enabled: u8,
    pub trusted_preferences: u8,
    pub user_keeps_app: u8,
    pub no_gain_rollback: u8,
    pub app_active: u8,
    pub can_optimize_now: u8,
    pub game_active: u8,
    pub owner_is_service: u8,
    pub owner_pending: u8,
    pub applied_utc_kind: u8,
    pub externally_restored: u8,
    pub prior_positive_trend: u8,
    pub has_baseline_cpu: u8,
    pub has_baseline_ram: u8,
    pub reserved: u8,
    pub feedback_samples: i32,
    pub reserved2: i32,
    pub applied_utc_ticks: i64,
    pub now_utc_ticks: i64,
}

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct ThirdPartyOwnerTelemetryInput {
    pub feedback_samples: i32,
    pub has_baseline_cpu: u8,
    pub has_baseline_ram: u8,
    pub has_min_cpu: u8,
    pub has_max_cpu: u8,
    pub has_min_ram: u8,
    pub has_max_ram: u8,
    pub last_sample_kind: u8,
    pub pending: u8,
    pub reserved: [u8; 4],
    pub sum_cpu_percent: f64,
    pub sum_ram_mib: f64,
    pub baseline_cpu_percent: f64,
    pub baseline_ram_mib: f64,
    pub min_cpu_percent: f64,
    pub max_cpu_percent: f64,
    pub min_ram_mib: f64,
    pub max_ram_mib: f64,
    pub applied_utc_ticks: i64,
    pub last_sample_utc_ticks: i64,
    pub now_utc_ticks: i64,
}

fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

fn valid_ticks(value: i64) -> bool {
    (0..=MAX_DATE_TICKS).contains(&value)
}
