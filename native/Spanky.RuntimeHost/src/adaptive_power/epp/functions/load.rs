use std::io;

use crate::native::{NativeCore, MIN_ABI};

use super::{
    AccumulatorAdd, AccumulatorReset, AccumulatorTotal, CandidateQuery, DeniedBegin, DeniedConfirm,
    DeniedProbe, EppActivate, EppApprovalCheck, EppEarlyAbort, EppEvidence,
    EppForegroundComparable, EppIdentity, EppOpportunity, EppOpportunityTiming, EppPreflight,
    EppPreflightDeadline, EppPreflightDelay, EppThermal, EppTime, EppTiming, EppWindowCanRetry,
    FixedWork, Functions, HistoryCommit, HistoryCreate, HistoryDestroy, HistorySnapshot,
    OpaqueCreate, OpaqueDestroy, PerformanceCompare, PerformanceSampleBlocker,
    PerformanceWindowBlocker, PerformanceWindowMedian, ProcessCpu, ReadForeground,
    ReadPhysicalMemory, ReadSystemIdentity, ReadSystemTimes, ReasonText, SampleCoverage, SampleCpu,
    SampleCpuComparable, SampleTemperature, UsedMemory,
};

impl Functions {
    pub(crate) fn load(core: &NativeCore) -> io::Result<Self> {
        if core.version() < MIN_ABI {
            return Err(io::Error::new(
                io::ErrorKind::Unsupported,
                "NativeCore nepodporuje minimální EPP ABI",
            ));
        }
        macro_rules! export {
            ($kind:ty, $name:literal) => {
                core.export::<$kind>($name)?
            };
        }
        Ok(Self {
            sample_cpu: export!(SampleCpu, "ai_sample_cpu"),
            process_cpu: export!(ProcessCpu, "ai_process_cpu"),
            sample_coverage: export!(SampleCoverage, "ai_sample_coverage"),
            sample_cpu_comparable: export!(SampleCpuComparable, "ai_sample_cpu_comparable"),
            used_memory: export!(UsedMemory, "ai_sample_used_memory_mb"),
            sample_temperature: export!(SampleTemperature, "ai_sample_temperature"),
            reason_text: export!(ReasonText, "ai_reason_text"),
            fixed_work: export!(FixedWork, "ai_fixed_work"),
            read_physical_memory: export!(ReadPhysicalMemory, "try_read_physical_memory"),
            read_system_times: export!(ReadSystemTimes, "try_read_system_times"),
            read_foreground: export!(ReadForeground, "try_read_foreground_window_identity"),
            read_system_identity: export!(ReadSystemIdentity, "get_system_identity_utf8"),
            history_create: export!(HistoryCreate, "process_cpu_history_create"),
            history_destroy: export!(HistoryDestroy, "process_cpu_history_destroy"),
            history_snapshot: export!(HistorySnapshot, "get_process_cpu_history_snapshot_utf8"),
            history_commit: export!(HistoryCommit, "process_cpu_history_commit"),
            accumulator_create: export!(OpaqueCreate, "ai_accumulator_create"),
            accumulator_destroy: export!(OpaqueDestroy, "ai_accumulator_destroy"),
            accumulator_reset: export!(AccumulatorReset, "ai_accumulator_reset"),
            accumulator_add: export!(AccumulatorAdd, "ai_accumulator_add"),
            accumulator_total: export!(AccumulatorTotal, "ai_accumulator_total"),
            candidate_query: export!(CandidateQuery, "ai_candidate_query"),
            denied_create: export!(OpaqueCreate, "ai_cpu_denied_create"),
            denied_destroy: export!(OpaqueDestroy, "ai_cpu_denied_destroy"),
            denied_begin: export!(DeniedBegin, "ai_cpu_denied_begin_cycle"),
            denied_probe: export!(DeniedProbe, "ai_cpu_denied_probe_skip"),
            denied_confirm: export!(DeniedConfirm, "ai_cpu_denied_confirm_skip"),
            performance_sample_blocker: export!(
                PerformanceSampleBlocker,
                "ai_performance_sample_blocker"
            ),
            performance_window_blocker: export!(
                PerformanceWindowBlocker,
                "ai_performance_window_blocker"
            ),
            performance_window_median: export!(
                PerformanceWindowMedian,
                "ai_performance_window_median"
            ),
            performance_compare: export!(PerformanceCompare, "ai_performance_compare"),
            epp_preflight: export!(EppPreflight, "ai_epp_preflight"),
            epp_opportunity_timing: export!(EppOpportunityTiming, "ai_epp_opportunity_timing"),
            epp_preflight_deadline: export!(EppPreflightDeadline, "ai_epp_preflight_deadline"),
            epp_preflight_delay: export!(EppPreflightDelay, "ai_epp_preflight_delay"),
            epp_opportunity: export!(EppOpportunity, "ai_epp_opportunity"),
            epp_evidence: export!(EppEvidence, "ai_epp_evidence"),
            epp_timing: export!(EppTiming, "ai_epp_timing"),
            epp_activate: export!(EppActivate, "ai_epp_activate"),
            epp_thermal: export!(EppThermal, "ai_epp_thermal"),
            epp_time: export!(EppTime, "ai_epp_time"),
            epp_early_abort: export!(EppEarlyAbort, "ai_epp_early_abort"),
            epp_approval: export!(EppApprovalCheck, "ai_epp_approval"),
            epp_identity: export!(EppIdentity, "ai_epp_identity"),
            epp_foreground_comparable: export!(
                EppForegroundComparable,
                "ai_epp_foreground_is_comparable"
            ),
            epp_window_can_retry: export!(EppWindowCanRetry, "ai_epp_window_can_retry"),
        })
    }
}
