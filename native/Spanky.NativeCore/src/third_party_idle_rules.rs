//! Pure eligibility, budget, cadence, telemetry-validation, startup-identity,
//! and journal-stamp rules for `AiThirdPartyIdleAutomationService` (`.cs`,
//! `.Part03.cs`, `.Part06.cs`, `.Part11.cs`) — Wave 11c, ABI `0x000D8F00`.

use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::read_bounded_utf16_units;

const MAX_DATE_TICKS: i64 = 3_155_378_975_999_999_999;
const TICKS_PER_SECOND: i128 = 10_000_000;
const TICKS_PER_MINUTE: i128 = 60 * TICKS_PER_SECOND;
const TICKS_PER_HOUR: i128 = 60 * TICKS_PER_MINUTE;
const TICKS_PER_DAY: i128 = 24 * TICKS_PER_HOUR;

const DATE_KIND_UTC: u8 = 1;
const MAX_TEXT_UNITS: usize = 4_096;

const REGISTRY_VIEW_DEFAULT: i32 = 0;
const REGISTRY_VIEW_64: i32 = 256;
const REGISTRY_VIEW_32: i32 = 512;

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

fn to_ascii_lower(unit: u16) -> u16 {
    if (b'A' as u16..=b'Z' as u16).contains(&unit) {
        unit + 32
    } else {
        unit
    }
}

fn equals_ascii_ci_bytes(units: &[u16], ascii_lower: &[u8]) -> bool {
    if units.len() != ascii_lower.len() {
        return false;
    }
    units
        .iter()
        .zip(ascii_lower.iter())
        .all(|(&u, &b)| to_ascii_lower(u) == b as u16)
}

fn equals_ordinal_ci(a: &[u16], b: &[u16]) -> Option<bool> {
    if a.len() != b.len() {
        return Some(false);
    }
    if a == b {
        return Some(true);
    }
    if a.iter().all(|&u| u < 0x0080) && b.iter().all(|&u| u < 0x0080) {
        return Some(
            a.iter()
                .zip(b.iter())
                .all(|(&x, &y)| to_ascii_lower(x) == to_ascii_lower(y)),
        );
    }
    None
}

fn view_name_ascii(view: i32) -> Option<&'static [u8]> {
    match view {
        REGISTRY_VIEW_DEFAULT => Some(b"Default"),
        REGISTRY_VIEW_64 => Some(b"Registry64"),
        REGISTRY_VIEW_32 => Some(b"Registry32"),
        _ => None,
    }
}

fn build_expected_startup_id_units(
    view_ascii: &[u8],
    run_path: &[u16],
    disabled_suffix: bool,
    name: &[u16],
) -> Vec<u16> {
    let prefix = b"CurrentUser|";
    let suffix = if disabled_suffix {
        b"\\SpankyhoDisabled" as &[u8]
    } else {
        b"" as &[u8]
    };
    let cap = prefix.len() + view_ascii.len() + 1 + run_path.len() + suffix.len() + 1 + name.len();
    let mut out = Vec::with_capacity(cap);
    for &b in prefix {
        out.push(b as u16);
    }
    for &b in view_ascii {
        out.push(b as u16);
    }
    out.push(b'|' as u16);
    out.extend_from_slice(run_path);
    for &b in suffix {
        out.push(b as u16);
    }
    out.push(b'|' as u16);
    out.extend_from_slice(name);
    out
}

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
    Some(age <= 14 * TICKS_PER_DAY || (is_deferred_startup_verdict && has_active_startup_owner_same_app))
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

pub(crate) fn has_journal_stamp_changed(
    known_exists: bool,
    known_length: i64,
    known_write_utc_ticks: i64,
    current_exists: bool,
    current_length: i64,
    current_write_utc_ticks: i64,
) -> Option<bool> {
    if !valid_ticks(known_write_utc_ticks) || !valid_ticks(current_write_utc_ticks) {
        return None;
    }
    Some(
        known_exists != current_exists
            || (current_exists
                && (known_length != current_length
                    || known_write_utc_ticks != current_write_utc_ticks)),
    )
}

pub(crate) fn is_journal_metadata_probe_due(
    last_probe_utc_ticks: i64,
    last_probe_kind: u8,
    now_utc_ticks: i64,
) -> Option<bool> {
    if !valid_ticks(last_probe_utc_ticks) || !valid_ticks(now_utc_ticks) {
        return None;
    }
    let throttled = last_probe_kind == DATE_KIND_UTC
        && now_utc_ticks >= last_probe_utc_ticks
        && ((now_utc_ticks as i128) - (last_probe_utc_ticks as i128)) < 10 * TICKS_PER_SECOND;
    Some(!throttled)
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
    catch_unwind(|| match should_emit_perf_report(report_at_utc_ticks, now_utc_ticks) {
        Some(true) => 1,
        Some(false) => 0,
        None => -1,
    })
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

/// Checks whether a startup entry occupies the same HKCU Registry slot as an owner.
///
/// # Safety
/// Non-null string pointers must be NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_third_party_is_same_startup_slot(
    source_kind: *const u16,
    is_current_user: u8,
    row_view: i32,
    owner_view: i32,
    row_name: *const u16,
    owner_name: *const u16,
    row_run_path: *const u16,
    owner_run_path: *const u16,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let Some(cur_user) = flag(is_current_user) else {
            return -1;
        };
        if !cur_user || row_view != owner_view {
            return 0;
        }
        let (Some(sk), Some(rn), Some(on), Some(rp), Some(op)) = (
            read_bounded_utf16_units(source_kind, MAX_TEXT_UNITS),
            read_bounded_utf16_units(row_name, MAX_TEXT_UNITS),
            read_bounded_utf16_units(owner_name, MAX_TEXT_UNITS),
            read_bounded_utf16_units(row_run_path, MAX_TEXT_UNITS),
            read_bounded_utf16_units(owner_run_path, MAX_TEXT_UNITS),
        ) else {
            return -1;
        };
        if !equals_ascii_ci_bytes(&sk, b"registry") {
            return 0;
        }
        let (Some(name_eq), Some(path_eq)) =
            (equals_ordinal_ci(&rn, &on), equals_ordinal_ci(&rp, &op))
        else {
            return -1;
        };
        i32::from(name_eq && path_eq)
    }))
    .unwrap_or(-1)
}

/// Validates the pure HKCU Run commit identity invariants for `CanCommitOwnedStartup`.
///
/// # Safety
/// String pointers must be NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_third_party_validate_startup_commit_identity(
    enabled: u8,
    is_current_user: u8,
    view: i32,
    run_path: *const u16,
    name: *const u16,
    entry_id: *const u16,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let (Some(en), Some(cur_user)) = (flag(enabled), flag(is_current_user)) else {
            return -1;
        };
        if !en || !cur_user {
            return 0;
        }
        let Some(view_ascii) = view_name_ascii(view) else {
            return -1;
        };
        let (Some(rp), Some(nm), Some(id)) = (
            read_bounded_utf16_units(run_path, MAX_TEXT_UNITS),
            read_bounded_utf16_units(name, MAX_TEXT_UNITS),
            read_bounded_utf16_units(entry_id, MAX_TEXT_UNITS),
        ) else {
            return -1;
        };
        if !equals_ascii_ci_bytes(&rp, b"software\\microsoft\\windows\\currentversion\\run") {
            return 0;
        }
        let expected = build_expected_startup_id_units(view_ascii, &rp, false, &nm);
        match equals_ordinal_ci(&id, &expected) {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        }
    }))
    .unwrap_or(-1)
}

/// Validates the pure HKCU Run\SpankyhoDisabled restore identity invariants for `CanRestoreOwnedStartup`.
///
/// # Safety
/// String pointers must be NUL-terminated UTF-16.
#[no_mangle]
pub unsafe extern "C" fn spanky_third_party_validate_startup_restore_identity(
    owner_is_startup: u8,
    owner_original_enabled: u8,
    entry_enabled: u8,
    entry_is_current_user: u8,
    entry_view: i32,
    owner_view: i32,
    owner_run_path: *const u16,
    entry_run_path: *const u16,
    owner_name: *const u16,
    entry_name: *const u16,
    owner_command: *const u16,
    entry_command: *const u16,
    owner_id: *const u16,
    entry_id: *const u16,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let (Some(is_startup), Some(orig_en), Some(ent_en), Some(cur_user)) = (
            flag(owner_is_startup),
            flag(owner_original_enabled),
            flag(entry_enabled),
            flag(entry_is_current_user),
        ) else {
            return -1;
        };
        if !is_startup || !orig_en || ent_en || !cur_user || entry_view != owner_view {
            return 0;
        }
        let Some(view_ascii) = view_name_ascii(entry_view) else {
            return -1;
        };
        let (
            Some(orp),
            Some(erp),
            Some(onm),
            Some(enm),
            Some(ocmd),
            Some(ecmd),
            Some(oid),
            Some(eid),
        ) = (
            read_bounded_utf16_units(owner_run_path, MAX_TEXT_UNITS),
            read_bounded_utf16_units(entry_run_path, MAX_TEXT_UNITS),
            read_bounded_utf16_units(owner_name, MAX_TEXT_UNITS),
            read_bounded_utf16_units(entry_name, MAX_TEXT_UNITS),
            read_bounded_utf16_units(owner_command, MAX_TEXT_UNITS),
            read_bounded_utf16_units(entry_command, MAX_TEXT_UNITS),
            read_bounded_utf16_units(owner_id, MAX_TEXT_UNITS),
            read_bounded_utf16_units(entry_id, MAX_TEXT_UNITS),
        )
        else {
            return -1;
        };
        if !equals_ascii_ci_bytes(&orp, b"software\\microsoft\\windows\\currentversion\\run") {
            return 0;
        }
        if ecmd != ocmd {
            return 0;
        }
        let expected_owner_id = build_expected_startup_id_units(view_ascii, &erp, false, &enm);
        let expected_entry_id = build_expected_startup_id_units(view_ascii, &erp, true, &enm);
        let (Some(rp_eq), Some(nm_eq), Some(oid_eq), Some(eid_eq)) = (
            equals_ordinal_ci(&erp, &orp),
            equals_ordinal_ci(&enm, &onm),
            equals_ordinal_ci(&oid, &expected_owner_id),
            equals_ordinal_ci(&eid, &expected_entry_id),
        ) else {
            return -1;
        };
        i32::from(rp_eq && nm_eq && oid_eq && eid_eq)
    }))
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

/// Evaluates `HasJournalStampChanged`.
#[no_mangle]
pub extern "C" fn spanky_third_party_has_journal_stamp_changed(
    known_exists: u8,
    known_length: i64,
    known_write_utc_ticks: i64,
    current_exists: u8,
    current_length: i64,
    current_write_utc_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        let (Some(k_ex), Some(c_ex)) = (flag(known_exists), flag(current_exists)) else {
            return -1;
        };
        match has_journal_stamp_changed(
            k_ex,
            known_length,
            known_write_utc_ticks,
            c_ex,
            current_length,
            current_write_utc_ticks,
        ) {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        }
    })
    .unwrap_or(-1)
}

/// Evaluates `CanReplaceJournalStamp`.
#[no_mangle]
pub extern "C" fn spanky_third_party_can_replace_journal_stamp(
    stamp_known: u8,
    old_exists: u8,
    old_length: i64,
    old_utc_ticks: i64,
    disk_exists: u8,
    disk_length: i64,
    disk_utc_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        let (Some(known), Some(o_ex), Some(d_ex)) =
            (flag(stamp_known), flag(old_exists), flag(disk_exists))
        else {
            return -1;
        };
        if !known {
            return 0;
        }
        match has_journal_stamp_changed(
            o_ex,
            old_length,
            old_utc_ticks,
            d_ex,
            disk_length,
            disk_utc_ticks,
        ) {
            Some(changed) => i32::from(!changed),
            None => -1,
        }
    })
    .unwrap_or(-1)
}

/// Evaluates whether the 10-second journal metadata probe cadence is due.
#[no_mangle]
pub extern "C" fn spanky_third_party_is_journal_metadata_probe_due(
    last_probe_utc_ticks: i64,
    last_probe_kind: u8,
    now_utc_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        match is_journal_metadata_probe_due(last_probe_utc_ticks, last_probe_kind, now_utc_ticks) {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        }
    })
    .unwrap_or(-1)
}

/// Evaluates `MissingJournalRequiresFailClosed`.
#[no_mangle]
pub extern "C" fn spanky_third_party_missing_journal_requires_fail_closed(
    stamp_known: u8,
    previous_file_exists: u8,
    active_owners: i32,
    active_references: i32,
) -> i32 {
    catch_unwind(|| {
        let (Some(known), Some(prev)) = (flag(stamp_known), flag(previous_file_exists)) else {
            return -1;
        };
        if active_owners < 0 || active_references < 0 {
            return -1;
        }
        i32::from((known && prev) || active_owners > 0 || active_references > 0)
    })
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

#[cfg(test)]
mod tests {
    use super::*;

    fn utf16z(s: &str) -> Vec<u16> {
        s.encode_utf16().chain(std::iter::once(0)).collect()
    }

    #[test]
    fn cpu_interval_usage_and_perf_report_cadence() {
        let mut delta = 0.0;
        let mut pct = 0.0;
        unsafe {
            assert_eq!(
                spanky_third_party_cpu_interval_usage(12.0, 14.0, 100.0, 8, &mut delta, &mut pct),
                1
            );
            assert!((delta - 2.0).abs() < 1e-9);
            assert!((pct - 0.25).abs() < 1e-9);
            assert_eq!(
                spanky_third_party_cpu_interval_usage(
                    f64::NAN,
                    14.0,
                    100.0,
                    8,
                    &mut delta,
                    &mut pct
                ),
                0
            );
            assert_eq!(
                spanky_third_party_cpu_interval_usage(14.0, 12.0, 100.0, 8, &mut delta, &mut pct),
                0
            );
            assert_eq!(
                spanky_third_party_cpu_interval_usage(
                    12.0,
                    14.0,
                    100.0,
                    8,
                    std::ptr::null_mut(),
                    &mut pct
                ),
                -1
            );
        }

        let now = 639_000_000_000_000_000i64;
        let min = 600_000_000i64;
        assert_eq!(
            spanky_third_party_should_emit_perf_report(now - 14 * min, now),
            0
        );
        assert_eq!(
            spanky_third_party_should_emit_perf_report(now - 15 * min, now),
            1
        );
    }

    #[test]
    fn ui_feedback_eligibility_and_prune_actions() {
        let now = 639_000_000_000_000_000i64;
        let day = 864_000_000_000i64;
        assert_eq!(
            spanky_third_party_is_ui_feedback_eligible(now - 5 * day, now, 0, 0),
            1
        );
        assert_eq!(
            spanky_third_party_is_ui_feedback_eligible(now + 1, now, 0, 0),
            0
        );
        assert_eq!(
            spanky_third_party_is_ui_feedback_eligible(now - 15 * day, now, 0, 0),
            0
        );
        assert_eq!(
            spanky_third_party_is_ui_feedback_eligible(now - 15 * day, now, 1, 1),
            1
        );

        assert_eq!(
            spanky_third_party_feedback_prune_action(now - 31 * day, now, 0, 0),
            FEEDBACK_PRUNE_EVICT_PASS1_30D
        );
        assert_eq!(
            spanky_third_party_feedback_prune_action(now - 31 * day, now, 1, 0),
            FEEDBACK_PRUNE_KEEP
        );
        assert_eq!(
            spanky_third_party_feedback_prune_action(now - 10 * day, now, 0, 0),
            FEEDBACK_PRUNE_EVICT_PASS2_7D
        );
        assert_eq!(
            spanky_third_party_feedback_prune_action(now - 7 * day, now, 0, 0),
            FEEDBACK_PRUNE_KEEP
        );
    }

    #[test]
    fn tick_cooldown_reset_hold_passive_reference_and_restore_reason() {
        let now = 639_000_000_000_000_000i64;
        let min = 600_000_000i64;
        let hour = 60 * min;

        assert_eq!(spanky_third_party_should_reset_idle_observation(0, 1, 1, 0), 1);
        assert_eq!(spanky_third_party_should_reset_idle_observation(1, 0, 0, 0), 1);
        assert_eq!(spanky_third_party_should_reset_idle_observation(1, 1, 0, 1), 1);
        assert_eq!(spanky_third_party_should_reset_idle_observation(1, 0, 1, 0), 0);

        assert_eq!(
            spanky_third_party_is_within_active_scan_cooldown(0, 1, 1, 1, now - 30 * 10_000_000, now),
            1
        );
        assert_eq!(
            spanky_third_party_is_within_active_scan_cooldown(0, 1, 1, 1, now - min, now),
            0
        );
        assert_eq!(
            spanky_third_party_is_within_active_scan_cooldown(0, 1, 1, 0, now - 2 * min, now),
            1
        );
        assert_eq!(
            spanky_third_party_is_within_active_scan_cooldown(1, 1, 1, 0, now - 2 * min, now),
            0
        );

        assert_eq!(
            spanky_third_party_should_keep_owned_entry(1, 1, 0, 0, 0, 0, 0),
            1
        );
        assert_eq!(
            spanky_third_party_should_keep_owned_entry(1, 1, 0, 1, 0, 0, 0),
            0
        );

        let passive_in = ThirdPartyPassiveReferenceInput {
            enabled: 1,
            services_enabled: 1,
            trusted_preferences: 1,
            user_keeps_app: 0,
            no_gain_rollback: 0,
            app_active: 0,
            can_optimize_now: 1,
            game_active: 0,
            owner_is_service: 1,
            owner_pending: 0,
            applied_utc_kind: DATE_KIND_UTC,
            externally_restored: 0,
            prior_positive_trend: 1,
            has_baseline_cpu: 1,
            has_baseline_ram: 1,
            reserved: 0,
            feedback_samples: 3,
            reserved2: 0,
            applied_utc_ticks: now - 6 * hour,
            now_utc_ticks: now,
        };
        unsafe {
            assert_eq!(spanky_third_party_allow_passive_reference(&passive_in), 1);
            let too_soon = ThirdPartyPassiveReferenceInput {
                applied_utc_ticks: now - 5 * hour,
                ..passive_in
            };
            assert_eq!(spanky_third_party_allow_passive_reference(&too_soon), 0);
        }

        assert_eq!(
            spanky_third_party_classify_restore_reason(1, 1, 1, 1),
            RESTORE_REASON_USER_KEEPS_APP
        );
        assert_eq!(
            spanky_third_party_classify_restore_reason(0, 1, 1, 1),
            RESTORE_REASON_NO_MEASURABLE_TREND
        );
        assert_eq!(
            spanky_third_party_classify_restore_reason(0, 0, 1, 1),
            RESTORE_REASON_APP_IN_USE
        );
        assert_eq!(
            spanky_third_party_classify_restore_reason(0, 0, 0, 1),
            RESTORE_REASON_EXTERNAL_NATIVE_OVERRIDE
        );
        assert_eq!(
            spanky_third_party_classify_restore_reason(0, 0, 0, 0),
            RESTORE_REASON_AI_OFF_OR_HOLD_EXPIRED
        );
    }

    #[test]
    fn startup_slot_commit_and_restore_identity_rules() {
        let reg = utf16z("Registry");
        let run = utf16z(r"Software\Microsoft\Windows\CurrentVersion\Run");
        let run_lower = utf16z(r"software\microsoft\windows\currentversion\run");
        let name = utf16z("Spotify");
        let cmd = utf16z(r"C:\Apps\Spotify.exe");
        let owner_id = utf16z(r"CurrentUser|Registry64|Software\Microsoft\Windows\CurrentVersion\Run|Spotify");
        let disabled_id = utf16z(
            r"CurrentUser|Registry64|Software\Microsoft\Windows\CurrentVersion\Run\SpankyhoDisabled|Spotify",
        );

        unsafe {
            assert_eq!(
                spanky_third_party_is_same_startup_slot(
                    reg.as_ptr(),
                    1,
                    REGISTRY_VIEW_64,
                    REGISTRY_VIEW_64,
                    name.as_ptr(),
                    name.as_ptr(),
                    run.as_ptr(),
                    run_lower.as_ptr(),
                ),
                1
            );
            assert_eq!(
                spanky_third_party_validate_startup_commit_identity(
                    1,
                    1,
                    REGISTRY_VIEW_64,
                    run.as_ptr(),
                    name.as_ptr(),
                    owner_id.as_ptr(),
                ),
                1
            );
            assert_eq!(
                spanky_third_party_validate_startup_commit_identity(
                    0,
                    1,
                    REGISTRY_VIEW_64,
                    run.as_ptr(),
                    name.as_ptr(),
                    owner_id.as_ptr(),
                ),
                0
            );
            assert_eq!(
                spanky_third_party_validate_startup_restore_identity(
                    1,
                    1,
                    0,
                    1,
                    REGISTRY_VIEW_64,
                    REGISTRY_VIEW_64,
                    run.as_ptr(),
                    run_lower.as_ptr(),
                    name.as_ptr(),
                    name.as_ptr(),
                    cmd.as_ptr(),
                    cmd.as_ptr(),
                    owner_id.as_ptr(),
                    disabled_id.as_ptr(),
                ),
                1
            );
            assert_eq!(
                spanky_third_party_validate_startup_restore_identity(
                    1,
                    1,
                    0,
                    1,
                    REGISTRY_VIEW_64,
                    REGISTRY_VIEW_64,
                    run.as_ptr(),
                    run_lower.as_ptr(),
                    name.as_ptr(),
                    name.as_ptr(),
                    cmd.as_ptr(),
                    cmd.as_ptr(),
                    owner_id.as_ptr(),
                    owner_id.as_ptr(),
                ),
                0
            );
        }
    }

    #[test]
    fn owner_telemetry_and_journal_stamp_rules() {
        let now = 639_000_000_000_000_000i64;
        let sec = 10_000_000i64;
        let telem = ThirdPartyOwnerTelemetryInput {
            feedback_samples: 2,
            has_baseline_cpu: 1,
            has_baseline_ram: 1,
            has_min_cpu: 1,
            has_max_cpu: 1,
            has_min_ram: 1,
            has_max_ram: 1,
            last_sample_kind: DATE_KIND_UTC,
            pending: 0,
            reserved: [0; 4],
            sum_cpu_percent: 25.0,
            sum_ram_mib: 8192.0,
            baseline_cpu_percent: 12.5,
            baseline_ram_mib: 4096.0,
            min_cpu_percent: 10.0,
            max_cpu_percent: 15.0,
            min_ram_mib: 4000.0,
            max_ram_mib: 4200.0,
            applied_utc_ticks: now - 120 * sec,
            last_sample_utc_ticks: now - 30 * sec,
            now_utc_ticks: now,
        };
        unsafe {
            assert_eq!(spanky_third_party_has_valid_owner_telemetry(&telem), 1);
            let bad_pending = ThirdPartyOwnerTelemetryInput { pending: 1, ..telem };
            assert_eq!(spanky_third_party_has_valid_owner_telemetry(&bad_pending), 0);
            let bad_ram = ThirdPartyOwnerTelemetryInput {
                baseline_ram_mib: 0.0,
                ..telem
            };
            assert_eq!(spanky_third_party_has_valid_owner_telemetry(&bad_ram), 0);
        }

        assert_eq!(
            spanky_third_party_has_journal_stamp_changed(1, 100, now, 1, 100, now),
            0
        );
        assert_eq!(
            spanky_third_party_has_journal_stamp_changed(1, 100, now, 1, 101, now),
            1
        );
        assert_eq!(
            spanky_third_party_can_replace_journal_stamp(1, 1, 100, now, 1, 100, now),
            1
        );
        assert_eq!(
            spanky_third_party_can_replace_journal_stamp(0, 1, 100, now, 1, 100, now),
            0
        );
        assert_eq!(
            spanky_third_party_is_journal_metadata_probe_due(now - 5 * sec, DATE_KIND_UTC, now),
            0
        );
        assert_eq!(
            spanky_third_party_is_journal_metadata_probe_due(now - 10 * sec, DATE_KIND_UTC, now),
            1
        );
        assert_eq!(
            spanky_third_party_missing_journal_requires_fail_closed(1, 1, 0, 0),
            1
        );
        assert_eq!(
            spanky_third_party_missing_journal_requires_fail_closed(1, 0, 0, 0),
            0
        );
        assert_eq!(
            spanky_third_party_missing_journal_requires_fail_closed(0, 0, 1, 0),
            1
        );
    }
}
