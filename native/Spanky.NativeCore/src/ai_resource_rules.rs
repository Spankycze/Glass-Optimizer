//! Pure policy, admission, cadence, BOM, and health-aggregation rules for
//! `AiSystemResourceManagerService.cs`, `AiSystemResourceManagerService.Tick.cs`,
//! and `AiSystemResourceManagerService.Blocked.cs` (Wave 10, ABI `0x000D8E00`).

use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::read_bounded_utf16_units;

const MAX_DATE_TICKS: i64 = 3_155_378_975_999_999_999;
const MAX_TEXT_UNITS: usize = 32_767;
const BACKSLASH_UNIT: u16 = 0x5C;

/// `spanky_ai_resource_classify_bom` return codes.
pub const BOM_UTF8_NONE: i32 = 0;
pub const BOM_UTF8: i32 = 1;
pub const BOM_UTF16_LE: i32 = 2;
pub const BOM_UTF16_BE: i32 = 3;
pub const BOM_UTF32_LE: i32 = 4;
pub const BOM_UTF32_BE: i32 = 5;

/// `spanky_ai_resource_classify_action_kind` scope codes.
pub const ACTION_SCOPE_SEARCH: i32 = 0;
pub const ACTION_SCOPE_SERVICE_OPT_OUT: i32 = 1;
pub const ACTION_SCOPE_PNP_DEVICE: i32 = 2;
pub const ACTION_SCOPE_MAINTENANCE_TASK: i32 = 3;
pub const ACTION_SCOPE_OPTIONAL_TASK: i32 = 4;

/// `spanky_ai_resource_classify_action_kind` result codes.
pub const ACTION_KIND_AUTOMATIC_OPT_OUT: i32 = 0;
pub const ACTION_KIND_AI_RESTORE: i32 = 1;
pub const ACTION_KIND_EXTERNAL_OVERRIDE: i32 = 2;
pub const ACTION_KIND_OWNERSHIP_RECOVERED: i32 = 3;

/// `spanky_ai_resource_evaluate_tick_gates` result bitflags.
pub const TICK_GATE_INVENTORY_PRESSURE: i32 = 1 << 0;
pub const TICK_GATE_ALLOW_STORAGE_GUARDIAN: i32 = 1 << 1;
pub const TICK_GATE_MAY_OBSERVE_DORMANT_APP: i32 = 1 << 2;
pub const TICK_GATE_ALLOW_INACTIVE_APP_STARTUP: i32 = 1 << 3;
pub const TICK_GATE_CAN_OPTIMIZE_THIRD_PARTY_NOW: i32 = 1 << 4;
pub const TICK_GATE_BLOCKED_BY_FOREIGN_EXPERIMENT: i32 = 1 << 5;

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct AiResourceTickGateInput {
    pub config_enabled: u8,
    pub self_optimization_enabled: u8,
    pub recover_interrupted_trials: u8,
    pub game_active: u8,
    pub experiment_active: u8,
    pub experiment_owned_by_maintenance: u8,
    pub has_smoothness: u8,
    pub smoothness_is_normal: u8,
    pub smoothness_game_active: u8,
    pub smoothness_is_fresh_90s: u8,
    pub comparable_quiet_sample: u8,
    pub real_idle: u8,
    pub may_start_optional_work: u8,
    pub reserved: [u8; 3],
    pub load_percent: f64,
    pub smoothness_cpu_load_percent: f64,
    pub smoothness_free_ram_gib: f64,
}

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct AiResourceHealthCountInput {
    pub managed: i32,
    pub sleeping: i32,
    pub blocked: i32,
    pub service_managed: i32,
    pub task_managed: i32,
    pub driver_managed: i32,
    pub optional_task_managed_count: i32,
    pub search_managed: u8,
    pub bluetooth_managed: u8,
    pub location_managed: u8,
    pub unused_pnp_managed: u8,
    pub search_maintenance_task_managed: u8,
    pub reserved: [u8; 3],
}

#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct AiResourceHealthCountOutput {
    pub managed: i32,
    pub sleeping: i32,
    pub blocked: i32,
    pub service_managed: i32,
    pub task_managed: i32,
    pub driver_managed: i32,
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

fn contains_ascii_ci(haystack: &[u16], needle_ascii_lower: &[u8]) -> bool {
    if needle_ascii_lower.is_empty() {
        return true;
    }
    if haystack.len() < needle_ascii_lower.len() {
        return false;
    }
    haystack.windows(needle_ascii_lower.len()).any(|window| {
        window
            .iter()
            .zip(needle_ascii_lower.iter())
            .all(|(&h, &n)| to_ascii_lower(h) == n as u16)
    })
}

fn starts_with_ascii_exact(haystack: &[u16], prefix_ascii: &[u8]) -> bool {
    if haystack.len() < prefix_ascii.len() {
        return false;
    }
    haystack[..prefix_ascii.len()]
        .iter()
        .zip(prefix_ascii.iter())
        .all(|(&h, &p)| h == p as u16)
}

pub(crate) fn classify_bom_slice(bytes: &[u8]) -> i32 {
    if bytes.len() >= 4
        && bytes[0] == 0xFF
        && bytes[1] == 0xFE
        && bytes[2] == 0x00
        && bytes[3] == 0x00
    {
        return BOM_UTF32_LE;
    }
    if bytes.len() >= 4
        && bytes[0] == 0x00
        && bytes[1] == 0x00
        && bytes[2] == 0xFE
        && bytes[3] == 0xFF
    {
        return BOM_UTF32_BE;
    }
    if bytes.len() >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE {
        return BOM_UTF16_LE;
    }
    if bytes.len() >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF {
        return BOM_UTF16_BE;
    }
    if bytes.len() >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF {
        return BOM_UTF8;
    }
    BOM_UTF8_NONE
}

pub(crate) fn classify_action_kind_units(scope: i32, units: &[u16]) -> Option<i32> {
    match scope {
        ACTION_SCOPE_SEARCH => Some(if contains_ascii_ci(units, b"restored") {
            ACTION_KIND_AI_RESTORE
        } else {
            ACTION_KIND_AUTOMATIC_OPT_OUT
        }),
        ACTION_SCOPE_SERVICE_OPT_OUT => Some(if contains_ascii_ci(units, b"restored") {
            ACTION_KIND_AI_RESTORE
        } else if contains_ascii_ci(units, b"external") {
            ACTION_KIND_EXTERNAL_OVERRIDE
        } else {
            ACTION_KIND_AUTOMATIC_OPT_OUT
        }),
        ACTION_SCOPE_PNP_DEVICE => Some(if contains_ascii_ci(units, b"enabled") {
            ACTION_KIND_AI_RESTORE
        } else if contains_ascii_ci(units, b"manually") {
            ACTION_KIND_EXTERNAL_OVERRIDE
        } else if contains_ascii_ci(units, b"recovered") {
            ACTION_KIND_OWNERSHIP_RECOVERED
        } else {
            ACTION_KIND_AUTOMATIC_OPT_OUT
        }),
        ACTION_SCOPE_MAINTENANCE_TASK => Some(if contains_ascii_ci(units, b"restored") {
            ACTION_KIND_AI_RESTORE
        } else if contains_ascii_ci(units, b"recovered") {
            ACTION_KIND_OWNERSHIP_RECOVERED
        } else if contains_ascii_ci(units, b"manually") {
            ACTION_KIND_EXTERNAL_OVERRIDE
        } else {
            ACTION_KIND_AUTOMATIC_OPT_OUT
        }),
        ACTION_SCOPE_OPTIONAL_TASK => Some(
            if starts_with_ascii_exact(units, b"Scheduled tasks restored:") {
                ACTION_KIND_AI_RESTORE
            } else if starts_with_ascii_exact(units, b"Scheduled task state recovered:") {
                ACTION_KIND_OWNERSHIP_RECOVERED
            } else {
                ACTION_KIND_AUTOMATIC_OPT_OUT
            },
        ),
        _ => None,
    }
}

pub(crate) fn evaluate_tick_gates(input: &AiResourceTickGateInput) -> Option<i32> {
    let config_enabled = flag(input.config_enabled)?;
    let self_opt = flag(input.self_optimization_enabled)?;
    let recover = flag(input.recover_interrupted_trials)?;
    let game_active = flag(input.game_active)?;
    let experiment_active = flag(input.experiment_active)?;
    let owned_by_maintenance = flag(input.experiment_owned_by_maintenance)?;
    let has_smoothness = flag(input.has_smoothness)?;
    let smoothness_is_normal = flag(input.smoothness_is_normal)?;
    let smoothness_game_active = flag(input.smoothness_game_active)?;
    let smoothness_is_fresh_90s = flag(input.smoothness_is_fresh_90s)?;
    let comparable_quiet_sample = flag(input.comparable_quiet_sample)?;
    let real_idle = flag(input.real_idle)?;
    let may_start_optional_work = flag(input.may_start_optional_work)?;

    let inventory_pressure =
        game_active || (has_smoothness && !smoothness_is_normal) || experiment_active;

    let allow_storage_guardian =
        may_start_optional_work && comparable_quiet_sample && input.load_percent <= 20.0;

    let may_observe_dormant = config_enabled
        && self_opt
        && !recover
        && !game_active
        && !experiment_active
        && has_smoothness
        && smoothness_is_normal
        && !smoothness_game_active
        && input.smoothness_cpu_load_percent >= 0.0
        && input.smoothness_cpu_load_percent <= 65.0
        && input.smoothness_free_ram_gib >= 1.5
        && smoothness_is_fresh_90s;

    let allow_inactive_app_startup =
        may_observe_dormant && input.smoothness_cpu_load_percent <= 25.0;

    let can_optimize_third_party_now = comparable_quiet_sample
        && real_idle
        && input.load_percent <= 25.0
        && !game_active
        && !recover
        && !experiment_active;

    let blocked_by_foreign_experiment =
        config_enabled && experiment_active && !owned_by_maintenance;

    let mut mask = 0i32;
    if inventory_pressure {
        mask |= TICK_GATE_INVENTORY_PRESSURE;
    }
    if allow_storage_guardian {
        mask |= TICK_GATE_ALLOW_STORAGE_GUARDIAN;
    }
    if may_observe_dormant {
        mask |= TICK_GATE_MAY_OBSERVE_DORMANT_APP;
    }
    if allow_inactive_app_startup {
        mask |= TICK_GATE_ALLOW_INACTIVE_APP_STARTUP;
    }
    if can_optimize_third_party_now {
        mask |= TICK_GATE_CAN_OPTIMIZE_THIRD_PARTY_NOW;
    }
    if blocked_by_foreign_experiment {
        mask |= TICK_GATE_BLOCKED_BY_FOREIGN_EXPERIMENT;
    }
    Some(mask)
}

pub(crate) fn adjust_forecast_cadence(
    maintenance_interval_seconds: i32,
    learned_hours: i32,
    expects_activity_soon: bool,
) -> Option<i32> {
    if maintenance_interval_seconds < 0 {
        return None;
    }
    if learned_hours >= 24 && expects_activity_soon {
        let stretched = maintenance_interval_seconds.saturating_mul(2).min(240);
        Some(maintenance_interval_seconds.max(stretched))
    } else {
        Some(maintenance_interval_seconds)
    }
}

pub(crate) fn is_cached_probe_fresh(
    expires_utc_ticks: i64,
    now_utc_ticks: i64,
    max_lifetime_ticks: i64,
) -> Option<bool> {
    if !valid_ticks(expires_utc_ticks) || !valid_ticks(now_utc_ticks) {
        return None;
    }
    if max_lifetime_ticks <= 0 {
        return Some(false);
    }
    let remaining = (expires_utc_ticks as i128) - (now_utc_ticks as i128);
    Some(remaining > 0 && remaining <= max_lifetime_ticks as i128)
}

pub(crate) fn should_run_deep_scan(
    last_scan_utc_ticks: i64,
    now_utc_ticks: i64,
    interval_ticks: i64,
) -> Option<bool> {
    if !valid_ticks(last_scan_utc_ticks) || !valid_ticks(now_utc_ticks) {
        return None;
    }
    let within_recent = last_scan_utc_ticks != 0
        && interval_ticks > 0
        && now_utc_ticks >= last_scan_utc_ticks
        && ((now_utc_ticks as i128) - (last_scan_utc_ticks as i128)) < (interval_ticks as i128);
    Some(!within_recent)
}

pub(crate) fn adaptive_scan_interval_ticks(base_interval_ticks: i64, last_scan_ms: f64) -> Option<i64> {
    let multiplier: i128 = if last_scan_ms >= 100.0 {
        3
    } else if last_scan_ms >= 50.0 {
        2
    } else {
        1
    };
    let scaled = (base_interval_ticks as i128).checked_mul(multiplier)?;
    i64::try_from(scaled).ok()
}

pub(crate) fn should_skip_health_write(
    has_previous: bool,
    fingerprint_equal: bool,
    last_write_utc_ticks: i64,
    now_utc_ticks: i64,
    min_interval_ticks: i64,
) -> Option<bool> {
    if !valid_ticks(last_write_utc_ticks) || !valid_ticks(now_utc_ticks) {
        return None;
    }
    if !has_previous || !fingerprint_equal || last_write_utc_ticks == 0 {
        return Some(false);
    }
    let elapsed = (now_utc_ticks as i128) - (last_write_utc_ticks as i128);
    Some(elapsed < (min_interval_ticks as i128))
}

pub(crate) fn aggregate_health_counts(
    input: &AiResourceHealthCountInput,
) -> Option<AiResourceHealthCountOutput> {
    if input.managed < 0
        || input.sleeping < 0
        || input.blocked < 0
        || input.service_managed < 0
        || input.task_managed < 0
        || input.driver_managed < 0
        || input.optional_task_managed_count < 0
    {
        return None;
    }
    let search = i32::from(flag(input.search_managed)?);
    let bluetooth = i32::from(flag(input.bluetooth_managed)?);
    let location = i32::from(flag(input.location_managed)?);
    let unused_pnp = i32::from(flag(input.unused_pnp_managed)?);
    let search_maint_task = i32::from(flag(input.search_maintenance_task_managed)?);

    let extra_services = search + bluetooth + location;
    let extra_tasks = input.optional_task_managed_count.checked_add(search_maint_task)?;
    let extra_total = extra_services
        .checked_add(unused_pnp)?
        .checked_add(extra_tasks)?;

    Some(AiResourceHealthCountOutput {
        managed: input.managed.checked_add(extra_total)?,
        sleeping: input.sleeping.checked_add(extra_total)?,
        blocked: input.blocked,
        service_managed: input.service_managed.checked_add(extra_services)?,
        task_managed: input.task_managed.checked_add(extra_tasks)?,
        driver_managed: input.driver_managed.checked_add(unused_pnp)?,
    })
}

pub(crate) fn short_task_start_index(units: &[u16]) -> i32 {
    if let Some(pos) = units.iter().rposition(|&u| u == BACKSLASH_UNIT) {
        if pos + 1 < units.len() {
            return i32::try_from(pos + 1).unwrap_or(0);
        }
    }
    0
}

/// Classifies the Unicode/UTF-8 BOM prefix of an action-history byte buffer.
///
/// # Safety
/// When `len > 0`, `bytes` must point to at least `len` readable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_resource_classify_bom(bytes: *const u8, len: usize) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if len == 0 {
            return BOM_UTF8_NONE;
        }
        if bytes.is_null() {
            return -1;
        }
        let prefix_len = len.min(4);
        let slice = std::slice::from_raw_parts(bytes, prefix_len);
        classify_bom_slice(slice)
    }))
    .unwrap_or(-1)
}

/// Classifies an opt-out action description into its action-history kind code.
///
/// # Safety
/// `text` must point to a NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_resource_classify_action_kind(
    scope: i32,
    text: *const u16,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let Some(units) = read_bounded_utf16_units(text, MAX_TEXT_UNITS) else {
            return -1;
        };
        classify_action_kind_units(scope, &units).unwrap_or(-1)
    }))
    .unwrap_or(-1)
}

/// Evaluates pure tick-level pressure, storage-guardian, dormant-app, and foreign-experiment gates.
///
/// # Safety
/// `input` must point to a valid `AiResourceTickGateInput`.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_resource_evaluate_tick_gates(
    input: *const AiResourceTickGateInput,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if input.is_null() {
            return -1;
        }
        evaluate_tick_gates(&*input).unwrap_or(-1)
    }))
    .unwrap_or(-1)
}

/// Applies the learned busy-hour forecast stretch to the maintenance interval.
#[no_mangle]
pub extern "C" fn spanky_ai_resource_adjust_forecast_cadence(
    maintenance_interval_seconds: i32,
    learned_hours: i32,
    expects_activity_soon: u8,
) -> i32 {
    catch_unwind(|| {
        let Some(expects) = flag(expects_activity_soon) else {
            return -1;
        };
        adjust_forecast_cadence(maintenance_interval_seconds, learned_hours, expects).unwrap_or(-1)
    })
    .unwrap_or(-1)
}

/// Evaluates whether a new safe maintenance window may admit a fresh A/B/A trial.
#[no_mangle]
pub extern "C" fn spanky_ai_resource_allow_safe_maintenance_window(
    pending_managed_trial: u8,
    had_pending_feedback: u8,
    power_telemetry_comparable: u8,
    comparable_quiet_sample: u8,
    decision_allowed: u8,
    expects_activity_soon: u8,
    has_stable_measured_pressure: u8,
) -> i32 {
    catch_unwind(|| {
        let (
            Some(pending),
            Some(feedback),
            Some(power_ok),
            Some(quiet),
            Some(decision),
            Some(busy_soon),
            Some(stable),
        ) = (
            flag(pending_managed_trial),
            flag(had_pending_feedback),
            flag(power_telemetry_comparable),
            flag(comparable_quiet_sample),
            flag(decision_allowed),
            flag(expects_activity_soon),
            flag(has_stable_measured_pressure),
        )
        else {
            return -1;
        };
        i32::from(
            !pending && !feedback && power_ok && quiet && decision && !busy_soon && stable,
        )
    })
    .unwrap_or(-1)
}

/// Evaluates `AiSystemResourceManagerService.IsCachedProbeFresh`.
#[no_mangle]
pub extern "C" fn spanky_ai_resource_is_cached_probe_fresh(
    expires_utc_ticks: i64,
    now_utc_ticks: i64,
    max_lifetime_ticks: i64,
) -> i32 {
    catch_unwind(|| match is_cached_probe_fresh(expires_utc_ticks, now_utc_ticks, max_lifetime_ticks) {
        Some(true) => 1,
        Some(false) => 0,
        None => -1,
    })
    .unwrap_or(-1)
}

/// Evaluates whether a deep scan should run based on `last_scan_utc_ticks`, `now_utc_ticks`, and `interval_ticks`.
#[no_mangle]
pub extern "C" fn spanky_ai_resource_should_run_deep_scan(
    last_scan_utc_ticks: i64,
    now_utc_ticks: i64,
    interval_ticks: i64,
) -> i32 {
    catch_unwind(|| match should_run_deep_scan(last_scan_utc_ticks, now_utc_ticks, interval_ticks) {
        Some(true) => 1,
        Some(false) => 0,
        None => -1,
    })
    .unwrap_or(-1)
}

/// Scales a base scan interval by 1x / 2x / 3x based on `last_scan_ms`.
///
/// # Safety
/// `out_ticks` must point to writable `i64` storage.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_resource_adaptive_scan_interval_ticks(
    base_interval_ticks: i64,
    last_scan_ms: f64,
    out_ticks: *mut i64,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if out_ticks.is_null() {
            return -1;
        }
        match adaptive_scan_interval_ticks(base_interval_ticks, last_scan_ms) {
            Some(ticks) => {
                *out_ticks = ticks;
                1
            }
            None => -1,
        }
    }))
    .unwrap_or(-1)
}

/// Evaluates whether `WriteHealth` may skip writing an unchanged health fingerprint.
#[no_mangle]
pub extern "C" fn spanky_ai_resource_should_skip_health_write(
    has_previous: u8,
    fingerprint_equal: u8,
    last_write_utc_ticks: i64,
    now_utc_ticks: i64,
    min_interval_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        let (Some(prev), Some(eq)) = (flag(has_previous), flag(fingerprint_equal)) else {
            return -1;
        };
        match should_skip_health_write(prev, eq, last_write_utc_ticks, now_utc_ticks, min_interval_ticks)
        {
            Some(true) => 1,
            Some(false) => 0,
            None => -1,
        }
    })
    .unwrap_or(-1)
}

/// Aggregates base health counts with managed opt-out service/device/task flags.
///
/// # Safety
/// `input` must point to readable `AiResourceHealthCountInput`, and `output` to writable `AiResourceHealthCountOutput`.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_resource_aggregate_health_counts(
    input: *const AiResourceHealthCountInput,
    output: *mut AiResourceHealthCountOutput,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if input.is_null() || output.is_null() {
            return -1;
        }
        match aggregate_health_counts(&*input) {
            Some(counts) => {
                *output = counts;
                1
            }
            None => -1,
        }
    }))
    .unwrap_or(-1)
}

/// Returns the UTF-16 start index of the short task name after the final `\`.
///
/// # Safety
/// `path` must point to a NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_resource_short_task_start_index(path: *const u16) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let Some(units) = read_bounded_utf16_units(path, MAX_TEXT_UNITS) else {
            return -1;
        };
        short_task_start_index(&units)
    }))
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn utf16z(s: &str) -> Vec<u16> {
        s.encode_utf16().chain(std::iter::once(0)).collect()
    }

    #[test]
    fn bom_classification_checks_utf32_before_utf16_and_utf8() {
        assert_eq!(classify_bom_slice(&[]), BOM_UTF8_NONE);
        assert_eq!(classify_bom_slice(b"[]"), BOM_UTF8_NONE);
        assert_eq!(classify_bom_slice(&[0xEF, 0xBB, 0xBF, b'[']), BOM_UTF8);
        assert_eq!(classify_bom_slice(&[0xFF, 0xFE, 0x00, 0x00, b'[']), BOM_UTF32_LE);
        assert_eq!(classify_bom_slice(&[0x00, 0x00, 0xFE, 0xFF, b'[']), BOM_UTF32_BE);
        assert_eq!(classify_bom_slice(&[0xFF, 0xFE, b'[', 0x00]), BOM_UTF16_LE);
        assert_eq!(classify_bom_slice(&[0xFE, 0xFF, 0x00, b'[']), BOM_UTF16_BE);
        unsafe {
            assert_eq!(spanky_ai_resource_classify_bom(std::ptr::null(), 0), BOM_UTF8_NONE);
            assert_eq!(spanky_ai_resource_classify_bom(std::ptr::null(), 4), -1);
        }
    }

    #[test]
    fn action_kind_classification_matches_all_five_scopes() {
        unsafe {
            assert_eq!(
                spanky_ai_resource_classify_action_kind(
                    ACTION_SCOPE_SEARCH,
                    utf16z("WSearch RESTORED").as_ptr()
                ),
                ACTION_KIND_AI_RESTORE
            );
            assert_eq!(
                spanky_ai_resource_classify_action_kind(
                    ACTION_SCOPE_SEARCH,
                    utf16z("WSearch disabled").as_ptr()
                ),
                ACTION_KIND_AUTOMATIC_OPT_OUT
            );
            assert_eq!(
                spanky_ai_resource_classify_action_kind(
                    ACTION_SCOPE_SERVICE_OPT_OUT,
                    utf16z("External user change").as_ptr()
                ),
                ACTION_KIND_EXTERNAL_OVERRIDE
            );
            assert_eq!(
                spanky_ai_resource_classify_action_kind(
                    ACTION_SCOPE_PNP_DEVICE,
                    utf16z("Device manually changed").as_ptr()
                ),
                ACTION_KIND_EXTERNAL_OVERRIDE
            );
            assert_eq!(
                spanky_ai_resource_classify_action_kind(
                    ACTION_SCOPE_PNP_DEVICE,
                    utf16z("Device ownership recovered").as_ptr()
                ),
                ACTION_KIND_OWNERSHIP_RECOVERED
            );
            assert_eq!(
                spanky_ai_resource_classify_action_kind(
                    ACTION_SCOPE_MAINTENANCE_TASK,
                    utf16z("Task recovered from journal").as_ptr()
                ),
                ACTION_KIND_OWNERSHIP_RECOVERED
            );
            assert_eq!(
                spanky_ai_resource_classify_action_kind(
                    ACTION_SCOPE_OPTIONAL_TASK,
                    utf16z("Scheduled tasks restored: 2").as_ptr()
                ),
                ACTION_KIND_AI_RESTORE
            );
            assert_eq!(
                spanky_ai_resource_classify_action_kind(
                    ACTION_SCOPE_OPTIONAL_TASK,
                    utf16z("scheduled tasks restored: 2").as_ptr()
                ),
                ACTION_KIND_AUTOMATIC_OPT_OUT
            );
            assert_eq!(
                spanky_ai_resource_classify_action_kind(99, utf16z("x").as_ptr()),
                -1
            );
            assert_eq!(
                spanky_ai_resource_classify_action_kind(ACTION_SCOPE_SEARCH, std::ptr::null()),
                -1
            );
        }
    }

    #[test]
    fn tick_gates_evaluate_pressure_dormant_and_foreign_experiment() {
        let input = AiResourceTickGateInput {
            config_enabled: 1,
            self_optimization_enabled: 1,
            recover_interrupted_trials: 0,
            game_active: 0,
            experiment_active: 0,
            experiment_owned_by_maintenance: 0,
            has_smoothness: 1,
            smoothness_is_normal: 1,
            smoothness_game_active: 0,
            smoothness_is_fresh_90s: 1,
            comparable_quiet_sample: 1,
            real_idle: 1,
            may_start_optional_work: 1,
            reserved: [0; 3],
            load_percent: 15.0,
            smoothness_cpu_load_percent: 22.0,
            smoothness_free_ram_gib: 4.0,
        };
        let mask = evaluate_tick_gates(&input).unwrap_or(-1);
        assert_eq!(mask & TICK_GATE_INVENTORY_PRESSURE, 0);
        assert_ne!(mask & TICK_GATE_ALLOW_STORAGE_GUARDIAN, 0);
        assert_ne!(mask & TICK_GATE_MAY_OBSERVE_DORMANT_APP, 0);
        assert_ne!(mask & TICK_GATE_ALLOW_INACTIVE_APP_STARTUP, 0);
        assert_ne!(mask & TICK_GATE_CAN_OPTIMIZE_THIRD_PARTY_NOW, 0);
        assert_eq!(mask & TICK_GATE_BLOCKED_BY_FOREIGN_EXPERIMENT, 0);

        let high_cpu_observe = AiResourceTickGateInput {
            smoothness_cpu_load_percent: 55.0,
            load_percent: 24.0,
            ..input
        };
        let mask2 = evaluate_tick_gates(&high_cpu_observe).unwrap_or(-1);
        assert_eq!(mask2 & TICK_GATE_ALLOW_STORAGE_GUARDIAN, 0);
        assert_ne!(mask2 & TICK_GATE_MAY_OBSERVE_DORMANT_APP, 0);
        assert_eq!(mask2 & TICK_GATE_ALLOW_INACTIVE_APP_STARTUP, 0);
        assert_ne!(mask2 & TICK_GATE_CAN_OPTIMIZE_THIRD_PARTY_NOW, 0);

        let foreign = AiResourceTickGateInput {
            experiment_active: 1,
            experiment_owned_by_maintenance: 0,
            ..input
        };
        let mask3 = evaluate_tick_gates(&foreign).unwrap_or(-1);
        assert_ne!(mask3 & TICK_GATE_INVENTORY_PRESSURE, 0);
        assert_ne!(mask3 & TICK_GATE_BLOCKED_BY_FOREIGN_EXPERIMENT, 0);
        assert_eq!(mask3 & TICK_GATE_MAY_OBSERVE_DORMANT_APP, 0);
    }

    #[test]
    fn forecast_cadence_and_safe_maintenance_window() {
        assert_eq!(
            spanky_ai_resource_adjust_forecast_cadence(60, 24, 1),
            120
        );
        assert_eq!(
            spanky_ai_resource_adjust_forecast_cadence(180, 48, 1),
            240
        );
        assert_eq!(
            spanky_ai_resource_adjust_forecast_cadence(300, 48, 1),
            300
        );
        assert_eq!(
            spanky_ai_resource_adjust_forecast_cadence(60, 23, 1),
            60
        );
        assert_eq!(
            spanky_ai_resource_adjust_forecast_cadence(60, 24, 0),
            60
        );
        assert_eq!(
            spanky_ai_resource_adjust_forecast_cadence(-1, 24, 1),
            -1
        );

        assert_eq!(
            spanky_ai_resource_allow_safe_maintenance_window(0, 0, 1, 1, 1, 0, 1),
            1
        );
        assert_eq!(
            spanky_ai_resource_allow_safe_maintenance_window(1, 0, 1, 1, 1, 0, 1),
            0
        );
        assert_eq!(
            spanky_ai_resource_allow_safe_maintenance_window(0, 0, 1, 1, 1, 1, 1),
            0
        );
        assert_eq!(
            spanky_ai_resource_allow_safe_maintenance_window(2, 0, 1, 1, 1, 0, 1),
            -1
        );
    }

    #[test]
    fn probe_freshness_deep_scan_and_adaptive_interval() {
        let now = 639_000_000_000_000_000i64;
        let sec = 10_000_000i64;
        assert_eq!(
            spanky_ai_resource_is_cached_probe_fresh(now + 10 * sec, now, 30 * sec),
            1
        );
        assert_eq!(
            spanky_ai_resource_is_cached_probe_fresh(now + 31 * sec, now, 30 * sec),
            0
        );
        assert_eq!(
            spanky_ai_resource_is_cached_probe_fresh(now, now, 30 * sec),
            0
        );
        assert_eq!(
            spanky_ai_resource_is_cached_probe_fresh(now + 10 * sec, now, 0),
            0
        );

        assert_eq!(spanky_ai_resource_should_run_deep_scan(0, now, 60 * sec), 1);
        assert_eq!(
            spanky_ai_resource_should_run_deep_scan(now - 30 * sec, now, 60 * sec),
            0
        );
        assert_eq!(
            spanky_ai_resource_should_run_deep_scan(now - 60 * sec, now, 60 * sec),
            1
        );
        assert_eq!(
            spanky_ai_resource_should_run_deep_scan(now + 5 * sec, now, 60 * sec),
            1
        );

        let mut scaled = 0i64;
        unsafe {
            assert_eq!(
                spanky_ai_resource_adaptive_scan_interval_ticks(300 * sec, 49.9, &mut scaled),
                1
            );
            assert_eq!(scaled, 300 * sec);
            assert_eq!(
                spanky_ai_resource_adaptive_scan_interval_ticks(300 * sec, 50.0, &mut scaled),
                1
            );
            assert_eq!(scaled, 600 * sec);
            assert_eq!(
                spanky_ai_resource_adaptive_scan_interval_ticks(300 * sec, 100.0, &mut scaled),
                1
            );
            assert_eq!(scaled, 900 * sec);
            assert_eq!(
                spanky_ai_resource_adaptive_scan_interval_ticks(300 * sec, f64::NAN, &mut scaled),
                1
            );
            assert_eq!(scaled, 300 * sec);
        }
    }

    #[test]
    fn health_write_skip_aggregation_and_short_task() {
        let now = 639_000_000_000_000_000i64;
        let min = 600_000_000i64;
        assert_eq!(
            spanky_ai_resource_should_skip_health_write(1, 1, now - min, now, 2 * min),
            1
        );
        assert_eq!(
            spanky_ai_resource_should_skip_health_write(1, 1, now - 2 * min, now, 2 * min),
            0
        );
        assert_eq!(
            spanky_ai_resource_should_skip_health_write(1, 0, now - min, now, 2 * min),
            0
        );
        assert_eq!(
            spanky_ai_resource_should_skip_health_write(1, 1, 0, now, 2 * min),
            0
        );

        let input = AiResourceHealthCountInput {
            managed: 2,
            sleeping: 1,
            blocked: 3,
            service_managed: 1,
            task_managed: 1,
            driver_managed: 0,
            optional_task_managed_count: 2,
            search_managed: 1,
            bluetooth_managed: 1,
            location_managed: 0,
            unused_pnp_managed: 1,
            search_maintenance_task_managed: 1,
            reserved: [0; 3],
        };
        let mut out = AiResourceHealthCountOutput {
            managed: 0,
            sleeping: 0,
            blocked: 0,
            service_managed: 0,
            task_managed: 0,
            driver_managed: 0,
        };
        unsafe {
            assert_eq!(spanky_ai_resource_aggregate_health_counts(&input, &mut out), 1);
        }
        assert_eq!(
            out,
            AiResourceHealthCountOutput {
                managed: 8,
                sleeping: 7,
                blocked: 3,
                service_managed: 3,
                task_managed: 4,
                driver_managed: 1,
            }
        );

        unsafe {
            assert_eq!(
                spanky_ai_resource_short_task_start_index(
                    utf16z(r"\Microsoft\Windows\Maps\MapsToastTask").as_ptr()
                ),
                24
            );
            assert_eq!(
                spanky_ai_resource_short_task_start_index(utf16z("PlainTask").as_ptr()),
                0
            );
            assert_eq!(
                spanky_ai_resource_short_task_start_index(utf16z(r"\Trailing\").as_ptr()),
                0
            );
        }
    }
}
