//! CPU/feedback cadence, hold, passive-reference, restore-reason, pruning and
//! owner-telemetry rules.

use std::panic::{catch_unwind, AssertUnwindSafe};

use super::super::{
    flag, valid_ticks, ThirdPartyOwnerTelemetryInput, ThirdPartyPassiveReferenceInput,
    DATE_KIND_UTC, FEEDBACK_PRUNE_EVICT_PASS1_30D, FEEDBACK_PRUNE_EVICT_PASS2_7D,
    FEEDBACK_PRUNE_KEEP, RESTORE_REASON_AI_OFF_OR_HOLD_EXPIRED, RESTORE_REASON_APP_IN_USE,
    RESTORE_REASON_EXTERNAL_NATIVE_OVERRIDE, RESTORE_REASON_NO_MEASURABLE_TREND,
    RESTORE_REASON_USER_KEEPS_APP, TICKS_PER_DAY, TICKS_PER_HOUR, TICKS_PER_MINUTE,
};

pub(crate) fn compute_cpu_interval_usage(
    prev_cpu_sec: f64,
    curr_cpu_sec: f64,
    wall_sec: f64,
    logical_processors: i32,
) -> Option<(f64, f64)> {
    if !prev_cpu_sec.is_finite()
        || !curr_cpu_sec.is_finite()
        || prev_cpu_sec < 0.0
        || curr_cpu_sec < prev_cpu_sec
        || !wall_sec.is_finite()
        || wall_sec <= 0.0
        || logical_processors <= 0
    {
        return None;
    }
    let delta = curr_cpu_sec - prev_cpu_sec;
    let pct = (100.0 * delta / (wall_sec * logical_processors as f64)).clamp(0.0, 100.0);
    Some((delta, pct))
}

pub(crate) fn is_ui_feedback_eligible(
    updated_utc_ticks: i64,
    now_utc_ticks: i64,
    is_deferred_startup_verdict: bool,
    has_active_startup_owner_same_app: bool,
) -> Option<bool> {
    if !valid_ticks(updated_utc_ticks) || !valid_ticks(now_utc_ticks) {
        return None;
    }
    if updated_utc_ticks > now_utc_ticks {
        return Some(false);
    }
    let age = (now_utc_ticks as i128) - (updated_utc_ticks as i128);
    Some(
        age <= 14 * TICKS_PER_DAY
            || (is_deferred_startup_verdict && has_active_startup_owner_same_app),
    )
}

pub(crate) fn should_emit_perf_report(
    report_at_utc_ticks: i64,
    now_utc_ticks: i64,
) -> Option<bool> {
    if !valid_ticks(report_at_utc_ticks) || !valid_ticks(now_utc_ticks) {
        return None;
    }
    let elapsed = (now_utc_ticks as i128) - (report_at_utc_ticks as i128);
    Some(elapsed >= 15 * TICKS_PER_MINUTE)
}

pub(crate) fn is_within_active_scan_cooldown(
    configuration_changed: bool,
    journal_healthy: bool,
    enabled: bool,
    owned_count: i32,
    last_scan_utc_ticks: i64,
    now_utc_ticks: i64,
) -> Option<bool> {
    if owned_count < 0 || !valid_ticks(last_scan_utc_ticks) || !valid_ticks(now_utc_ticks) {
        return None;
    }
    if configuration_changed || !journal_healthy || !enabled {
        return Some(false);
    }
    let cooldown = if owned_count > 0 {
        TICKS_PER_MINUTE
    } else {
        3 * TICKS_PER_MINUTE
    };
    let elapsed = (now_utc_ticks as i128) - (last_scan_utc_ticks as i128);
    Some(elapsed < cooldown)
}

pub(crate) fn allow_passive_reference(input: &ThirdPartyPassiveReferenceInput) -> Option<bool> {
    let enabled = flag(input.enabled)?;
    let services_enabled = flag(input.services_enabled)?;
    let trusted = flag(input.trusted_preferences)?;
    let user_keeps = flag(input.user_keeps_app)?;
    let no_gain = flag(input.no_gain_rollback)?;
    let app_active = flag(input.app_active)?;
    let can_optimize = flag(input.can_optimize_now)?;
    let game_active = flag(input.game_active)?;
    let owner_is_service = flag(input.owner_is_service)?;
    let owner_pending = flag(input.owner_pending)?;
    let externally_restored = flag(input.externally_restored)?;
    let prior_positive = flag(input.prior_positive_trend)?;
    let has_base_cpu = flag(input.has_baseline_cpu)?;
    let has_base_ram = flag(input.has_baseline_ram)?;
    if !valid_ticks(input.applied_utc_ticks) || !valid_ticks(input.now_utc_ticks) {
        return None;
    }
    let held_six_hours = input.applied_utc_kind == DATE_KIND_UTC
        && input.applied_utc_ticks <= input.now_utc_ticks
        && ((input.now_utc_ticks as i128) - (input.applied_utc_ticks as i128))
            >= 6 * TICKS_PER_HOUR;
    Some(
        enabled
            && services_enabled
            && trusted
            && !user_keeps
            && !no_gain
            && !app_active
            && can_optimize
            && !game_active
            && owner_is_service
            && !owner_pending
            && held_six_hours
            && !externally_restored
            && prior_positive
            && has_base_cpu
            && has_base_ram
            && input.feedback_samples == 3,
    )
}

pub(crate) fn has_valid_owner_telemetry(input: &ThirdPartyOwnerTelemetryInput) -> Option<bool> {
    let has_base_cpu = flag(input.has_baseline_cpu)?;
    let has_base_ram = flag(input.has_baseline_ram)?;
    let has_min_cpu = flag(input.has_min_cpu)?;
    let has_max_cpu = flag(input.has_max_cpu)?;
    let has_min_ram = flag(input.has_min_ram)?;
    let has_max_ram = flag(input.has_max_ram)?;
    let pending = flag(input.pending)?;
    if !valid_ticks(input.applied_utc_ticks)
        || !valid_ticks(input.last_sample_utc_ticks)
        || !valid_ticks(input.now_utc_ticks)
    {
        return None;
    }
    let valid_cpu = |v: f64| v.is_finite() && (0.0..=100.0).contains(&v);
    let valid_ram = |v: f64| v.is_finite() && v > 0.0;

    let sample_time_ok = input.last_sample_utc_ticks == 0
        || (input.last_sample_kind == DATE_KIND_UTC
            && input.last_sample_utc_ticks >= input.applied_utc_ticks
            && (input.last_sample_utc_ticks as i128)
                <= (input.now_utc_ticks as i128) + 5 * TICKS_PER_MINUTE);

    Some(
        (0..=3).contains(&input.feedback_samples)
            && input.sum_cpu_percent.is_finite()
            && input.sum_cpu_percent >= 0.0
            && input.sum_ram_mib.is_finite()
            && input.sum_ram_mib >= 0.0
            && (!has_base_cpu || valid_cpu(input.baseline_cpu_percent))
            && (!has_base_ram || valid_ram(input.baseline_ram_mib))
            && (!has_min_cpu || valid_cpu(input.min_cpu_percent))
            && (!has_max_cpu || valid_cpu(input.max_cpu_percent))
            && (!has_min_ram || valid_ram(input.min_ram_mib))
            && (!has_max_ram || valid_ram(input.max_ram_mib))
            && sample_time_ok
            && (input.feedback_samples == 0 || !pending),
    )
}

pub(crate) fn feedback_prune_action(
    updated_utc_ticks: i64,
    now_utc_ticks: i64,
    is_owned: bool,
    is_referenced: bool,
) -> Option<i32> {
    if !valid_ticks(updated_utc_ticks) || !valid_ticks(now_utc_ticks) {
        return None;
    }
    if is_owned || is_referenced {
        return Some(FEEDBACK_PRUNE_KEEP);
    }
    let age = (now_utc_ticks as i128) - (updated_utc_ticks as i128);
    if age > 30 * TICKS_PER_DAY {
        Some(FEEDBACK_PRUNE_EVICT_PASS1_30D)
    } else if age > 7 * TICKS_PER_DAY {
        Some(FEEDBACK_PRUNE_EVICT_PASS2_7D)
    } else {
        Some(FEEDBACK_PRUNE_KEEP)
    }
}

/// Computes CPU interval delta seconds and clamped all-cores percentage.
///
/// Returns `1` (valid values written), `0` (invalid/non-finite inputs -> caller uses NaN),
/// or `-1` (null output pointer / panic).
///
/// # Safety
/// `out_delta_sec` and `out_all_cores_pct` must point to writable `f64` storage.
#[no_mangle]
pub unsafe extern "C" fn spanky_third_party_cpu_interval_usage(
    prev_cpu_sec: f64,
    curr_cpu_sec: f64,
    wall_sec: f64,
    logical_processors: i32,
    out_delta_sec: *mut f64,
    out_all_cores_pct: *mut f64,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if out_delta_sec.is_null() || out_all_cores_pct.is_null() {
            return -1;
        }
        match compute_cpu_interval_usage(prev_cpu_sec, curr_cpu_sec, wall_sec, logical_processors) {
            Some((delta, pct)) => {
                *out_delta_sec = delta;
                *out_all_cores_pct = pct;
                1
            }
            None => 0,
        }
    }))
    .unwrap_or(-1)
}

/// Evaluates whether a persisted feedback entry is eligible for UI display.
#[no_mangle]
pub extern "C" fn spanky_third_party_is_ui_feedback_eligible(
    updated_utc_ticks: i64,
    now_utc_ticks: i64,
    is_deferred_startup_verdict: u8,
    has_active_startup_owner_same_app: u8,
) -> i32 {
    catch_unwind(|| {
        let (Some(deferred), Some(active_owner)) = (
            flag(is_deferred_startup_verdict),
            flag(has_active_startup_owner_same_app),
        ) else {
            return -1;
        };
        match is_ui_feedback_eligible(updated_utc_ticks, now_utc_ticks, deferred, active_owner) {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        }
    })
    .unwrap_or(-1)
}

/// Evaluates whether the 15-minute aggregate performance report is due.
#[no_mangle]
pub extern "C" fn spanky_third_party_should_emit_perf_report(
    report_at_utc_ticks: i64,
    now_utc_ticks: i64,
) -> i32 {
    catch_unwind(
        || match should_emit_perf_report(report_at_utc_ticks, now_utc_ticks) {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        },
    )
    .unwrap_or(-1)
}

/// Evaluates whether the continuous idle observation window must be reset immediately.
#[no_mangle]
pub extern "C" fn spanky_third_party_should_reset_idle_observation(
    enabled: u8,
    can_optimize_now: u8,
    allow_inactive_app_observation: u8,
    game_active: u8,
) -> i32 {
    catch_unwind(|| {
        let (Some(en), Some(opt), Some(obs), Some(game)) = (
            flag(enabled),
            flag(can_optimize_now),
            flag(allow_inactive_app_observation),
            flag(game_active),
        ) else {
            return -1;
        };
        i32::from(!en || (!opt && !obs) || game)
    })
    .unwrap_or(-1)
}

/// Evaluates whether the active-tick 1-minute (owned) / 3-minute (unowned) scan cooldown applies.
#[no_mangle]
pub extern "C" fn spanky_third_party_is_within_active_scan_cooldown(
    configuration_changed: u8,
    journal_healthy: u8,
    enabled: u8,
    owned_count: i32,
    last_scan_utc_ticks: i64,
    now_utc_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        let (Some(cfg), Some(healthy), Some(en)) = (
            flag(configuration_changed),
            flag(journal_healthy),
            flag(enabled),
        ) else {
            return -1;
        };
        match is_within_active_scan_cooldown(
            cfg,
            healthy,
            en,
            owned_count,
            last_scan_utc_ticks,
            now_utc_ticks,
        ) {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        }
    })
    .unwrap_or(-1)
}

/// Evaluates whether an owned entry may remain held without restoration this cycle.
#[no_mangle]
pub extern "C" fn spanky_third_party_should_keep_owned_entry(
    within_hold: u8,
    trusted_preferences: u8,
    no_gain_rollback: u8,
    owner_pending: u8,
    app_active: u8,
    user_keeps_app: u8,
    externally_restored: u8,
) -> i32 {
    catch_unwind(|| {
        let (
            Some(hold),
            Some(trusted),
            Some(no_gain),
            Some(pending),
            Some(active),
            Some(keeps),
            Some(ext),
        ) = (
            flag(within_hold),
            flag(trusted_preferences),
            flag(no_gain_rollback),
            flag(owner_pending),
            flag(app_active),
            flag(user_keeps_app),
            flag(externally_restored),
        )
        else {
            return -1;
        };
        i32::from(hold && trusted && !no_gain && !pending && !active && !keeps && !ext)
    })
    .unwrap_or(-1)
}

/// Evaluates whether a natural 6-hour service hold expiry qualifies for passive A2 reference collection.
///
/// # Safety
/// `input` must point to a valid `ThirdPartyPassiveReferenceInput`.
#[no_mangle]
pub unsafe extern "C" fn spanky_third_party_allow_passive_reference(
    input: *const ThirdPartyPassiveReferenceInput,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if input.is_null() {
            return -1;
        }
        match allow_passive_reference(&*input) {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        }
    }))
    .unwrap_or(-1)
}

/// Classifies the primary restore reason code for an AI third-party idle restoration.
#[no_mangle]
pub extern "C" fn spanky_third_party_classify_restore_reason(
    user_keeps_app: u8,
    no_gain_rollback: u8,
    app_active: u8,
    externally_restored: u8,
) -> i32 {
    catch_unwind(|| {
        let (Some(keeps), Some(no_gain), Some(active), Some(ext)) = (
            flag(user_keeps_app),
            flag(no_gain_rollback),
            flag(app_active),
            flag(externally_restored),
        ) else {
            return -1;
        };
        if keeps {
            RESTORE_REASON_USER_KEEPS_APP
        } else if no_gain {
            RESTORE_REASON_NO_MEASURABLE_TREND
        } else if active {
            RESTORE_REASON_APP_IN_USE
        } else if ext {
            RESTORE_REASON_EXTERNAL_NATIVE_OVERRIDE
        } else {
            RESTORE_REASON_AI_OFF_OR_HOLD_EXPIRED
        }
    })
    .unwrap_or(-1)
}

/// Validates persisted owner telemetry bounds, finiteness, and timestamp invariants.
///
/// # Safety
/// `input` must point to a valid `ThirdPartyOwnerTelemetryInput`.
#[no_mangle]
pub unsafe extern "C" fn spanky_third_party_has_valid_owner_telemetry(
    input: *const ThirdPartyOwnerTelemetryInput,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if input.is_null() {
            return -1;
        }
        match has_valid_owner_telemetry(&*input) {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        }
    }))
    .unwrap_or(-1)
}

/// Evaluates the feedback pruning eligibility for a single row (`0=keep`, `1=pass2 >7d`, `2=pass1 >30d`).
#[no_mangle]
pub extern "C" fn spanky_third_party_feedback_prune_action(
    updated_utc_ticks: i64,
    now_utc_ticks: i64,
    is_owned: u8,
    is_referenced: u8,
) -> i32 {
    catch_unwind(|| {
        let (Some(owned), Some(referenced)) = (flag(is_owned), flag(is_referenced)) else {
            return -1;
        };
        feedback_prune_action(updated_utc_ticks, now_utc_ticks, owned, referenced).unwrap_or(-1)
    })
    .unwrap_or(-1)
}
