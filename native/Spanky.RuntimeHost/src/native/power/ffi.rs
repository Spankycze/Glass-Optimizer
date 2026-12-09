//! NativeCore power export table: the raw function pointers, their lookup and
//! the ABI errors every wrapper reports when a symbol is missing.

use std::io;

use windows::Win32::Foundation::HMODULE;

use crate::adaptive_power_types::{PowerGuid, PowerModeInput, PowerModeState};
use crate::native::{missing, symbol};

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
pub(super) type StabilizerDestroy = unsafe extern "C" fn(isize);
pub(super) type StabilizerUpdateDistinct = unsafe extern "C" fn(
    isize,
    i32,
    i64,
    *mut crate::adaptive_power_types::WorkloadStabilizerSnapshot,
) -> i32;
pub(super) type StabilizerReset = unsafe extern "C" fn(isize) -> i32;
type ClassifyWorkload = unsafe extern "C" fn(u8, u8, *const u16, *const u16, f64, f64) -> i32;
type CpuLoadSelect = unsafe extern "C" fn(f64, f64, u8, *mut f64, *mut u8) -> i32;
type CpuLoadSmooth = unsafe extern "C" fn(f64, f64, u8, u8, u8) -> f64;
type CpuLoadValid = unsafe extern "C" fn(f64) -> i32;
type KnownGame = unsafe extern "C" fn(*const u16, u32) -> i32;
type LastInputTick = unsafe extern "C" fn(*mut u32) -> i32;
type InputIdleConfirmed = unsafe extern "C" fn(u32, u32, f64) -> i32;
type SystemPowerStatus = unsafe extern "C" fn(*mut u8) -> i32;
type CpuArchitecture = unsafe extern "C" fn(*const u16, *const u16, *mut u8, usize) -> isize;

pub(in crate::native) struct Functions {
    pub(super) status_write_due: StatusWriteDue,
    pub(super) status_reuse: StatusReuse,
    pub(super) choose_mode: ChooseMode,
    pub(super) mode_values: ModeValues,
    pub(super) ownership_original: OwnershipOriginal,
    pub(super) observed_mode_commit: ObservedModeCommit,
    pub(super) mutation_due: MutationDue,
    pub(super) refresh_due: RefreshDue,
    pub(super) wall_clock_due: WallClockDue,
    pub(super) get_active_scheme: GetActiveScheme,
    pub(super) get_active_scheme_name: GetActiveSchemeName,
    pub(super) set_active_scheme: SetActiveScheme,
    pub(super) scheme_snapshot: SchemeSnapshot,
    pub(super) read_ac_value: ReadAcValue,
    pub(super) write_ac_value: WriteAcValue,
    pub(super) read_foreground: ReadForeground,
    pub(super) adaptive_idle: AdaptiveIdle,
    pub(super) scan_interval: ScanInterval,
    pub(super) cpu_window_seconds: CpuWindowSeconds,
    pub(super) cpu_window_comparable: CpuWindowComparable,
    pub(super) same_foreground: SameForeground,
    pub(super) can_reuse: CanReuse,
    pub(super) comparable_counter: ComparableCounter,
    pub(super) foreground_coverage: ForegroundCoverage,
    pub(super) try_percent: TryPercent,
    pub(super) stabilizer_create: StabilizerCreate,
    pub(super) stabilizer_destroy: StabilizerDestroy,
    pub(super) stabilizer_update_distinct: StabilizerUpdateDistinct,
    pub(super) stabilizer_reset: StabilizerReset,
    pub(super) classify_workload: ClassifyWorkload,
    pub(super) cpu_load_select: CpuLoadSelect,
    pub(super) cpu_load_smooth: CpuLoadSmooth,
    pub(super) cpu_load_valid: CpuLoadValid,
    pub(super) known_game: KnownGame,
    pub(super) last_input_tick: LastInputTick,
    pub(super) input_idle_confirmed: InputIdleConfirmed,
    pub(super) system_power_status: SystemPowerStatus,
    pub(super) cpu_architecture: CpuArchitecture,
}

impl Functions {
    pub(in crate::native) fn load(module: HMODULE) -> io::Result<Self> {
        Ok(Self {
            status_write_due: symbol(module, "spanky_ai_power_status_write_due")
                .ok_or_else(|| missing("spanky_ai_power_status_write_due"))?,
            status_reuse: symbol(module, "spanky_ai_power_status_reuse")
                .ok_or_else(|| missing("spanky_ai_power_status_reuse"))?,
            choose_mode: symbol(module, "spanky_ai_power_choose_mode")
                .ok_or_else(|| missing("spanky_ai_power_choose_mode"))?,
            mode_values: symbol(module, "spanky_ai_power_mode_values")
                .ok_or_else(|| missing("spanky_ai_power_mode_values"))?,
            ownership_original: symbol(module, "spanky_ai_power_ownership_original")
                .ok_or_else(|| missing("spanky_ai_power_ownership_original"))?,
            observed_mode_commit: symbol(module, "spanky_ai_power_observed_mode_commit")
                .ok_or_else(|| missing("spanky_ai_power_observed_mode_commit"))?,
            mutation_due: symbol(module, "spanky_ai_power_mutation_due")
                .ok_or_else(|| missing("spanky_ai_power_mutation_due"))?,
            refresh_due: symbol(module, "spanky_ai_power_refresh_due")
                .ok_or_else(|| missing("spanky_ai_power_refresh_due"))?,
            wall_clock_due: symbol(module, "spanky_ai_power_wall_clock_due")
                .ok_or_else(|| missing("spanky_ai_power_wall_clock_due"))?,
            get_active_scheme: symbol(module, "spanky_get_active_power_scheme")
                .ok_or_else(|| missing("spanky_get_active_power_scheme"))?,
            get_active_scheme_name: symbol(module, "spanky_get_active_power_scheme_name_utf8")
                .ok_or_else(|| missing("spanky_get_active_power_scheme_name_utf8"))?,
            set_active_scheme: symbol(module, "spanky_set_active_power_scheme")
                .ok_or_else(|| missing("spanky_set_active_power_scheme"))?,
            scheme_snapshot: symbol(module, "spanky_get_power_scheme_snapshot_utf8")
                .ok_or_else(|| missing("spanky_get_power_scheme_snapshot_utf8"))?,
            read_ac_value: symbol(module, "spanky_read_ac_power_value_index")
                .ok_or_else(|| missing("spanky_read_ac_power_value_index"))?,
            write_ac_value: symbol(module, "spanky_write_ac_power_value_index")
                .ok_or_else(|| missing("spanky_write_ac_power_value_index"))?,
            read_foreground: symbol(module, "spanky_try_read_foreground_window_identity")
                .ok_or_else(|| missing("spanky_try_read_foreground_window_identity"))?,
            adaptive_idle: symbol(module, "spanky_ai_adaptive_idle_is_real")
                .ok_or_else(|| missing("spanky_ai_adaptive_idle_is_real"))?,
            scan_interval: symbol(module, "spanky_ai_scan_interval_seconds")
                .ok_or_else(|| missing("spanky_ai_scan_interval_seconds"))?,
            cpu_window_seconds: symbol(module, "spanky_ai_scan_cpu_window_seconds")
                .ok_or_else(|| missing("spanky_ai_scan_cpu_window_seconds"))?,
            cpu_window_comparable: symbol(module, "spanky_ai_scan_cpu_window_comparable")
                .ok_or_else(|| missing("spanky_ai_scan_cpu_window_comparable"))?,
            same_foreground: symbol(module, "spanky_ai_scan_same_foreground")
                .ok_or_else(|| missing("spanky_ai_scan_same_foreground"))?,
            can_reuse: symbol(module, "spanky_ai_scan_can_reuse")
                .ok_or_else(|| missing("spanky_ai_scan_can_reuse"))?,
            comparable_counter: symbol(module, "spanky_ai_process_cpu_has_comparable_counter")
                .ok_or_else(|| missing("spanky_ai_process_cpu_has_comparable_counter"))?,
            foreground_coverage: symbol(
                module,
                "spanky_ai_process_cpu_has_representative_foreground_coverage",
            )
            .ok_or_else(|| {
                missing("spanky_ai_process_cpu_has_representative_foreground_coverage")
            })?,
            try_percent: symbol(module, "spanky_ai_process_cpu_try_percent")
                .ok_or_else(|| missing("spanky_ai_process_cpu_try_percent"))?,
            stabilizer_create: symbol(module, "spanky_ai_workload_stabilizer_create")
                .ok_or_else(|| missing("spanky_ai_workload_stabilizer_create"))?,
            stabilizer_destroy: symbol(module, "spanky_ai_workload_stabilizer_destroy")
                .ok_or_else(|| missing("spanky_ai_workload_stabilizer_destroy"))?,
            stabilizer_update_distinct: symbol(
                module,
                "spanky_ai_workload_stabilizer_update_distinct",
            )
            .ok_or_else(|| missing("spanky_ai_workload_stabilizer_update_distinct"))?,
            stabilizer_reset: symbol(module, "spanky_ai_workload_stabilizer_reset")
                .ok_or_else(|| missing("spanky_ai_workload_stabilizer_reset"))?,
            classify_workload: symbol(module, "spanky_ai_classify_workload")
                .ok_or_else(|| missing("spanky_ai_classify_workload"))?,
            cpu_load_select: symbol(module, "spanky_ai_cpu_load_try_select")
                .ok_or_else(|| missing("spanky_ai_cpu_load_try_select"))?,
            cpu_load_smooth: symbol(module, "spanky_ai_cpu_load_smooth")
                .ok_or_else(|| missing("spanky_ai_cpu_load_smooth"))?,
            cpu_load_valid: symbol(module, "spanky_ai_cpu_load_is_valid")
                .ok_or_else(|| missing("spanky_ai_cpu_load_is_valid"))?,
            known_game: symbol(module, "spanky_ai_known_game")
                .ok_or_else(|| missing("spanky_ai_known_game"))?,
            last_input_tick: symbol(module, "spanky_try_read_last_input_tick")
                .ok_or_else(|| missing("spanky_try_read_last_input_tick"))?,
            input_idle_confirmed: symbol(module, "spanky_ai_input_idle_is_confirmed")
                .ok_or_else(|| missing("spanky_ai_input_idle_is_confirmed"))?,
            system_power_status: symbol(module, "spanky_try_read_system_power_status")
                .ok_or_else(|| missing("spanky_try_read_system_power_status"))?,
            cpu_architecture: symbol(module, "spanky_read_cpu_architecture_utf8")
                .ok_or_else(|| missing("spanky_read_cpu_architecture_utf8"))?,
        })
    }
}
