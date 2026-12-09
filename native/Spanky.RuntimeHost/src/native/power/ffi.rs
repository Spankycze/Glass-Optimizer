//! The `spanky_native_core` entry points the power rules are read through.

use std::io;

use windows::Win32::Foundation::HMODULE;

use crate::adaptive_power_types::{PowerGuid, PowerModeInput, PowerModeState};

use super::super::load::{missing, symbol};

type StatusWriteDue = unsafe extern "C" fn(u8, i64, i64) -> i32;
type StatusReuse = unsafe extern "C" fn(u8, u8, *const u16, u32, *const u16, u32) -> i32;
type ChooseMode = unsafe extern "C" fn(*const PowerModeInput, *mut PowerModeState) -> i32;
type ModeValues = unsafe extern "C" fn(i32) -> i32;
type OwnershipOriginal = unsafe extern "C" fn(u8, i32, i32, i32, u8) -> i32;
type ObservedModeCommit = unsafe extern "C" fn(u8, u8, u8) -> i32;
type MutationDue = unsafe extern "C" fn(u8, i32, i32, u8, u8, i32, i32, u8) -> i32;
type RefreshDue = unsafe extern "C" fn(i64, i64, i64, i64) -> i32;
type WallClockDue = unsafe extern "C" fn(i64, i64, i64, u8) -> i32;
type GetActiveScheme = unsafe extern "C" fn(*mut PowerGuid) -> i32;
type GetActiveSchemeName = unsafe extern "C" fn(*mut u8, usize) -> isize;
type SetActiveScheme = unsafe extern "C" fn(*const PowerGuid) -> i32;
type SchemeSnapshot = unsafe extern "C" fn(*mut u8, usize) -> isize;
type ReadAcValue =
    unsafe extern "C" fn(*const PowerGuid, *const PowerGuid, *const PowerGuid, *mut u32) -> i32;
type WriteAcValue =
    unsafe extern "C" fn(*const PowerGuid, *const PowerGuid, *const PowerGuid, u32) -> i32;
type ReadForeground = unsafe extern "C" fn(*mut isize, *mut u32) -> i32;
type AdaptiveIdle = unsafe extern "C" fn(f64, u8) -> i32;
type ScanInterval = unsafe extern "C" fn(i32, u8, u8, f64, u8) -> i32;
type CpuWindowSeconds = unsafe extern "C" fn(i64, i64, i64) -> f64;
type CpuWindowComparable = unsafe extern "C" fn(i64, i64, i64) -> i32;
type SameForeground = unsafe extern "C" fn(isize, i32, isize, i32) -> i32;
type CanReuse = unsafe extern "C" fn(i64, i64, i64, i32, i32, u8, isize, isize) -> i32;
type ComparableCounter = unsafe extern "C" fn(u8, u8, i64, i64, f64, i32) -> i32;
type ForegroundCoverage = unsafe extern "C" fn(i32, i32, u8) -> i32;
type TryPercent = unsafe extern "C" fn(i32, u8, f64, f64, i32, *mut f64) -> i32;
type StabilizerCreate = unsafe extern "C" fn() -> isize;
pub(crate) type StabilizerDestroy = unsafe extern "C" fn(isize);
pub(crate) type StabilizerUpdateDistinct = unsafe extern "C" fn(
    isize,
    i32,
    i64,
    *mut crate::adaptive_power_types::WorkloadStabilizerSnapshot,
) -> i32;
pub(crate) type StabilizerReset = unsafe extern "C" fn(isize) -> i32;
type ClassifyWorkload = unsafe extern "C" fn(u8, u8, *const u16, *const u16, f64, f64) -> i32;
type CpuLoadSelect = unsafe extern "C" fn(f64, f64, u8, *mut f64, *mut u8) -> i32;
type CpuLoadSmooth = unsafe extern "C" fn(f64, f64, u8, u8, u8) -> f64;
type CpuLoadValid = unsafe extern "C" fn(f64) -> i32;
type KnownGame = unsafe extern "C" fn(*const u16, u32) -> i32;
type LastInputTick = unsafe extern "C" fn(*mut u32) -> i32;
type InputIdleConfirmed = unsafe extern "C" fn(u32, u32, f64) -> i32;
type SystemPowerStatus = unsafe extern "C" fn(*mut u8) -> i32;
type CpuArchitecture = unsafe extern "C" fn(*const u16, *const u16, *mut u8, usize) -> isize;

pub(crate) struct Functions {
    pub(crate) status_write_due: StatusWriteDue,
    pub(crate) status_reuse: StatusReuse,
    pub(crate) choose_mode: ChooseMode,
    pub(crate) mode_values: ModeValues,
    pub(crate) ownership_original: OwnershipOriginal,
    pub(crate) observed_mode_commit: ObservedModeCommit,
    pub(crate) mutation_due: MutationDue,
    pub(crate) refresh_due: RefreshDue,
    pub(crate) wall_clock_due: WallClockDue,
    pub(crate) get_active_scheme: GetActiveScheme,
    pub(crate) get_active_scheme_name: GetActiveSchemeName,
    pub(crate) set_active_scheme: SetActiveScheme,
    pub(crate) scheme_snapshot: SchemeSnapshot,
    pub(crate) read_ac_value: ReadAcValue,
    pub(crate) write_ac_value: WriteAcValue,
    pub(crate) read_foreground: ReadForeground,
    pub(crate) adaptive_idle: AdaptiveIdle,
    pub(crate) scan_interval: ScanInterval,
    pub(crate) cpu_window_seconds: CpuWindowSeconds,
    pub(crate) cpu_window_comparable: CpuWindowComparable,
    pub(crate) same_foreground: SameForeground,
    pub(crate) can_reuse: CanReuse,
    pub(crate) comparable_counter: ComparableCounter,
    pub(crate) foreground_coverage: ForegroundCoverage,
    pub(crate) try_percent: TryPercent,
    pub(crate) stabilizer_create: StabilizerCreate,
    pub(crate) stabilizer_destroy: StabilizerDestroy,
    pub(crate) stabilizer_update_distinct: StabilizerUpdateDistinct,
    pub(crate) stabilizer_reset: StabilizerReset,
    pub(crate) classify_workload: ClassifyWorkload,
    pub(crate) cpu_load_select: CpuLoadSelect,
    pub(crate) cpu_load_smooth: CpuLoadSmooth,
    pub(crate) cpu_load_valid: CpuLoadValid,
    pub(crate) known_game: KnownGame,
    pub(crate) last_input_tick: LastInputTick,
    pub(crate) input_idle_confirmed: InputIdleConfirmed,
    pub(crate) system_power_status: SystemPowerStatus,
    pub(crate) cpu_architecture: CpuArchitecture,
}

impl Functions {
    pub(crate) fn load(module: HMODULE) -> io::Result<Self> {
        Ok(Self {
            status_write_due: resolve(module, "spanky_ai_power_status_write_due")?,
            status_reuse: resolve(module, "spanky_ai_power_status_reuse")?,
            choose_mode: resolve(module, "spanky_ai_power_choose_mode")?,
            mode_values: resolve(module, "spanky_ai_power_mode_values")?,
            ownership_original: resolve(module, "spanky_ai_power_ownership_original")?,
            observed_mode_commit: resolve(module, "spanky_ai_power_observed_mode_commit")?,
            mutation_due: resolve(module, "spanky_ai_power_mutation_due")?,
            refresh_due: resolve(module, "spanky_ai_power_refresh_due")?,
            wall_clock_due: resolve(module, "spanky_ai_power_wall_clock_due")?,
            get_active_scheme: resolve(module, "spanky_get_active_power_scheme")?,
            get_active_scheme_name: resolve(module, "spanky_get_active_power_scheme_name_utf8")?,
            set_active_scheme: resolve(module, "spanky_set_active_power_scheme")?,
            scheme_snapshot: resolve(module, "spanky_get_power_scheme_snapshot_utf8")?,
            read_ac_value: resolve(module, "spanky_read_ac_power_value_index")?,
            write_ac_value: resolve(module, "spanky_write_ac_power_value_index")?,
            read_foreground: resolve(module, "spanky_try_read_foreground_window_identity")?,
            adaptive_idle: resolve(module, "spanky_ai_adaptive_idle_is_real")?,
            scan_interval: resolve(module, "spanky_ai_scan_interval_seconds")?,
            cpu_window_seconds: resolve(module, "spanky_ai_scan_cpu_window_seconds")?,
            cpu_window_comparable: resolve(module, "spanky_ai_scan_cpu_window_comparable")?,
            same_foreground: resolve(module, "spanky_ai_scan_same_foreground")?,
            can_reuse: resolve(module, "spanky_ai_scan_can_reuse")?,
            comparable_counter: resolve(module, "spanky_ai_process_cpu_has_comparable_counter")?,
            foreground_coverage: resolve(
                module,
                "spanky_ai_process_cpu_has_representative_foreground_coverage",
            )?,
            try_percent: resolve(module, "spanky_ai_process_cpu_try_percent")?,
            stabilizer_create: resolve(module, "spanky_ai_workload_stabilizer_create")?,
            stabilizer_destroy: resolve(module, "spanky_ai_workload_stabilizer_destroy")?,
            stabilizer_update_distinct: resolve(
                module,
                "spanky_ai_workload_stabilizer_update_distinct",
            )?,
            stabilizer_reset: resolve(module, "spanky_ai_workload_stabilizer_reset")?,
            classify_workload: resolve(module, "spanky_ai_classify_workload")?,
            cpu_load_select: resolve(module, "spanky_ai_cpu_load_try_select")?,
            cpu_load_smooth: resolve(module, "spanky_ai_cpu_load_smooth")?,
            cpu_load_valid: resolve(module, "spanky_ai_cpu_load_is_valid")?,
            known_game: resolve(module, "spanky_ai_known_game")?,
            last_input_tick: resolve(module, "spanky_try_read_last_input_tick")?,
            input_idle_confirmed: resolve(module, "spanky_ai_input_idle_is_confirmed")?,
            system_power_status: resolve(module, "spanky_try_read_system_power_status")?,
            cpu_architecture: resolve(module, "spanky_read_cpu_architecture_utf8")?,
        })
    }
}

/// One required export; a module without it is a load failure, not a rerun.
fn resolve<T: Copy>(module: HMODULE, name: &str) -> io::Result<T> {
    symbol(module, name).ok_or_else(|| missing(name))
}

#[cfg(test)]
mod tests {
    use super::*;
    use windows::Win32::System::LibraryLoader::GetModuleHandleW;

    type ProcessId = unsafe extern "system" fn() -> u32;

    #[test]
    fn a_missing_export_names_itself_in_the_error() {
        let module = unsafe { GetModuleHandleW(None) }.expect("current process module");
        // kernel32 is not this module, so an export of it is missing here too.
        let error = resolve::<ProcessId>(module, "spanky_not_an_export_at_all")
            .expect_err("unknown export must fail");
        assert_eq!(error.kind(), io::ErrorKind::NotFound);
        assert_eq!(
            error.to_string(),
            "missing NativeCore export spanky_not_an_export_at_all"
        );
    }
}
