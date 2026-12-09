use crate::native::NativeCore;

pub(super) type CpuLoadValid = unsafe extern "C" fn(f64) -> i32;
pub(super) type ReadPhysicalMemory = unsafe extern "C" fn(*mut u64, *mut u64) -> i32;
pub(super) type ReadLogicalCpuPeak = unsafe extern "C" fn(*mut u8, usize, *mut f64) -> usize;
pub(super) type ReadDiskPdh = unsafe extern "C" fn(*mut f64, *mut f64) -> i32;
pub(super) type DisposePdh = unsafe extern "C" fn();
pub(super) type LogicalCoreNextStreak = unsafe extern "C" fn(i32, f64, f64) -> i32;
pub(super) type SmoothnessEvaluate =
    unsafe extern "C" fn(f64, f64, f64, u8, u8, f64, i32, u8, f64, i32, i32) -> i32;
pub(super) type DiskLatencyPressure = unsafe extern "C" fn(u8, u8, f64, u8, f64) -> i32;
pub(super) type SampleGapResetRequired = unsafe extern "C" fn(i64) -> i32;
pub(super) type RecoveryAllowsExperiment = unsafe extern "C" fn(i32, i64, i64, i64) -> i32;
pub(super) type RecoveryRemainingSeconds = unsafe extern "C" fn(i32, i64, i64, i64) -> i32;
pub(super) type SmoothnessFresh = unsafe extern "C" fn(i64, u8, i64, u8, i64) -> i32;
pub(super) type DangerousAfterApplying = unsafe extern "C" fn(
    u8,
    i64,
    u8,
    f64,
    f64,
    f64,
    *const u16,
    u8,
    f64,
    u8,
    f64,
    i32,
    u8,
    f64,
    i64,
    u8,
) -> i32;

#[derive(Clone, Copy)]
pub(super) struct SmoothnessExports {
    pub(super) cpu_load_valid: CpuLoadValid,
    pub(super) read_physical_memory: ReadPhysicalMemory,
    pub(super) read_logical_cpu_peak: ReadLogicalCpuPeak,
    pub(super) read_disk_pdh: ReadDiskPdh,
    pub(super) logical_core_next_streak: LogicalCoreNextStreak,
    pub(super) evaluate: SmoothnessEvaluate,
    pub(super) disk_latency_pressure: DiskLatencyPressure,
    pub(super) sample_gap_reset_required: SampleGapResetRequired,
    pub(super) recovery_allows_experiment: RecoveryAllowsExperiment,
    pub(super) recovery_remaining_seconds: RecoveryRemainingSeconds,
    pub(super) fresh: SmoothnessFresh,
    pub(super) dangerous_after_applying: DangerousAfterApplying,
}

impl SmoothnessExports {
    pub(super) fn load(native: &NativeCore) -> Option<Self> {
        Some(Self {
            cpu_load_valid: native.export("ai_cpu_load_is_valid").ok()?,
            read_physical_memory: native.export("try_read_physical_memory").ok()?,
            read_logical_cpu_peak: native.export("try_read_logical_cpu_peak").ok()?,
            read_disk_pdh: native.export("try_read_disk_pdh").ok()?,
            logical_core_next_streak: native.export("ai_logical_core_next_streak").ok()?,
            evaluate: native.export("ai_smoothness_evaluate").ok()?,
            disk_latency_pressure: native.export("ai_smoothness_disk_latency_pressure").ok()?,
            sample_gap_reset_required: native
                .export("ai_smoothness_sample_gap_reset_required")
                .ok()?,
            recovery_allows_experiment: native
                .export("ai_smoothness_recovery_allows_experiment")
                .ok()?,
            recovery_remaining_seconds: native
                .export("ai_smoothness_recovery_remaining_seconds")
                .ok()?,
            fresh: native.export("smoothness_fresh").ok()?,
            dangerous_after_applying: native.export("ai_dangerous_after_applying").ok()?,
        })
    }
}
