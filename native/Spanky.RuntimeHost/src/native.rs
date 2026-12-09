mod exports;
mod fan;
mod hardware;
mod load;
mod policy;
mod snapshot;
mod tasks;
mod watchdog;

pub(crate) mod power;
pub(crate) mod process;
mod smart;

pub(crate) use power::AiCpuLoadSource;
pub use power::AiWorkloadClass;

pub const MIN_ABI: u32 = 0x000D_6E00;

type NativeVersion = unsafe extern "C" fn() -> u32;
type ShouldRunInSession = unsafe extern "C" fn(i32, i32, i32, i32) -> i32;
type FindHidController = unsafe extern "C" fn(u16, u16, *mut u8, usize) -> isize;
type LianLiReadFanRpms = unsafe extern "C" fn(isize, *mut i32, *mut u32, *mut u32) -> i32;
type ShutdownNvml = unsafe extern "C" fn();
type WatchdogShouldRestart = unsafe extern "C" fn(u8) -> i32;
type WatchdogPeriodicWorkDue = unsafe extern "C" fn(i64, i64, i64) -> i32;
type WatchdogMatchesProcessStart = unsafe extern "C" fn(i64, i64) -> i32;
type WatchdogHeartbeatFresh = unsafe extern "C" fn(i64, i64, i64) -> i32;
type FanCurveInterpolate =
    unsafe extern "C" fn(f64, i32, i32, i32, i32, i32, i32, i32, i32, i32) -> i32;
type FanTargetTemperatureRpm = unsafe extern "C" fn(i32, f64, i32, f64) -> i32;
type AiFanBiasCompute =
    unsafe extern "C" fn(f64, f64, f64, f64, f64, f64, *const u16, u32, f64, i32) -> i32;
type AiFanTargetStabilize = unsafe extern "C" fn(i32, i32, f64, f64, f64, f64, i32) -> i32;
type AiFanRpmAverage = unsafe extern "C" fn(*const i32, u32, *mut f64) -> i32;
type SmartTick = unsafe extern "C" fn(
    *mut SmartState,
    *const SmartInput,
    *mut SmartOutput,
    u32,
    u32,
    u32,
    *const u16,
    i32,
) -> i32;
type SmartAdjustTarget = unsafe extern "C" fn(i32, i32, i32, f64, i32) -> i32;
type SmartConfidenceTelemetry = unsafe extern "C" fn(f64, i32, i32, i32, i32) -> f64;
type SmartConfidenceStability = unsafe extern "C" fn(f64, i32, i32) -> f64;
type SmartTrend = unsafe extern "C" fn(f64, f64) -> f64;
type SmartDirection = unsafe extern "C" fn(f64) -> i32;
type SmartAction = unsafe extern "C" fn(f64, i32, i32, i32, f64, i32, i32, i32, i64, i64) -> i32;
type SmartLogDue = unsafe extern "C" fn(*const u16, i32, *const u16, i32, i64, i64) -> i32;
type SmartBaselineEligible = unsafe extern "C" fn(i32, i64, i64) -> i32;
type SmartLearn =
    unsafe extern "C" fn(*const SmartBaseline, i32, *const SmartBaseline, *mut SmartBaseline);
type SmartModelUpdate =
    unsafe extern "C" fn(*mut SmartBaseline, *mut SmartBaseline, i32, *const SmartBaseline);
type SmartSanitize = unsafe extern "C" fn(*mut SmartBaseline, i32, i32, i64) -> i32;
type SmartWorkloadKey = unsafe extern "C" fn(*const u16, i32) -> i32;
type SmartAverageRpm = unsafe extern "C" fn(*const i32, i32) -> f64;
type SmartBlocker = unsafe extern "C" fn(*const u16, i32, *mut f64) -> i32;
type SmartPersistDue = unsafe extern "C" fn(i32, i64, i64, i32, i64, i32) -> i32;
type RegisterTaskFromXml = unsafe extern "C" fn(*const u16, *const u16) -> i32;
type DeleteTask = unsafe extern "C" fn(*const u16) -> i32;
type GetTaskState = unsafe extern "C" fn(*const u16) -> i32;
type GetTaskXmlUtf16 = unsafe extern "C" fn(*const u16, *mut u8, usize, *mut i32) -> isize;

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub struct LianLiReadResult {
    pub stage: i32,
    pub rpms: [i32; 4],
    pub detail_a: u32,
    pub detail_b: u32,
}

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub struct TaskState {
    pub registered: bool,
    pub enabled: bool,
}

#[derive(Clone, Debug, Eq, PartialEq)]
pub enum TaskXmlRead {
    Found(String),
    Missing,
    Refused(i32),
    NoVerdict,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct SmartBaseline {
    pub temp: f64,
    pub power: f64,
    pub load: f64,
    pub rpm: f64,
    pub clock: f64,
    pub updated: i64,
    pub samples: i32,
    pub reserved: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct SmartState {
    pub previous_temp: f64,
    pub trend: f64,
    pub anomaly: f64,
    pub previous_ticks: i64,
    pub anomaly_ticks: i64,
    pub confidence_ticks: i64,
    pub previous_present: i32,
    pub anomaly_votes: i32,
    pub confidence_workload: i32,
    pub stable_samples: i32,
    pub previous_kind: i32,
    pub anomaly_kind: i32,
    pub confidence_kind: i32,
    pub reserved: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct SmartInput {
    pub baseline: SmartBaseline,
    pub now: i64,
    pub last_model_ticks: i64,
    pub temp: f64,
    pub power: f64,
    pub clock: f64,
    pub load: f64,
    pub rpm: f64,
    pub target: i32,
    pub workload: i32,
    pub last_model_workload: i32,
    pub enabled: i32,
    pub hid: i32,
    pub game: i32,
    pub idle: i32,
    pub reserved: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct SmartOutput {
    pub temp: f64,
    pub power: f64,
    pub clock: f64,
    pub load: f64,
    pub trend: f64,
    pub anomaly: f64,
    pub confidence: f64,
    pub predicted: f64,
    pub rounded_anomaly: f64,
    pub rounded_confidence: f64,
    pub rounded_predicted: f64,
    pub temperature_available: i32,
    pub phase: i32,
    pub mode: i32,
    pub bias: i32,
    pub performance: i32,
    pub idle: i32,
    pub learn: i32,
    pub reserved: i32,
}

// x64 SequentialLayout z RustNativeCore.SmartRuntime.cs; porušení zamítne loader.
const _: () = assert!(std::mem::size_of::<SmartBaseline>() == 56);
const _: () = assert!(std::mem::size_of::<SmartState>() == 80);
const _: () = assert!(std::mem::size_of::<SmartInput>() == 144);
const _: () = assert!(std::mem::size_of::<SmartOutput>() == 120);

pub struct NativeCore {
    _module: usize,
    version: u32,
    should_run: ShouldRunInSession,
    find_hid: FindHidController,
    lianli_read: LianLiReadFanRpms,
    shutdown_nvml: ShutdownNvml,
    watchdog_should_restart: WatchdogShouldRestart,
    watchdog_periodic_due: WatchdogPeriodicWorkDue,
    watchdog_matches_start: WatchdogMatchesProcessStart,
    watchdog_heartbeat_fresh: WatchdogHeartbeatFresh,
    fan_curve: FanCurveInterpolate,
    fan_target: FanTargetTemperatureRpm,
    ai_fan_bias: AiFanBiasCompute,
    ai_fan_target: AiFanTargetStabilize,
    ai_fan_average: AiFanRpmAverage,
    smart_tick: SmartTick,
    smart_adjust_target: SmartAdjustTarget,
    smart_confidence_telemetry: SmartConfidenceTelemetry,
    smart_confidence_stability: SmartConfidenceStability,
    smart_trend: SmartTrend,
    smart_direction: SmartDirection,
    smart_action: SmartAction,
    smart_log_due: SmartLogDue,
    smart_baseline_eligible: SmartBaselineEligible,
    smart_learn: SmartLearn,
    smart_model_update: SmartModelUpdate,
    smart_sanitize: SmartSanitize,
    smart_workload_key: SmartWorkloadKey,
    smart_average_rpm: SmartAverageRpm,
    smart_blocker: SmartBlocker,
    smart_persist_due: SmartPersistDue,
    register_task_from_xml: RegisterTaskFromXml,
    delete_task: DeleteTask,
    get_task_state: GetTaskState,
    get_task_xml: GetTaskXmlUtf16,
    power: power::Functions,
    process: process::Functions,
}

#[cfg(test)]
mod tests;
