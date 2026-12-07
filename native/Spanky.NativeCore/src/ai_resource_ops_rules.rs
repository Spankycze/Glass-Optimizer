//! Pure classification, eligibility, monotonic cadence, and restore-planning rules for
//! `BackgroundActivityService.cs`, `AiSystemResourceManagerService.Drivers.cs`,
//! `AiSystemResourceManagerService.Services.cs`, and `AiSystemResourceManagerService.Restore.cs`
//! (Wave 11b, ABI `0x000D8F00`).

use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::bounded_utf16_or_empty;

const MAX_KIND_UNITS: usize = 64;
const MAX_LOCATOR_BYTES: usize = 65_536;
const TICKS_PER_SECOND: f64 = 10_000_000.0;

/// `BackgroundAppPreference` numeric values.
pub const BG_PREF_UNKNOWN: i32 = 0;
pub const BG_PREF_KEEP: i32 = 1;
pub const BG_PREF_UNUSED: i32 = 2;

/// `AiSystemRuntimeItemState.Kind` classification codes.
pub const ITEM_KIND_UNKNOWN: i32 = 0;
pub const ITEM_KIND_SERVICE: i32 = 1;
pub const ITEM_KIND_TASK: i32 = 2;
pub const ITEM_KIND_DRIVER: i32 = 3;

/// Driver evaluation disposition codes (`spanky_ai_ops_classify_driver_disposition`).
pub const DRIVER_DISP_OBSERVE: i32 = 0;
pub const DRIVER_DISP_BLOCK_NOT_INSTALLED: i32 = 1;
pub const DRIVER_DISP_BLOCK_UNTRUSTED_OWNED: i32 = 2;
pub const DRIVER_DISP_BLOCK_UNTRUSTED_UNOWNED: i32 = 3;
pub const DRIVER_DISP_BLOCK_INELIGIBLE_TYPE: i32 = 4;
pub const DRIVER_DISP_BLOCK_UNKNOWN_START_RETAIN: i32 = 5;
pub const DRIVER_DISP_RESTORE_HOLD_EXPIRED: i32 = 6;
pub const DRIVER_DISP_BLOCK_HOLD_MISSING_ORIGINAL: i32 = 7;
pub const DRIVER_DISP_RESTORE_ATTACHED_DEVICE: i32 = 8;
pub const DRIVER_DISP_BLOCK_ATTACHED_MISSING_ORIGINAL: i32 = 9;
pub const DRIVER_DISP_RELINQUISH_EXTERNAL_RESTORE: i32 = 10;
pub const DRIVER_DISP_RESET_OBSERVATION: i32 = 11;
pub const DRIVER_DISP_BLOCK_INELIGIBLE_START: i32 = 12;
pub const DRIVER_DISP_BLOCK_ATTACHED_ACTIVE: i32 = 13;

/// Service pre-controller gate codes (`spanky_ai_ops_service_pre_controller_gate`).
pub const SVC_PRE_PROCEED: i32 = 0;
pub const SVC_PRE_RESET_OBSERVATION: i32 = 1;
pub const SVC_PRE_BLOCK_UNTRUSTED_OWNED: i32 = 2;
pub const SVC_PRE_BLOCK_UNTRUSTED_UNOWNED: i32 = 3;

/// Service post-controller gate codes (`spanky_ai_ops_service_post_controller_gate`).
pub const SVC_POST_OBSERVE: i32 = 0;
pub const SVC_POST_BLOCK_UNKNOWN_START_RETAIN: i32 = 1;
pub const SVC_POST_WAKEUP_RELINQUISH_EXTERNAL: i32 = 2;
pub const SVC_POST_WAKEUP_RESTORE_OWNED: i32 = 3;
pub const SVC_POST_VERIFIED_EXTERNAL_OVERRIDE: i32 = 4;
pub const SVC_POST_HOLD_RELEASE_CHECK: i32 = 5;
pub const SVC_POST_BLOCK_RECENT_DEMAND: i32 = 6;
pub const SVC_POST_RESET_OBSERVATION: i32 = 7;
pub const SVC_POST_BLOCK_CANNOT_STOP: i32 = 8;
pub const SVC_POST_BLOCK_RUNNING_DEPENDENTS: i32 = 9;

/// Scheduled task restore plan codes (`spanky_ai_ops_plan_task_schedule_restore`).
pub const TASK_RESTORE_REJECT_MISSING_ORIGINAL: i32 = 0;
pub const TASK_RESTORE_ABANDON_EXTERNAL_REENABLE: i32 = 1;
pub const TASK_RESTORE_ABANDON_EXTERNAL_DISABLE_REFA: i32 = 2;
pub const TASK_RESTORE_ENABLE_AND_VERIFY: i32 = 3;
pub const TASK_RESTORE_ALREADY_ENABLED_RELINQUISH: i32 = 4;

/// Interrupted maintenance trial recovery plan codes (`spanky_ai_ops_plan_interrupted_recovery`).
pub const RECOVER_PRESERVE_UNOWNED_PENDING: i32 = 1;
pub const RECOVER_WRITE_AHEAD_INTENT: i32 = 2;
pub const RECOVER_TASK_ABANDON_MISMATCH: i32 = 3;
pub const RECOVER_TASK_RESTORE_SCHEDULE: i32 = 4;
pub const RECOVER_TASK_RELINQUISH_UNKNOWN_ORIG: i32 = 5;
pub const RECOVER_SVC_THROW_UNKNOWN_START: i32 = 6;
pub const RECOVER_SVC_RELINQUISH_EXT_OVERRIDE: i32 = 7;
pub const RECOVER_SVC_ABANDON_MISMATCH: i32 = 8;
pub const RECOVER_SVC_RELINQUISH_REFA_RETAINED: i32 = 9;
pub const RECOVER_SVC_RESTORE_TRIAL: i32 = 10;

/// Service restore write plan bitflags (`spanky_ai_ops_plan_service_restore_writes`).
pub const SVC_RESTORE_FLAG_WRITE_START: i32 = 1 << 0;
pub const SVC_RESTORE_FLAG_START_SERVICE: i32 = 1 << 1;

/// Candidate B service apply plan codes/bitflags (`spanky_ai_ops_plan_service_candidate_apply`).
pub const SVC_APPLY_REJECT_CANNOT_STOP: i32 = -2;
pub const SVC_APPLY_FLAG_STOP_SERVICE: i32 = 1 << 0;
pub const SVC_APPLY_FLAG_DEMOTE_AUTO_TO_DEMAND: i32 = 1 << 1;

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct AiDriverDispositionInput {
    pub managed: u8,
    pub sleeping: u8,
    pub installed: u8,
    pub windows_owned: u8,
    pub type_eligible: u8,
    pub attached_device: u8,
    pub should_release_hold: u8,
    pub original_is_demand: u8,
    pub can_restore_attached: u8,
    pub quiet_enough: u8,
    pub start_type_eligible: u8,
    pub reserved0: u8,
    pub start_type: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct AiServicePostControllerInput {
    pub managed: u8,
    pub sleeping: u8,
    pub performance_verified: u8,
    pub status_running: u8,
    pub wakeup_restore_owned: u8,
    pub start_mode_still_owned: u8,
    pub should_release_hold: u8,
    pub has_recent_demand: u8,
    pub quiet_enough: u8,
    pub can_stop: u8,
    pub has_running_dependents: u8,
    pub reserved0: u8,
    pub live_start: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct AiInterruptedRecoveryInput {
    pub is_unowned_pending: u8,
    pub is_pending: u8,
    pub has_mismatch: u8,
    pub original_task_enabled_true: u8,
    pub start_unknown: u8,
    pub start_still_owned: u8,
    pub is_reference_a: u8,
    pub reserved0: u8,
    pub item_kind: i32,
}

fn flag(value: u8) -> Option<bool> {
    match value {
        0 => Some(false),
        1 => Some(true),
        _ => None,
    }
}

fn bg_preference_from_flags(flags: u64, slot: i32, def_count: i32) -> Option<i32> {
    if slot < 0 || def_count <= 0 || slot >= def_count || def_count > 32 {
        return None;
    }
    let keep_bit = 1u64 << (slot as u32);
    if (flags & keep_bit) != 0 {
        return Some(BG_PREF_KEEP);
    }
    let unused_bit = 1u64 << ((slot + def_count) as u32);
    if (flags & unused_bit) != 0 {
        Some(BG_PREF_UNUSED)
    } else {
        Some(BG_PREF_UNKNOWN)
    }
}

fn is_within_monotonic_interval(
    last_stamp: i64,
    now_stamp: i64,
    frequency: i64,
    interval_ticks: i64,
) -> bool {
    if last_stamp <= 0 || now_stamp < last_stamp || frequency <= 0 || interval_ticks <= 0 {
        return false;
    }
    let elapsed_secs = (now_stamp - last_stamp) as f64 / (frequency as f64);
    let interval_secs = (interval_ticks as f64) / TICKS_PER_SECOND;
    elapsed_secs < interval_secs
}

fn should_run_monotonic_deep_scan(
    last_stamp: i64,
    now_stamp: i64,
    frequency: i64,
    interval_ticks: i64,
) -> (bool, i64) {
    if now_stamp <= 0 || frequency <= 0 || interval_ticks <= 0 {
        return (false, last_stamp);
    }
    if last_stamp < 0 || last_stamp > now_stamp {
        return (false, now_stamp);
    }
    if is_within_monotonic_interval(last_stamp, now_stamp, frequency, interval_ticks) {
        return (false, last_stamp);
    }
    (true, now_stamp)
}

fn is_within_recent_interval(last_utc_ticks: i64, now_utc_ticks: i64, interval_ticks: i64) -> bool {
    last_utc_ticks != 0
        && interval_ticks > 0
        && now_utc_ticks >= last_utc_ticks
        && now_utc_ticks - last_utc_ticks < interval_ticks
}

fn classify_item_kind(kind: &str) -> i32 {
    if kind.eq_ignore_ascii_case("service") {
        ITEM_KIND_SERVICE
    } else if kind.eq_ignore_ascii_case("task") {
        ITEM_KIND_TASK
    } else if kind.eq_ignore_ascii_case("driver") {
        ITEM_KIND_DRIVER
    } else {
        ITEM_KIND_UNKNOWN
    }
}

fn classify_driver_disposition(input: &AiDriverDispositionInput) -> Option<i32> {
    let managed = flag(input.managed)?;
    let sleeping = flag(input.sleeping)?;
    let installed = flag(input.installed)?;
    let windows_owned = flag(input.windows_owned)?;
    let type_eligible = flag(input.type_eligible)?;
    let attached_device = flag(input.attached_device)?;
    let should_release_hold = flag(input.should_release_hold)?;
    let original_is_demand = flag(input.original_is_demand)?;
    let can_restore_attached = flag(input.can_restore_attached)?;
    let quiet_enough = flag(input.quiet_enough)?;
    let start_type_eligible = flag(input.start_type_eligible)?;
    let start = input.start_type;

    if !installed {
        return Some(DRIVER_DISP_BLOCK_NOT_INSTALLED);
    }
    if !windows_owned {
        return Some(if managed && sleeping {
            DRIVER_DISP_BLOCK_UNTRUSTED_OWNED
        } else {
            DRIVER_DISP_BLOCK_UNTRUSTED_UNOWNED
        });
    }
    if !type_eligible {
        return Some(DRIVER_DISP_BLOCK_INELIGIBLE_TYPE);
    }
    if managed && sleeping && start < 0 {
        return Some(DRIVER_DISP_BLOCK_UNKNOWN_START_RETAIN);
    }
    if managed && sleeping && start == 4 && !attached_device && should_release_hold {
        return Some(if original_is_demand {
            DRIVER_DISP_RESTORE_HOLD_EXPIRED
        } else {
            DRIVER_DISP_BLOCK_HOLD_MISSING_ORIGINAL
        });
    }
    if managed && sleeping && start == 4 && attached_device {
        return Some(if can_restore_attached {
            DRIVER_DISP_RESTORE_ATTACHED_DEVICE
        } else {
            DRIVER_DISP_BLOCK_ATTACHED_MISSING_ORIGINAL
        });
    }
    if managed && sleeping && start != 4 {
        return Some(DRIVER_DISP_RELINQUISH_EXTERNAL_RESTORE);
    }
    if !quiet_enough || start == 4 {
        return Some(DRIVER_DISP_RESET_OBSERVATION);
    }
    if !start_type_eligible {
        return Some(DRIVER_DISP_BLOCK_INELIGIBLE_START);
    }
    if attached_device {
        return Some(DRIVER_DISP_BLOCK_ATTACHED_ACTIVE);
    }
    Some(DRIVER_DISP_OBSERVE)
}

fn service_pre_controller_gate(
    managed: bool,
    sleeping: bool,
    status_running: bool,
    quiet_enough: bool,
    windows_owned: bool,
) -> i32 {
    if !managed && (!status_running || !quiet_enough) {
        return SVC_PRE_RESET_OBSERVATION;
    }
    if !windows_owned {
        return if managed && sleeping {
            SVC_PRE_BLOCK_UNTRUSTED_OWNED
        } else {
            SVC_PRE_BLOCK_UNTRUSTED_UNOWNED
        };
    }
    SVC_PRE_PROCEED
}

fn service_post_controller_gate(input: &AiServicePostControllerInput) -> Option<i32> {
    let managed = flag(input.managed)?;
    let sleeping = flag(input.sleeping)?;
    let performance_verified = flag(input.performance_verified)?;
    let status_running = flag(input.status_running)?;
    let wakeup_restore_owned = flag(input.wakeup_restore_owned)?;
    let start_mode_still_owned = flag(input.start_mode_still_owned)?;
    let should_release_hold = flag(input.should_release_hold)?;
    let has_recent_demand = flag(input.has_recent_demand)?;
    let quiet_enough = flag(input.quiet_enough)?;
    let can_stop = flag(input.can_stop)?;
    let has_running_dependents = flag(input.has_running_dependents)?;

    if managed && sleeping && input.live_start < 0 {
        return Some(SVC_POST_BLOCK_UNKNOWN_START_RETAIN);
    }
    if managed && sleeping && status_running {
        return Some(if wakeup_restore_owned {
            SVC_POST_WAKEUP_RESTORE_OWNED
        } else {
            SVC_POST_WAKEUP_RELINQUISH_EXTERNAL
        });
    }
    if managed && sleeping && performance_verified && !start_mode_still_owned {
        return Some(SVC_POST_VERIFIED_EXTERNAL_OVERRIDE);
    }
    if should_release_hold {
        return Some(SVC_POST_HOLD_RELEASE_CHECK);
    }
    if !managed && has_recent_demand {
        return Some(SVC_POST_BLOCK_RECENT_DEMAND);
    }
    if !quiet_enough || !status_running {
        return Some(SVC_POST_RESET_OBSERVATION);
    }
    if !can_stop {
        return Some(SVC_POST_BLOCK_CANNOT_STOP);
    }
    if has_running_dependents {
        return Some(SVC_POST_BLOCK_RUNNING_DEPENDENTS);
    }
    Some(SVC_POST_OBSERVE)
}

fn plan_task_schedule_restore(
    original_task_enabled_true: bool,
    current_enabled: bool,
    is_reference_a: bool,
) -> i32 {
    if !original_task_enabled_true {
        return TASK_RESTORE_REJECT_MISSING_ORIGINAL;
    }
    if current_enabled && !is_reference_a {
        return TASK_RESTORE_ABANDON_EXTERNAL_REENABLE;
    }
    if is_reference_a && !current_enabled {
        return TASK_RESTORE_ABANDON_EXTERNAL_DISABLE_REFA;
    }
    if !current_enabled {
        TASK_RESTORE_ENABLE_AND_VERIFY
    } else {
        TASK_RESTORE_ALREADY_ENABLED_RELINQUISH
    }
}

fn plan_interrupted_recovery(input: &AiInterruptedRecoveryInput) -> Option<i32> {
    let is_unowned_pending = flag(input.is_unowned_pending)?;
    let is_pending = flag(input.is_pending)?;
    let has_mismatch = flag(input.has_mismatch)?;
    let original_task_enabled_true = flag(input.original_task_enabled_true)?;
    let start_unknown = flag(input.start_unknown)?;
    let start_still_owned = flag(input.start_still_owned)?;
    let is_reference_a = flag(input.is_reference_a)?;

    if is_unowned_pending {
        return Some(RECOVER_PRESERVE_UNOWNED_PENDING);
    }
    if is_pending {
        return Some(RECOVER_WRITE_AHEAD_INTENT);
    }
    if input.item_kind == ITEM_KIND_TASK {
        if has_mismatch {
            return Some(RECOVER_TASK_ABANDON_MISMATCH);
        }
        return Some(if original_task_enabled_true {
            RECOVER_TASK_RESTORE_SCHEDULE
        } else {
            RECOVER_TASK_RELINQUISH_UNKNOWN_ORIG
        });
    }
    if start_unknown {
        return Some(RECOVER_SVC_THROW_UNKNOWN_START);
    }
    if !start_still_owned {
        return Some(RECOVER_SVC_RELINQUISH_EXT_OVERRIDE);
    }
    if has_mismatch {
        return Some(RECOVER_SVC_ABANDON_MISMATCH);
    }
    if is_reference_a {
        return Some(RECOVER_SVC_RELINQUISH_REFA_RETAINED);
    }
    Some(RECOVER_SVC_RESTORE_TRIAL)
}

/// Compares two binary-encoded startup locators:
/// `[i32 hive][i32 view][opt_str id][opt_str name][opt_str run_path][opt_str source_kind][opt_str source_id]`.
/// Abstains (`None`) on non-ASCII strings so C# `OrdinalIgnoreCase` handles Unicode folding.
fn read_u32_le(buf: &[u8], cursor: &mut usize) -> Option<u32> {
    let end = cursor.checked_add(4)?;
    let bytes: [u8; 4] = buf.get(*cursor..end)?.try_into().ok()?;
    *cursor = end;
    Some(u32::from_le_bytes(bytes))
}

fn read_opt_str<'a>(buf: &'a [u8], cursor: &mut usize) -> Option<Option<&'a str>> {
    let raw = read_u32_le(buf, cursor)?;
    if raw == u32::MAX {
        return Some(None);
    }
    let len = raw as usize;
    let end = cursor.checked_add(len)?;
    let slice = buf.get(*cursor..end)?;
    *cursor = end;
    Some(Some(std::str::from_utf8(slice).ok()?))
}

fn eq_opt_ascii_ci(a: Option<&str>, b: Option<&str>) -> Option<bool> {
    match (a, b) {
        (None, None) => Some(true),
        (Some(x), Some(y)) => {
            if !x.is_ascii() || !y.is_ascii() {
                return None;
            }
            Some(x.eq_ignore_ascii_case(y))
        }
        _ => Some(false),
    }
}

fn compare_startup_locators(expected: &[u8], current: &[u8]) -> Option<bool> {
    let mut ec = 0usize;
    let mut cc = 0usize;

    let e_hive = read_u32_le(expected, &mut ec)?;
    let e_view = read_u32_le(expected, &mut ec)?;
    let c_hive = read_u32_le(current, &mut cc)?;
    let c_view = read_u32_le(current, &mut cc)?;

    let e_id = read_opt_str(expected, &mut ec)?;
    let e_name = read_opt_str(expected, &mut ec)?;
    let e_run = read_opt_str(expected, &mut ec)?;
    let e_kind = read_opt_str(expected, &mut ec)?;
    let e_src = read_opt_str(expected, &mut ec)?;

    let c_id = read_opt_str(current, &mut cc)?;
    let c_name = read_opt_str(current, &mut cc)?;
    let c_run = read_opt_str(current, &mut cc)?;
    let c_kind = read_opt_str(current, &mut cc)?;
    let c_src = read_opt_str(current, &mut cc)?;

    if ec != expected.len() || cc != current.len() {
        return None;
    }

    if e_hive != c_hive || e_view != c_view {
        return Some(false);
    }
    if !eq_opt_ascii_ci(e_id, c_id)? {
        return Some(false);
    }
    if !eq_opt_ascii_ci(e_name, c_name)? {
        return Some(false);
    }
    if !eq_opt_ascii_ci(e_run, c_run)? {
        return Some(false);
    }
    if !eq_opt_ascii_ci(e_kind, c_kind)? {
        return Some(false);
    }
    eq_opt_ascii_ci(e_src, c_src)
}

// ============================================================================
// FFI Exports (ABI 0x000D8F00)
// ============================================================================

/// Resolves a `BackgroundAppPreference` (`0` = Unknown, `1` = Keep, `2` = Unused)
/// from the packed preference bitset. Returns `-1` on invalid slot/count.
#[no_mangle]
pub extern "C" fn spanky_ai_ops_bg_preference_from_flags(
    flags: u64,
    slot: i32,
    def_count: i32,
) -> i32 {
    catch_unwind(|| bg_preference_from_flags(flags, slot, def_count).unwrap_or(-1)).unwrap_or(-1)
}

/// Evaluates whether a background preference update is a canonical no-op.
/// Returns `1` (no-op), `0` (mutation required), or `-1` on invalid flags.
#[no_mangle]
pub extern "C" fn spanky_ai_ops_bg_is_canonical_pref_noop(
    is_untrusted: u8,
    existing_present: u8,
    sequence_equal: u8,
    current_pref: i32,
    requested_pref: i32,
) -> i32 {
    catch_unwind(|| {
        let Some(untrusted) = flag(is_untrusted) else {
            return -1;
        };
        let Some(existing) = flag(existing_present) else {
            return -1;
        };
        let Some(seq_eq) = flag(sequence_equal) else {
            return -1;
        };
        i32::from(!untrusted && existing && seq_eq && current_pref == requested_pref)
    })
    .unwrap_or(-1)
}

/// Compares two binary-encoded startup locators for `BackgroundActivityService.SameStartupLocator`.
/// Returns `1` (same), `0` (different), or `-1` (invalid / non-ASCII fallback).
///
/// # Safety
/// `expected_buf` and `current_buf` must be valid for `expected_len` and `current_len` readable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_ops_bg_same_startup_locator(
    expected_buf: *const u8,
    expected_len: usize,
    current_buf: *const u8,
    current_len: usize,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if expected_buf.is_null()
            || current_buf.is_null()
            || expected_len == 0
            || current_len == 0
            || expected_len > MAX_LOCATOR_BYTES
            || current_len > MAX_LOCATOR_BYTES
        {
            return -1;
        }
        let expected = std::slice::from_raw_parts(expected_buf, expected_len);
        let current = std::slice::from_raw_parts(current_buf, current_len);
        match compare_startup_locators(expected, current) {
            Some(same) => i32::from(same),
            None => -1,
        }
    }))
    .unwrap_or(-1)
}

/// Checks whether elapsed monotonic ticks remain strictly inside `interval_ticks`.
/// Returns `1` (within interval), `0` (expired or invalid), or `-1` on panic.
#[no_mangle]
pub extern "C" fn spanky_ai_ops_is_within_monotonic_interval(
    last_stamp: i64,
    now_stamp: i64,
    frequency: i64,
    interval_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        i32::from(is_within_monotonic_interval(
            last_stamp,
            now_stamp,
            frequency,
            interval_ticks,
        ))
    })
    .unwrap_or(-1)
}

/// Evaluates monotonic deep-scan scheduling and writes the updated timestamp to `*out_new_stamp`.
/// Returns `1` (run scan), `0` (defer/rebaseline), or `-1` if `out_new_stamp` is null.
///
/// # Safety
/// `out_new_stamp` must be non-null and valid for writing an `i64`.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_ops_should_run_monotonic_deep_scan(
    last_stamp: i64,
    now_stamp: i64,
    frequency: i64,
    interval_ticks: i64,
    out_new_stamp: *mut i64,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if out_new_stamp.is_null() {
            return -1;
        }
        let (should_run, new_stamp) =
            should_run_monotonic_deep_scan(last_stamp, now_stamp, frequency, interval_ticks);
        *out_new_stamp = new_stamp;
        i32::from(should_run)
    }))
    .unwrap_or(-1)
}

/// Checks whether a wall-clock UTC timestamp is within `interval_ticks` of `now_utc_ticks`.
/// Returns `1` (within interval) or `0` (due/expired/backward clock).
#[no_mangle]
pub extern "C" fn spanky_ai_ops_is_within_recent_interval(
    last_utc_ticks: i64,
    now_utc_ticks: i64,
    interval_ticks: i64,
) -> i32 {
    catch_unwind(|| {
        i32::from(is_within_recent_interval(
            last_utc_ticks,
            now_utc_ticks,
            interval_ticks,
        ))
    })
    .unwrap_or(-1)
}

/// Classifies an `AiSystemRuntimeItemState.Kind` string (`service`=1, `task`=2, `driver`=3, other=0).
///
/// # Safety
/// `kind` must be null or a valid NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_ops_classify_item_kind(kind: *const u16) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let Some(text) = bounded_utf16_or_empty(kind, MAX_KIND_UNITS) else {
            return -1;
        };
        classify_item_kind(&text)
    }))
    .unwrap_or(-1)
}

/// Classifies the live driver disposition in `EvaluateSafeDrivers`.
/// Returns a `DRIVER_DISP_*` code (`0..=13`) or `-1` on invalid input.
///
/// # Safety
/// `input` must be non-null and valid for reading `AiDriverDispositionInput`.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_ops_classify_driver_disposition(
    input: *const AiDriverDispositionInput,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if input.is_null() {
            return -1;
        }
        classify_driver_disposition(&*input).unwrap_or(-1)
    }))
    .unwrap_or(-1)
}

/// Evaluates whether a quiet baseline load measurement is stable enough for a service trial.
/// Returns `1` (`baseline_load.is_finite() && baseline_load >= 0.75`), `0` otherwise.
#[no_mangle]
pub extern "C" fn spanky_ai_ops_service_baseline_stable(baseline_load: f64) -> i32 {
    catch_unwind(|| i32::from(baseline_load.is_finite() && baseline_load >= 0.75)).unwrap_or(-1)
}

/// Evaluates the pre-`ServiceController` gate in `EvaluateServicesAsync`.
/// Returns `SVC_PRE_*` (`0..=3`) or `-1` on invalid flags.
#[no_mangle]
pub extern "C" fn spanky_ai_ops_service_pre_controller_gate(
    managed: u8,
    sleeping: u8,
    status_running: u8,
    quiet_enough: u8,
    windows_owned: u8,
) -> i32 {
    catch_unwind(|| {
        let Some(m) = flag(managed) else {
            return -1;
        };
        let Some(s) = flag(sleeping) else {
            return -1;
        };
        let Some(r) = flag(status_running) else {
            return -1;
        };
        let Some(q) = flag(quiet_enough) else {
            return -1;
        };
        let Some(w) = flag(windows_owned) else {
            return -1;
        };
        service_pre_controller_gate(m, s, r, q, w)
    })
    .unwrap_or(-1)
}

/// Evaluates the post-`ServiceController` gate in `EvaluateServicesAsync`.
/// Returns `SVC_POST_*` (`0..=9`) or `-1` on invalid input.
///
/// # Safety
/// `input` must be non-null and valid for reading `AiServicePostControllerInput`.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_ops_service_post_controller_gate(
    input: *const AiServicePostControllerInput,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if input.is_null() {
            return -1;
        }
        service_post_controller_gate(&*input).unwrap_or(-1)
    }))
    .unwrap_or(-1)
}

/// Plans `RestoreManagedTaskForSchedule` action (`TASK_RESTORE_*` `0..=4`) or `-1` on invalid flags.
#[no_mangle]
pub extern "C" fn spanky_ai_ops_plan_task_schedule_restore(
    original_task_enabled_true: u8,
    current_enabled: u8,
    is_reference_a: u8,
) -> i32 {
    catch_unwind(|| {
        let Some(orig) = flag(original_task_enabled_true) else {
            return -1;
        };
        let Some(curr) = flag(current_enabled) else {
            return -1;
        };
        let Some(ref_a) = flag(is_reference_a) else {
            return -1;
        };
        plan_task_schedule_restore(orig, curr, ref_a)
    })
    .unwrap_or(-1)
}

/// Plans `RecoverInterruptedMaintenanceTrialsAsync` recovery action (`RECOVER_*` `1..=10`)
/// or `-1` on invalid input.
///
/// # Safety
/// `input` must be non-null and valid for reading `AiInterruptedRecoveryInput`.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_ops_plan_interrupted_recovery(
    input: *const AiInterruptedRecoveryInput,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if input.is_null() {
            return -1;
        }
        plan_interrupted_recovery(&*input).unwrap_or(-1)
    }))
    .unwrap_or(-1)
}

/// Plans service restore writes as a bitmask (`bit 0` = write original Start, `bit 1` = start service).
/// Returns `0..=3` or `-1` on invalid flags.
#[no_mangle]
pub extern "C" fn spanky_ai_ops_plan_service_restore_writes(
    original_start_present: u8,
    original_start: i32,
    live_start: i32,
    was_running_before: u8,
    is_stopped: u8,
) -> i32 {
    catch_unwind(|| {
        let Some(orig_present) = flag(original_start_present) else {
            return -1;
        };
        let Some(was_running) = flag(was_running_before) else {
            return -1;
        };
        let Some(stopped) = flag(is_stopped) else {
            return -1;
        };
        let mut mask = 0;
        if orig_present && live_start != original_start {
            mask |= SVC_RESTORE_FLAG_WRITE_START;
        }
        if was_running && stopped {
            mask |= SVC_RESTORE_FLAG_START_SERVICE;
        }
        mask
    })
    .unwrap_or(-1)
}

/// Plans Candidate B service apply writes (`SVC_APPLY_REJECT_CANNOT_STOP` = -2,
/// or bitmask `0..=3`: `bit 0` = stop service, `bit 1` = demote Auto(2) -> Demand(3)).
/// Returns `-1` on invalid flags.
#[no_mangle]
pub extern "C" fn spanky_ai_ops_plan_service_candidate_apply(
    is_stopped: u8,
    can_stop: u8,
    original_start_present: u8,
    original_start: i32,
) -> i32 {
    catch_unwind(|| {
        let Some(stopped) = flag(is_stopped) else {
            return -1;
        };
        let Some(stoppable) = flag(can_stop) else {
            return -1;
        };
        let Some(orig_present) = flag(original_start_present) else {
            return -1;
        };
        if !stopped && !stoppable {
            return SVC_APPLY_REJECT_CANNOT_STOP;
        }
        let mut mask = 0;
        if !stopped {
            mask |= SVC_APPLY_FLAG_STOP_SERVICE;
        }
        if orig_present && original_start == 2 {
            mask |= SVC_APPLY_FLAG_DEMOTE_AUTO_TO_DEMAND;
        }
        mask
    })
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn to_wide(s: &str) -> Vec<u16> {
        s.encode_utf16().chain(std::iter::once(0)).collect()
    }

    fn encode_locator(
        hive: i32,
        view: i32,
        id: Option<&str>,
        name: Option<&str>,
        run_path: Option<&str>,
        source_kind: Option<&str>,
        source_id: Option<&str>,
    ) -> Vec<u8> {
        let mut out = Vec::new();
        out.extend_from_slice(&(hive as u32).to_le_bytes());
        out.extend_from_slice(&(view as u32).to_le_bytes());
        for opt in [id, name, run_path, source_kind, source_id] {
            match opt {
                None => out.extend_from_slice(&u32::MAX.to_le_bytes()),
                Some(s) => {
                    out.extend_from_slice(&(s.len() as u32).to_le_bytes());
                    out.extend_from_slice(s.as_bytes());
                }
            }
        }
        out
    }

    #[test]
    fn bg_preference_flags_and_locator_comparison() {
        // Keep takes precedence over Unused regardless of both bits set
        let flags = (1u64 << 2) | (1u64 << 12) | (1u64 << 13);
        assert_eq!(spanky_ai_ops_bg_preference_from_flags(flags, 2, 10), BG_PREF_KEEP);
        assert_eq!(spanky_ai_ops_bg_preference_from_flags(flags, 3, 10), BG_PREF_UNUSED);
        assert_eq!(spanky_ai_ops_bg_preference_from_flags(flags, 0, 10), BG_PREF_UNKNOWN);
        assert_eq!(spanky_ai_ops_bg_preference_from_flags(flags, 10, 10), -1);

        assert_eq!(spanky_ai_ops_bg_is_canonical_pref_noop(0, 1, 1, 1, 1), 1);
        assert_eq!(spanky_ai_ops_bg_is_canonical_pref_noop(1, 1, 1, 1, 1), 0);
        assert_eq!(spanky_ai_ops_bg_is_canonical_pref_noop(0, 1, 1, 1, 2), 0);
        assert_eq!(spanky_ai_ops_bg_is_canonical_pref_noop(2, 1, 1, 1, 1), -1);

        let a = encode_locator(
            1,
            64,
            Some("hkcu|64|run|Spotify"),
            Some("Spotify"),
            Some("Software\\Run"),
            Some("Registry"),
            None,
        );
        let b = encode_locator(
            1,
            64,
            Some("HKCU|64|RUN|SPOTIFY"),
            Some("spotify"),
            Some("software\\run"),
            Some("registry"),
            None,
        );
        let c = encode_locator(
            2,
            64,
            Some("hkcu|64|run|Spotify"),
            Some("Spotify"),
            Some("Software\\Run"),
            Some("Registry"),
            None,
        );
        let non_ascii = encode_locator(1, 64, Some("Příliš"), Some("A"), Some("B"), Some("C"), None);
        unsafe {
            assert_eq!(
                spanky_ai_ops_bg_same_startup_locator(a.as_ptr(), a.len(), b.as_ptr(), b.len()),
                1
            );
            assert_eq!(
                spanky_ai_ops_bg_same_startup_locator(a.as_ptr(), a.len(), c.as_ptr(), c.len()),
                0
            );
            assert_eq!(
                spanky_ai_ops_bg_same_startup_locator(
                    non_ascii.as_ptr(),
                    non_ascii.len(),
                    non_ascii.as_ptr(),
                    non_ascii.len()
                ),
                -1
            );
        }
    }

    #[test]
    fn monotonic_cadence_and_recent_interval() {
        const FREQ: i64 = 10_000;
        const T0: i64 = 100_000;
        let five_sec_ticks = 5 * 10_000_000;
        assert_eq!(
            spanky_ai_ops_is_within_monotonic_interval(T0, T0 + 5 * FREQ - 1, FREQ, five_sec_ticks),
            1
        );
        assert_eq!(
            spanky_ai_ops_is_within_monotonic_interval(T0, T0 + 5 * FREQ, FREQ, five_sec_ticks),
            0
        );
        assert_eq!(
            spanky_ai_ops_is_within_monotonic_interval(T0, T0 - 1, FREQ, five_sec_ticks),
            0
        );

        unsafe {
            let mut next = 0i64;
            assert_eq!(
                spanky_ai_ops_should_run_monotonic_deep_scan(0, T0, FREQ, five_sec_ticks, &mut next),
                1
            );
            assert_eq!(next, T0);

            assert_eq!(
                spanky_ai_ops_should_run_monotonic_deep_scan(
                    next,
                    T0 + 4 * FREQ,
                    FREQ,
                    five_sec_ticks,
                    &mut next
                ),
                0
            );
            assert_eq!(next, T0);

            // Backward counter rebaselines and defers
            assert_eq!(
                spanky_ai_ops_should_run_monotonic_deep_scan(
                    T0 + 100 * FREQ,
                    T0,
                    FREQ,
                    five_sec_ticks,
                    &mut next
                ),
                0
            );
            assert_eq!(next, T0);
        }

        assert_eq!(spanky_ai_ops_is_within_recent_interval(1000, 1500, 1000), 1);
        assert_eq!(spanky_ai_ops_is_within_recent_interval(1000, 2000, 1000), 0);
        assert_eq!(spanky_ai_ops_is_within_recent_interval(0, 1500, 1000), 0);
        assert_eq!(spanky_ai_ops_is_within_recent_interval(2000, 1500, 1000), 0);
    }

    #[test]
    fn driver_and_service_disposition_classifiers() {
        let base_driver = AiDriverDispositionInput {
            managed: 0,
            sleeping: 0,
            installed: 1,
            windows_owned: 1,
            type_eligible: 1,
            attached_device: 0,
            should_release_hold: 0,
            original_is_demand: 1,
            can_restore_attached: 1,
            quiet_enough: 1,
            start_type_eligible: 1,
            reserved0: 0,
            start_type: 3,
        };
        unsafe {
            assert_eq!(
                spanky_ai_ops_classify_driver_disposition(&base_driver),
                DRIVER_DISP_OBSERVE
            );
            let mut hold_exp = base_driver;
            hold_exp.managed = 1;
            hold_exp.sleeping = 1;
            hold_exp.start_type = 4;
            hold_exp.should_release_hold = 1;
            assert_eq!(
                spanky_ai_ops_classify_driver_disposition(&hold_exp),
                DRIVER_DISP_RESTORE_HOLD_EXPIRED
            );
            let mut attached = base_driver;
            attached.managed = 1;
            attached.sleeping = 1;
            attached.start_type = 4;
            attached.attached_device = 1;
            assert_eq!(
                spanky_ai_ops_classify_driver_disposition(&attached),
                DRIVER_DISP_RESTORE_ATTACHED_DEVICE
            );
            let mut ext = base_driver;
            ext.managed = 1;
            ext.sleeping = 1;
            ext.start_type = 3;
            assert_eq!(
                spanky_ai_ops_classify_driver_disposition(&ext),
                DRIVER_DISP_RELINQUISH_EXTERNAL_RESTORE
            );
        }

        assert_eq!(spanky_ai_ops_service_baseline_stable(0.75), 1);
        assert_eq!(spanky_ai_ops_service_baseline_stable(0.74), 0);
        assert_eq!(spanky_ai_ops_service_baseline_stable(f64::NAN), 0);

        assert_eq!(spanky_ai_ops_service_pre_controller_gate(0, 0, 0, 1, 1), SVC_PRE_RESET_OBSERVATION);
        assert_eq!(spanky_ai_ops_service_pre_controller_gate(1, 1, 0, 0, 0), SVC_PRE_BLOCK_UNTRUSTED_OWNED);
        assert_eq!(spanky_ai_ops_service_pre_controller_gate(0, 0, 1, 1, 1), SVC_PRE_PROCEED);

        let base_svc = AiServicePostControllerInput {
            managed: 0,
            sleeping: 0,
            performance_verified: 0,
            status_running: 1,
            wakeup_restore_owned: 0,
            start_mode_still_owned: 1,
            should_release_hold: 0,
            has_recent_demand: 0,
            quiet_enough: 1,
            can_stop: 1,
            has_running_dependents: 0,
            reserved0: 0,
            live_start: 2,
        };
        unsafe {
            assert_eq!(
                spanky_ai_ops_service_post_controller_gate(&base_svc),
                SVC_POST_OBSERVE
            );
            let mut wake = base_svc;
            wake.managed = 1;
            wake.sleeping = 1;
            wake.wakeup_restore_owned = 1;
            assert_eq!(
                spanky_ai_ops_service_post_controller_gate(&wake),
                SVC_POST_WAKEUP_RESTORE_OWNED
            );
        }
    }

    #[test]
    fn restore_and_recovery_planners() {
        unsafe {
            let svc = to_wide("service");
            let task = to_wide("TASK");
            let drv = to_wide("Driver");
            assert_eq!(spanky_ai_ops_classify_item_kind(svc.as_ptr()), ITEM_KIND_SERVICE);
            assert_eq!(spanky_ai_ops_classify_item_kind(task.as_ptr()), ITEM_KIND_TASK);
            assert_eq!(spanky_ai_ops_classify_item_kind(drv.as_ptr()), ITEM_KIND_DRIVER);
        }

        assert_eq!(
            spanky_ai_ops_plan_task_schedule_restore(0, 0, 0),
            TASK_RESTORE_REJECT_MISSING_ORIGINAL
        );
        assert_eq!(
            spanky_ai_ops_plan_task_schedule_restore(1, 1, 0),
            TASK_RESTORE_ABANDON_EXTERNAL_REENABLE
        );
        assert_eq!(
            spanky_ai_ops_plan_task_schedule_restore(1, 0, 1),
            TASK_RESTORE_ABANDON_EXTERNAL_DISABLE_REFA
        );
        assert_eq!(
            spanky_ai_ops_plan_task_schedule_restore(1, 0, 0),
            TASK_RESTORE_ENABLE_AND_VERIFY
        );
        assert_eq!(
            spanky_ai_ops_plan_task_schedule_restore(1, 1, 1),
            TASK_RESTORE_ALREADY_ENABLED_RELINQUISH
        );

        let rec = AiInterruptedRecoveryInput {
            is_unowned_pending: 0,
            is_pending: 0,
            has_mismatch: 0,
            original_task_enabled_true: 1,
            start_unknown: 0,
            start_still_owned: 1,
            is_reference_a: 1,
            reserved0: 0,
            item_kind: ITEM_KIND_SERVICE,
        };
        unsafe {
            assert_eq!(
                spanky_ai_ops_plan_interrupted_recovery(&rec),
                RECOVER_SVC_RELINQUISH_REFA_RETAINED
            );
        }

        assert_eq!(
            spanky_ai_ops_plan_service_restore_writes(1, 2, 3, 1, 1),
            SVC_RESTORE_FLAG_WRITE_START | SVC_RESTORE_FLAG_START_SERVICE
        );
        assert_eq!(
            spanky_ai_ops_plan_service_candidate_apply(0, 0, 1, 2),
            SVC_APPLY_REJECT_CANNOT_STOP
        );
        assert_eq!(
            spanky_ai_ops_plan_service_candidate_apply(0, 1, 1, 2),
            SVC_APPLY_FLAG_STOP_SERVICE | SVC_APPLY_FLAG_DEMOTE_AUTO_TO_DEMAND
        );
    }
}
