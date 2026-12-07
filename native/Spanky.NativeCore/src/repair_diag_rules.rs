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

pub(crate) fn eval_bad_tweaks(input: &RepairBadTweaksInput) -> u32 {
    let mut flags = 0u32;

    if input.game_dvr_fse_mode == 2 {
        flags |= FLAG_GAME_DVR_FSE_OVERRIDE;
    }
    if input.overlay_test_mode == 5 || input.enable_overlay == 0 {
        flags |= FLAG_MPO_DISABLED_OVERRIDE;
    }
    if input.has_tdr_delay != 0 {
        flags |= FLAG_TDR_DELAY_OVERRIDE;
    }
    if input.thumbnail_autorun != 0 {
        flags |= FLAG_THUMBNAIL_AUTORUN;
    }
    if input.thumbnail_wow_autorun != 0 {
        flags |= FLAG_THUMBNAIL_WOW_AUTORUN;
    }
    if input.disable_paging_executive != 0 {
        flags |= FLAG_DISABLE_PAGING_EXECUTIVE;
    }
    if input.system_responsiveness != 20 {
        flags |= FLAG_SYSTEM_RESPONSIVENESS_OVERRIDE;
    }
    if input.auto_end_tasks_is_one != 0 {
        flags |= FLAG_AUTO_END_TASKS;
    }
    if input.has_hung_app_timeout != 0 && input.hung_app_timeout <= 2000 {
        flags |= FLAG_HUNG_APP_TIMEOUT_AGGRESSIVE;
    }
    if input.has_wait_to_kill_app_timeout != 0 && input.wait_to_kill_app_timeout <= 2000 {
        flags |= FLAG_WAIT_TO_KILL_APP_AGGRESSIVE;
    }
    if input.has_wait_to_kill_service_timeout != 0
        && input.wait_to_kill_service_timeout != SERVICE_SHUTDOWN_DEFAULT_MS
    {
        flags |= FLAG_WAIT_TO_KILL_SVC_OVERRIDE;
    }
    if input.has_svchost_split_int != 0 && (input.svchost_split_raw as u32) == u32::MAX {
        flags |= FLAG_SVCHOST_SPLIT_UINT_MAX;
    }
    if input.svchost_split_int_value > 0 && input.ram_kb > 0 {
        let diff = (i64::from(input.svchost_split_int_value) - i64::from(input.ram_kb)).abs();
        let tolerance = (i64::from(input.ram_kb) / 20).max(65_536);
        if diff <= tolerance {
            flags |= FLAG_SVCHOST_SPLIT_RAM_SIZED;
        }
    }
    if input.shipped_with_reserves == 0 {
        flags |= FLAG_RESERVED_STORAGE_DISABLED;
    }
    if input.no_auto_update == 1 {
        flags |= FLAG_WU_NO_AUTO_UPDATE;
    }

    flags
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
mod tests {
    use super::*;

    fn default_clean_input() -> RepairBadTweaksInput {
        RepairBadTweaksInput {
            game_dvr_fse_mode: -1,
            overlay_test_mode: 0,
            enable_overlay: 1,
            thumbnail_autorun: 0,
            thumbnail_wow_autorun: 0,
            disable_paging_executive: 0,
            system_responsiveness: 20,
            shipped_with_reserves: 1,
            no_auto_update: 0,
            ..RepairBadTweaksInput::default()
        }
    }

    #[test]
    fn clean_defaults_produce_zero_flags() {
        let input = default_clean_input();
        assert_eq!(eval_bad_tweaks(&input), 0);
    }

    #[test]
    fn bad_tweaks_flags_detect_all_legacy_overrides() {
        let mut input = default_clean_input();
        input.game_dvr_fse_mode = 2;
        input.overlay_test_mode = 5;
        input.has_tdr_delay = 1;
        input.thumbnail_autorun = 3;
        input.thumbnail_wow_autorun = 3;
        input.disable_paging_executive = 1;
        input.system_responsiveness = 10;
        input.auto_end_tasks_is_one = 1;
        input.has_hung_app_timeout = 1;
        input.hung_app_timeout = 1500;
        input.has_wait_to_kill_app_timeout = 1;
        input.wait_to_kill_app_timeout = 2000;
        input.has_wait_to_kill_service_timeout = 1;
        input.wait_to_kill_service_timeout = 2000;
        input.has_svchost_split_int = 1;
        input.svchost_split_raw = -1;
        input.svchost_split_int_value = 33_554_432;
        input.ram_kb = 33_554_432;
        input.shipped_with_reserves = 0;
        input.no_auto_update = 1;

        let expected = FLAG_GAME_DVR_FSE_OVERRIDE
            | FLAG_MPO_DISABLED_OVERRIDE
            | FLAG_TDR_DELAY_OVERRIDE
            | FLAG_THUMBNAIL_AUTORUN
            | FLAG_THUMBNAIL_WOW_AUTORUN
            | FLAG_DISABLE_PAGING_EXECUTIVE
            | FLAG_SYSTEM_RESPONSIVENESS_OVERRIDE
            | FLAG_AUTO_END_TASKS
            | FLAG_HUNG_APP_TIMEOUT_AGGRESSIVE
            | FLAG_WAIT_TO_KILL_APP_AGGRESSIVE
            | FLAG_WAIT_TO_KILL_SVC_OVERRIDE
            | FLAG_SVCHOST_SPLIT_UINT_MAX
            | FLAG_SVCHOST_SPLIT_RAM_SIZED
            | FLAG_RESERVED_STORAGE_DISABLED
            | FLAG_WU_NO_AUTO_UPDATE;
        assert_eq!(eval_bad_tweaks(&input), expected);
    }

    #[test]
    fn critical_maintenance_task_matches_exact_defrag_and_update_assistant_prefix() {
        let u16s = |s: &str| -> Vec<u16> { s.encode_utf16().collect() };
        assert!(is_critical_maintenance_task(&u16s(
            r"\microsoft\windows\defrag\scheduleddefrag"
        )));
        assert!(is_critical_maintenance_task(&u16s(
            r"\Microsoft\Windows\UpdateAssistant\UpdateAssistant"
        )));
        assert!(!is_critical_maintenance_task(&u16s(
            r"\Microsoft\Windows\Defrag\Other"
        )));
        assert!(!is_critical_maintenance_task(&u16s("")));
    }

    #[test]
    fn scan_status_classification_and_ffi_null_guards() {
        assert_eq!(spanky_repair_classify_scan_status(0, 0), SCAN_STATUS_CLEAN);
        assert_eq!(
            spanky_repair_classify_scan_status(2, 1),
            SCAN_STATUS_NEEDS_REPAIR
        );
        assert_eq!(
            spanky_repair_classify_scan_status(0, 1),
            SCAN_STATUS_UNKNOWN
        );
        assert_eq!(spanky_repair_classify_scan_status(-1, 0), -1);

        unsafe {
            assert_eq!(
                spanky_repair_eval_bad_tweaks_registry(std::ptr::null(), std::ptr::null_mut()),
                -1
            );
            assert_eq!(
                spanky_repair_is_critical_maintenance_task(std::ptr::null(), 5),
                -1
            );
        }
    }
}
