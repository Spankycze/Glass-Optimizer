use std::io;


use crate::adaptive_power_types::{EppApproval, PerformanceSample, SavedEppState};

use crate::native::{NativeCore, MIN_ABI};

use crate::time::TICKS_PER_SECOND;


use super::*;


#[derive(Clone, Copy)]
pub(crate) struct Functions {
    pub(crate) sample_cpu: SampleCpu,
    pub(crate) process_cpu: ProcessCpu,
    pub(crate) sample_coverage: SampleCoverage,
    pub(crate) sample_cpu_comparable: SampleCpuComparable,
    pub(crate) used_memory: UsedMemory,
    pub(crate) sample_temperature: SampleTemperature,
    pub(crate) reason_text: ReasonText,
    pub(crate) fixed_work: FixedWork,
    pub(crate) read_physical_memory: ReadPhysicalMemory,
    pub(crate) read_system_times: ReadSystemTimes,
    pub(crate) read_foreground: ReadForeground,
    pub(crate) read_system_identity: ReadSystemIdentity,
    pub(crate) history_create: HistoryCreate,
    pub(crate) history_destroy: HistoryDestroy,
    pub(crate) history_snapshot: HistorySnapshot,
    pub(crate) history_commit: HistoryCommit,
    pub(crate) accumulator_create: OpaqueCreate,
    pub(crate) accumulator_destroy: OpaqueDestroy,
    pub(crate) accumulator_reset: AccumulatorReset,
    pub(crate) accumulator_add: AccumulatorAdd,
    pub(crate) accumulator_total: AccumulatorTotal,
    pub(crate) candidate_query: CandidateQuery,
    pub(crate) denied_create: OpaqueCreate,
    pub(crate) denied_destroy: OpaqueDestroy,
    pub(crate) denied_begin: DeniedBegin,
    pub(crate) denied_probe: DeniedProbe,
    pub(crate) denied_confirm: DeniedConfirm,
    pub(crate) performance_sample_blocker: PerformanceSampleBlocker,
    pub(crate) performance_window_blocker: PerformanceWindowBlocker,
    pub(crate) performance_window_median: PerformanceWindowMedian,
    pub(crate) performance_compare: PerformanceCompare,
    pub(crate) epp_preflight: EppPreflight,
    pub(crate) epp_opportunity_timing: EppOpportunityTiming,
    pub(crate) epp_preflight_deadline: EppPreflightDeadline,
    pub(crate) epp_preflight_delay: EppPreflightDelay,
    pub(crate) epp_opportunity: EppOpportunity,
    pub(crate) epp_evidence: EppEvidence,
    pub(crate) epp_timing: EppTiming,
    pub(crate) epp_activate: EppActivate,
    pub(crate) epp_thermal: EppThermal,
    pub(crate) epp_time: EppTime,
    pub(crate) epp_early_abort: EppEarlyAbort,
    pub(crate) epp_approval: EppApprovalCheck,
    pub(crate) epp_identity: EppIdentity,
    pub(crate) epp_foreground_comparable: EppForegroundComparable,
    pub(crate) epp_window_can_retry: EppWindowCanRetry,
}

mod part1;
mod part2;
