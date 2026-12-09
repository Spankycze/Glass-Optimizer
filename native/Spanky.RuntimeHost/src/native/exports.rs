use std::io;

use windows::Win32::Foundation::HMODULE;

use super::load::{missing, symbol};
use super::*;

/// Resolves one export or names it in the error, so a failed load says which
/// symbol the shipped DLL lacks.
pub(super) fn required<T: Copy>(module: HMODULE, name: &str) -> io::Result<T> {
    symbol::<T>(module, name).ok_or_else(|| missing(name))
}

pub(super) struct Interface {
    pub(super) version: NativeVersion,
    pub(super) should_run: ShouldRunInSession,
    pub(super) find_hid: FindHidController,
    pub(super) lianli_read: LianLiReadFanRpms,
    pub(super) shutdown_nvml: ShutdownNvml,
}

impl Interface {
    pub(super) fn load(module: HMODULE) -> io::Result<Self> {
        Ok(Self {
            version: required::<NativeVersion>(module, "spanky_native_version")?,
            should_run: required::<ShouldRunInSession>(
                module,
                "spanky_runtime_host_should_run_in_session",
            )?,
            find_hid: required::<FindHidController>(
                module,
                "spanky_find_hid_controller_path_utf8",
            )?,
            lianli_read: required::<LianLiReadFanRpms>(module, "spanky_lianli_read_fan_rpms")?,
            shutdown_nvml: required::<ShutdownNvml>(module, "spanky_shutdown_nvml")?,
        })
    }
}

pub(super) struct WatchdogExports {
    pub(super) should_restart: WatchdogShouldRestart,
    pub(super) periodic_due: WatchdogPeriodicWorkDue,
    pub(super) matches_start: WatchdogMatchesProcessStart,
    pub(super) heartbeat_fresh: WatchdogHeartbeatFresh,
}

impl WatchdogExports {
    pub(super) fn load(module: HMODULE) -> io::Result<Self> {
        Ok(Self {
            should_restart: required::<WatchdogShouldRestart>(
                module,
                "spanky_fan_watchdog_should_restart",
            )?,
            periodic_due: required::<WatchdogPeriodicWorkDue>(
                module,
                "spanky_fan_watchdog_periodic_work_due",
            )?,
            matches_start: required::<WatchdogMatchesProcessStart>(
                module,
                "spanky_fan_watchdog_matches_process_start",
            )?,
            heartbeat_fresh: required::<WatchdogHeartbeatFresh>(
                module,
                "spanky_fan_watchdog_heartbeat_timestamp_fresh",
            )?,
        })
    }
}

pub(super) struct FanExports {
    pub(super) curve: FanCurveInterpolate,
    pub(super) target: FanTargetTemperatureRpm,
    pub(super) ai_bias: AiFanBiasCompute,
    pub(super) ai_target: AiFanTargetStabilize,
    pub(super) ai_average: AiFanRpmAverage,
}

impl FanExports {
    pub(super) fn load(module: HMODULE) -> io::Result<Self> {
        Ok(Self {
            curve: required::<FanCurveInterpolate>(module, "spanky_fan_curve_interpolate")?,
            target: required::<FanTargetTemperatureRpm>(
                module,
                "spanky_fan_target_temperature_rpm",
            )?,
            ai_bias: required::<AiFanBiasCompute>(module, "spanky_ai_fan_bias_compute")?,
            ai_target: required::<AiFanTargetStabilize>(module, "spanky_ai_fan_target_stabilize")?,
            ai_average: required::<AiFanRpmAverage>(
                module,
                "spanky_ai_fan_rpm_try_average_active",
            )?,
        })
    }
}

pub(super) struct SmartExports {
    pub(super) tick: SmartTick,
    pub(super) adjust_target: SmartAdjustTarget,
    pub(super) confidence_telemetry: SmartConfidenceTelemetry,
    pub(super) confidence_stability: SmartConfidenceStability,
    pub(super) trend: SmartTrend,
    pub(super) direction: SmartDirection,
    pub(super) action: SmartAction,
    pub(super) log_due: SmartLogDue,
    pub(super) baseline_eligible: SmartBaselineEligible,
}

impl SmartExports {
    pub(super) fn load(module: HMODULE) -> io::Result<Self> {
        Ok(Self {
            tick: required::<SmartTick>(module, "spanky_ai_smart_tick")?,
            adjust_target: required::<SmartAdjustTarget>(module, "spanky_ai_smart_adjust_target")?,
            confidence_telemetry: required::<SmartConfidenceTelemetry>(
                module,
                "spanky_ai_smart_confidence_telemetry",
            )?,
            confidence_stability: required::<SmartConfidenceStability>(
                module,
                "spanky_ai_smart_confidence_stability",
            )?,
            trend: required::<SmartTrend>(module, "spanky_ai_smart_trend")?,
            direction: required::<SmartDirection>(module, "spanky_ai_smart_direction")?,
            action: required::<SmartAction>(module, "spanky_ai_smart_action")?,
            log_due: required::<SmartLogDue>(module, "spanky_ai_smart_log_due")?,
            baseline_eligible: required::<SmartBaselineEligible>(
                module,
                "spanky_ai_smart_baseline_eligible",
            )?,
        })
    }
}

pub(super) struct SmartLearningExports {
    pub(super) learn: SmartLearn,
    pub(super) model_update: SmartModelUpdate,
    pub(super) sanitize: SmartSanitize,
    pub(super) workload_key: SmartWorkloadKey,
    pub(super) average_rpm: SmartAverageRpm,
    pub(super) blocker: SmartBlocker,
    pub(super) persist_due: SmartPersistDue,
}

impl SmartLearningExports {
    pub(super) fn load(module: HMODULE) -> io::Result<Self> {
        Ok(Self {
            learn: required::<SmartLearn>(module, "spanky_ai_smart_learn")?,
            model_update: required::<SmartModelUpdate>(module, "spanky_ai_smart_model_update")?,
            sanitize: required::<SmartSanitize>(module, "spanky_ai_smart_sanitize")?,
            workload_key: required::<SmartWorkloadKey>(module, "spanky_ai_smart_workload_key")?,
            average_rpm: required::<SmartAverageRpm>(module, "spanky_ai_smart_average_rpm")?,
            blocker: required::<SmartBlocker>(module, "spanky_ai_smart_blocker")?,
            persist_due: required::<SmartPersistDue>(module, "spanky_ai_smart_persist_due")?,
        })
    }
}

pub(super) struct TaskExports {
    pub(super) register: RegisterTaskFromXml,
    pub(super) delete: DeleteTask,
    pub(super) state: GetTaskState,
    pub(super) xml: GetTaskXmlUtf16,
}

impl TaskExports {
    pub(super) fn load(module: HMODULE) -> io::Result<Self> {
        Ok(Self {
            register: required::<RegisterTaskFromXml>(module, "spanky_register_task_from_xml")?,
            delete: required::<DeleteTask>(module, "spanky_delete_task")?,
            state: required::<GetTaskState>(module, "spanky_get_task_state")?,
            xml: required::<GetTaskXmlUtf16>(module, "spanky_get_task_xml_utf16")?,
        })
    }
}
