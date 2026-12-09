//! Pure system-repair diagnostic evaluation rules for
//! `SystemRepairDiagnosticsService` (Wave 14, ABI `0x000D9200`).

use std::panic::{catch_unwind, AssertUnwindSafe};

pub const FLAG_GAME_DVR_FSE_OVERRIDE: u32 = 1 << 0;
pub const FLAG_MPO_DISABLED_OVERRIDE: u32 = 1 << 1;
pub const FLAG_TDR_DELAY_OVERRIDE: u32 = 1 << 2;
pub const FLAG_THUMBNAIL_AUTORUN: u32 = 1 << 3;
pub const FLAG_THUMBNAIL_WOW_AUTORUN: u32 = 1 << 4;
pub const FLAG_DISABLE_PAGING_EXECUTIVE: u32 = 1 << 5;
pub const FLAG_SYSTEM_RESPONSIVENESS_OVERRIDE: u32 = 1 << 6;
pub const FLAG_AUTO_END_TASKS: u32 = 1 << 7;
pub const FLAG_HUNG_APP_TIMEOUT_AGGRESSIVE: u32 = 1 << 8;
pub const FLAG_WAIT_TO_KILL_APP_AGGRESSIVE: u32 = 1 << 9;
pub const FLAG_WAIT_TO_KILL_SVC_OVERRIDE: u32 = 1 << 10;
pub const FLAG_SVCHOST_SPLIT_UINT_MAX: u32 = 1 << 11;
pub const FLAG_SVCHOST_SPLIT_RAM_SIZED: u32 = 1 << 12;
pub const FLAG_RESERVED_STORAGE_DISABLED: u32 = 1 << 13;
pub const FLAG_WU_NO_AUTO_UPDATE: u32 = 1 << 14;

pub const SCAN_STATUS_CLEAN: i32 = 0;
pub const SCAN_STATUS_NEEDS_REPAIR: i32 = 1;
pub const SCAN_STATUS_UNKNOWN: i32 = 2;

const SERVICE_SHUTDOWN_DEFAULT_MS: i32 = 5000;

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct RepairBadTweaksInput {
    pub game_dvr_fse_mode: i32,
    pub overlay_test_mode: i32,
    pub enable_overlay: i32,
    pub has_tdr_delay: u8,
    pub auto_end_tasks_is_one: u8,
    pub has_hung_app_timeout: u8,
    pub has_wait_to_kill_app_timeout: u8,
    pub has_wait_to_kill_service_timeout: u8,
    pub has_svchost_split_int: u8,
    pub reserved0: [u8; 2],
    pub thumbnail_autorun: i32,
    pub thumbnail_wow_autorun: i32,
    pub disable_paging_executive: i32,
    pub system_responsiveness: i32,
    pub hung_app_timeout: i32,
    pub wait_to_kill_app_timeout: i32,
    pub wait_to_kill_service_timeout: i32,
    pub svchost_split_raw: i32,
    pub svchost_split_int_value: i32,
    pub ram_kb: i32,
    pub shipped_with_reserves: i32,
    pub no_auto_update: i32,
}

/// Every override the repair scan reports: one named predicate per flag, so the
/// flag order and the predicates cannot drift apart.
type Override = (u32, fn(&RepairBadTweaksInput) -> bool);

const OVERRIDES: [Override; 15] = [
    (FLAG_GAME_DVR_FSE_OVERRIDE, game_dvr_overridden),
    (FLAG_MPO_DISABLED_OVERRIDE, mpo_disabled),
    (FLAG_TDR_DELAY_OVERRIDE, tdr_delay_overridden),
    (FLAG_THUMBNAIL_AUTORUN, thumbnail_autorun_forced),
    (FLAG_THUMBNAIL_WOW_AUTORUN, thumbnail_wow_autorun_forced),
    (FLAG_DISABLE_PAGING_EXECUTIVE, paging_executive_disabled),
    (
        FLAG_SYSTEM_RESPONSIVENESS_OVERRIDE,
        responsiveness_overridden,
    ),
    (FLAG_AUTO_END_TASKS, auto_end_tasks_enabled),
    (
        FLAG_HUNG_APP_TIMEOUT_AGGRESSIVE,
        hung_app_timeout_aggressive,
    ),
    (
        FLAG_WAIT_TO_KILL_APP_AGGRESSIVE,
        wait_to_kill_app_aggressive,
    ),
    (
        FLAG_WAIT_TO_KILL_SVC_OVERRIDE,
        wait_to_kill_service_overridden,
    ),
    (FLAG_SVCHOST_SPLIT_UINT_MAX, svchost_split_uint_max),
    (FLAG_SVCHOST_SPLIT_RAM_SIZED, svchost_split_ram_sized),
    (FLAG_RESERVED_STORAGE_DISABLED, reserved_storage_disabled),
    (FLAG_WU_NO_AUTO_UPDATE, wu_auto_update_blocked),
];

pub(crate) fn eval_bad_tweaks(input: &RepairBadTweaksInput) -> u32 {
    OVERRIDES
        .iter()
        .filter(|(_, overridden)| overridden(input))
        .fold(0u32, |flags, (flag, _)| flags | flag)
}

/// The DVR card overrides fullscreen mode only when it is set to "off".
fn game_dvr_overridden(input: &RepairBadTweaksInput) -> bool {
    input.game_dvr_fse_mode == 2
}

/// Either the overlay test mode was raised or the overlay itself was turned off.
fn mpo_disabled(input: &RepairBadTweaksInput) -> bool {
    input.overlay_test_mode == 5 || input.enable_overlay == 0
}

fn tdr_delay_overridden(input: &RepairBadTweaksInput) -> bool {
    input.has_tdr_delay != 0
}

fn thumbnail_autorun_forced(input: &RepairBadTweaksInput) -> bool {
    input.thumbnail_autorun != 0
}

fn thumbnail_wow_autorun_forced(input: &RepairBadTweaksInput) -> bool {
    input.thumbnail_wow_autorun != 0
}

fn paging_executive_disabled(input: &RepairBadTweaksInput) -> bool {
    input.disable_paging_executive != 0
}

/// The shipped responsiveness value is 20; anything else was written by a tweak.
fn responsiveness_overridden(input: &RepairBadTweaksInput) -> bool {
    input.system_responsiveness != 20
}

fn auto_end_tasks_enabled(input: &RepairBadTweaksInput) -> bool {
    input.auto_end_tasks_is_one != 0
}

/// Only a value the key actually carries counts, and two seconds or less is the
/// aggressive end of the range.
fn hung_app_timeout_aggressive(input: &RepairBadTweaksInput) -> bool {
    input.has_hung_app_timeout != 0 && input.hung_app_timeout <= 2000
}

fn wait_to_kill_app_aggressive(input: &RepairBadTweaksInput) -> bool {
    input.has_wait_to_kill_app_timeout != 0 && input.wait_to_kill_app_timeout <= 2000
}

/// The shutdown default is the only service timeout that is not an override.
fn wait_to_kill_service_overridden(input: &RepairBadTweaksInput) -> bool {
    input.has_wait_to_kill_service_timeout != 0
        && input.wait_to_kill_service_timeout != SERVICE_SHUTDOWN_DEFAULT_MS
}

fn svchost_split_uint_max(input: &RepairBadTweaksInput) -> bool {
    input.has_svchost_split_int != 0 && (input.svchost_split_raw as u32) == u32::MAX
}

fn svchost_split_ram_sized(input: &RepairBadTweaksInput) -> bool {
    input.svchost_split_int_value > 0
        && input.ram_kb > 0
        && ram_sized_split(input.svchost_split_int_value, input.ram_kb)
}

/// A split value within a twentieth of the installed RAM, with a floor of 64 MiB
/// so small machines are not judged on a rounding difference.
fn ram_sized_split(value: i32, ram_kb: i32) -> bool {
    let diff = (i64::from(value) - i64::from(ram_kb)).abs();
    let tolerance = (i64::from(ram_kb) / 20).max(65_536);
    diff <= tolerance
}

fn reserved_storage_disabled(input: &RepairBadTweaksInput) -> bool {
    input.shipped_with_reserves == 0
}

fn wu_auto_update_blocked(input: &RepairBadTweaksInput) -> bool {
    input.no_auto_update == 1
}

#[inline]
const fn to_ascii_lower_u16(unit: u16) -> u16 {
    if unit >= b'A' as u16 && unit <= b'Z' as u16 {
        unit + 32
    } else {
        unit
    }
}

fn eq_ascii_ignore_case_str(units: &[u16], ascii_target: &str) -> bool {
    let target = ascii_target.as_bytes();
    if units.len() != target.len() {
        return false;
    }
    units
        .iter()
        .zip(target.iter())
        .all(|(&u, &b)| to_ascii_lower_u16(u) == to_ascii_lower_u16(u16::from(b)))
}

fn starts_with_ascii_ignore_case_str(units: &[u16], ascii_prefix: &str) -> bool {
    let prefix = ascii_prefix.as_bytes();
    if units.len() < prefix.len() {
        return false;
    }
    units[..prefix.len()]
        .iter()
        .zip(prefix.iter())
        .all(|(&u, &b)| to_ascii_lower_u16(u) == to_ascii_lower_u16(u16::from(b)))
}

pub(crate) fn is_critical_maintenance_task(units: &[u16]) -> bool {
    eq_ascii_ignore_case_str(units, r"\Microsoft\Windows\Defrag\ScheduledDefrag")
        || starts_with_ascii_ignore_case_str(units, r"\Microsoft\Windows\UpdateAssistant\")
}

#[no_mangle]
pub unsafe extern "C" fn spanky_repair_eval_bad_tweaks_registry(
    input: *const RepairBadTweaksInput,
    out_flags: *mut u32,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if input.is_null() || out_flags.is_null() {
            return -1;
        }
        let parsed = &*input;
        *out_flags = eval_bad_tweaks(parsed);
        0
    }))
    .unwrap_or(-1)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_repair_is_critical_maintenance_task(
    path_ptr: *const u16,
    path_len: i32,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if path_len < 0 {
            return -1;
        }
        let units = if path_len == 0 {
            &[]
        } else {
            if path_ptr.is_null() {
                return -1;
            }
            std::slice::from_raw_parts(path_ptr, path_len as usize)
        };
        if is_critical_maintenance_task(units) {
            1
        } else {
            0
        }
    }))
    .unwrap_or(-1)
}

#[no_mangle]
pub extern "C" fn spanky_repair_classify_scan_status(
    issue_count: i32,
    unverifiable_count: i32,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        if issue_count < 0 || unverifiable_count < 0 {
            return -1;
        }
        if issue_count == 0 && unverifiable_count == 0 {
            SCAN_STATUS_CLEAN
        } else if issue_count > 0 {
            SCAN_STATUS_NEEDS_REPAIR
        } else {
            SCAN_STATUS_UNKNOWN
        }
    }))
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests;
