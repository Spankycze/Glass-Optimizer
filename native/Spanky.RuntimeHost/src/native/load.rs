//! The loaded Spanky.NativeCore module: export resolution, ABI gate and the
//! handle lifetime shared by every wrapper.

use std::ffi::c_void;
use std::io;
use std::os::windows::ffi::OsStrExt;
use std::path::{Path, PathBuf};

use windows::core::PCWSTR;
use windows::Win32::Foundation::{FreeLibrary, HMODULE};
use windows::Win32::System::LibraryLoader::{
    LoadLibraryExW, LOAD_LIBRARY_SEARCH_DEFAULT_DIRS, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR,
};

use super::exports::{missing, symbol, MIN_ABI};
use super::smart::{SmartBaseline, SmartInput, SmartOutput, SmartState};
use super::{power, process};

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

pub struct NativeCore {
    pub(super) _module: usize,
    pub(super) version: u32,
    pub(super) should_run: ShouldRunInSession,
    pub(super) find_hid: FindHidController,
    pub(super) lianli_read: LianLiReadFanRpms,
    pub(super) shutdown_nvml: ShutdownNvml,
    pub(super) watchdog_should_restart: WatchdogShouldRestart,
    pub(super) watchdog_periodic_due: WatchdogPeriodicWorkDue,
    pub(super) watchdog_matches_start: WatchdogMatchesProcessStart,
    pub(super) watchdog_heartbeat_fresh: WatchdogHeartbeatFresh,
    pub(super) fan_curve: FanCurveInterpolate,
    pub(super) fan_target: FanTargetTemperatureRpm,
    pub(super) ai_fan_bias: AiFanBiasCompute,
    pub(super) ai_fan_target: AiFanTargetStabilize,
    pub(super) ai_fan_average: AiFanRpmAverage,
    pub(super) smart_tick: SmartTick,
    pub(super) smart_adjust_target: SmartAdjustTarget,
    pub(super) smart_confidence_telemetry: SmartConfidenceTelemetry,
    pub(super) smart_confidence_stability: SmartConfidenceStability,
    pub(super) smart_trend: SmartTrend,
    pub(super) smart_direction: SmartDirection,
    pub(super) smart_action: SmartAction,
    pub(super) smart_log_due: SmartLogDue,
    pub(super) smart_baseline_eligible: SmartBaselineEligible,
    pub(super) smart_learn: SmartLearn,
    pub(super) smart_model_update: SmartModelUpdate,
    pub(super) smart_sanitize: SmartSanitize,
    pub(super) smart_workload_key: SmartWorkloadKey,
    pub(super) smart_average_rpm: SmartAverageRpm,
    pub(super) smart_blocker: SmartBlocker,
    pub(super) smart_persist_due: SmartPersistDue,
    pub(super) register_task_from_xml: RegisterTaskFromXml,
    pub(super) delete_task: DeleteTask,
    pub(super) get_task_state: GetTaskState,
    pub(super) get_task_xml: GetTaskXmlUtf16,
    pub(super) power: power::Functions,
    pub(super) process: process::Functions,
}

impl NativeCore {
    pub fn load() -> io::Result<Self> {
        Self::load_from(&native_core_path()?)
    }

    pub fn load_from(path: &Path) -> io::Result<Self> {
        let wide: Vec<u16> = path.as_os_str().encode_wide().chain(Some(0)).collect();
        // SAFETY: Cesta je null-terminated UTF-16 a příznaky omezují vyhledávání.
        let module = unsafe {
            LoadLibraryExW(
                PCWSTR(wide.as_ptr()),
                None,
                LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_DEFAULT_DIRS,
            )
        }
        .map_err(crate::win32_error::io_error)?;
        let loaded = (|| {
            let version = symbol::<NativeVersion>(module, "spanky_native_version")
                .ok_or_else(|| missing("spanky_native_version"))?;
            let should_run =
                symbol::<ShouldRunInSession>(module, "spanky_runtime_host_should_run_in_session")
                    .ok_or_else(|| missing("spanky_runtime_host_should_run_in_session"))?;
            let find_hid =
                symbol::<FindHidController>(module, "spanky_find_hid_controller_path_utf8")
                    .ok_or_else(|| missing("spanky_find_hid_controller_path_utf8"))?;
            let lianli_read = symbol::<LianLiReadFanRpms>(module, "spanky_lianli_read_fan_rpms")
                .ok_or_else(|| missing("spanky_lianli_read_fan_rpms"))?;
            let shutdown_nvml = symbol::<ShutdownNvml>(module, "spanky_shutdown_nvml")
                .ok_or_else(|| missing("spanky_shutdown_nvml"))?;
            let watchdog_should_restart =
                symbol::<WatchdogShouldRestart>(module, "spanky_fan_watchdog_should_restart")
                    .ok_or_else(|| missing("spanky_fan_watchdog_should_restart"))?;
            let watchdog_periodic_due =
                symbol::<WatchdogPeriodicWorkDue>(module, "spanky_fan_watchdog_periodic_work_due")
                    .ok_or_else(|| missing("spanky_fan_watchdog_periodic_work_due"))?;
            let watchdog_matches_start = symbol::<WatchdogMatchesProcessStart>(
                module,
                "spanky_fan_watchdog_matches_process_start",
            )
            .ok_or_else(|| missing("spanky_fan_watchdog_matches_process_start"))?;
            let watchdog_heartbeat_fresh = symbol::<WatchdogHeartbeatFresh>(
                module,
                "spanky_fan_watchdog_heartbeat_timestamp_fresh",
            )
            .ok_or_else(|| missing("spanky_fan_watchdog_heartbeat_timestamp_fresh"))?;
            let fan_curve = symbol::<FanCurveInterpolate>(module, "spanky_fan_curve_interpolate")
                .ok_or_else(|| missing("spanky_fan_curve_interpolate"))?;
            let fan_target =
                symbol::<FanTargetTemperatureRpm>(module, "spanky_fan_target_temperature_rpm")
                    .ok_or_else(|| missing("spanky_fan_target_temperature_rpm"))?;
            let ai_fan_bias = symbol::<AiFanBiasCompute>(module, "spanky_ai_fan_bias_compute")
                .ok_or_else(|| missing("spanky_ai_fan_bias_compute"))?;
            let ai_fan_target =
                symbol::<AiFanTargetStabilize>(module, "spanky_ai_fan_target_stabilize")
                    .ok_or_else(|| missing("spanky_ai_fan_target_stabilize"))?;
            let ai_fan_average =
                symbol::<AiFanRpmAverage>(module, "spanky_ai_fan_rpm_try_average_active")
                    .ok_or_else(|| missing("spanky_ai_fan_rpm_try_average_active"))?;
            let smart_tick = symbol::<SmartTick>(module, "spanky_ai_smart_tick")
                .ok_or_else(|| missing("spanky_ai_smart_tick"))?;
            let smart_adjust_target =
                symbol::<SmartAdjustTarget>(module, "spanky_ai_smart_adjust_target")
                    .ok_or_else(|| missing("spanky_ai_smart_adjust_target"))?;
            let smart_confidence_telemetry =
                symbol::<SmartConfidenceTelemetry>(module, "spanky_ai_smart_confidence_telemetry")
                    .ok_or_else(|| missing("spanky_ai_smart_confidence_telemetry"))?;
            let smart_confidence_stability =
                symbol::<SmartConfidenceStability>(module, "spanky_ai_smart_confidence_stability")
                    .ok_or_else(|| missing("spanky_ai_smart_confidence_stability"))?;
            let smart_trend = symbol::<SmartTrend>(module, "spanky_ai_smart_trend")
                .ok_or_else(|| missing("spanky_ai_smart_trend"))?;
            let smart_direction = symbol::<SmartDirection>(module, "spanky_ai_smart_direction")
                .ok_or_else(|| missing("spanky_ai_smart_direction"))?;
            let smart_action = symbol::<SmartAction>(module, "spanky_ai_smart_action")
                .ok_or_else(|| missing("spanky_ai_smart_action"))?;
            let smart_log_due = symbol::<SmartLogDue>(module, "spanky_ai_smart_log_due")
                .ok_or_else(|| missing("spanky_ai_smart_log_due"))?;
            let smart_baseline_eligible =
                symbol::<SmartBaselineEligible>(module, "spanky_ai_smart_baseline_eligible")
                    .ok_or_else(|| missing("spanky_ai_smart_baseline_eligible"))?;
            let smart_learn = symbol::<SmartLearn>(module, "spanky_ai_smart_learn")
                .ok_or_else(|| missing("spanky_ai_smart_learn"))?;
            let smart_model_update =
                symbol::<SmartModelUpdate>(module, "spanky_ai_smart_model_update")
                    .ok_or_else(|| missing("spanky_ai_smart_model_update"))?;
            let smart_sanitize = symbol::<SmartSanitize>(module, "spanky_ai_smart_sanitize")
                .ok_or_else(|| missing("spanky_ai_smart_sanitize"))?;
            let smart_workload_key =
                symbol::<SmartWorkloadKey>(module, "spanky_ai_smart_workload_key")
                    .ok_or_else(|| missing("spanky_ai_smart_workload_key"))?;
            let smart_average_rpm =
                symbol::<SmartAverageRpm>(module, "spanky_ai_smart_average_rpm")
                    .ok_or_else(|| missing("spanky_ai_smart_average_rpm"))?;
            let smart_blocker = symbol::<SmartBlocker>(module, "spanky_ai_smart_blocker")
                .ok_or_else(|| missing("spanky_ai_smart_blocker"))?;
            let smart_persist_due =
                symbol::<SmartPersistDue>(module, "spanky_ai_smart_persist_due")
                    .ok_or_else(|| missing("spanky_ai_smart_persist_due"))?;
            let register_task_from_xml =
                symbol::<RegisterTaskFromXml>(module, "spanky_register_task_from_xml")
                    .ok_or_else(|| missing("spanky_register_task_from_xml"))?;
            let delete_task = symbol::<DeleteTask>(module, "spanky_delete_task")
                .ok_or_else(|| missing("spanky_delete_task"))?;
            let get_task_state = symbol::<GetTaskState>(module, "spanky_get_task_state")
                .ok_or_else(|| missing("spanky_get_task_state"))?;
            let get_task_xml = symbol::<GetTaskXmlUtf16>(module, "spanky_get_task_xml_utf16")
                .ok_or_else(|| missing("spanky_get_task_xml_utf16"))?;
            // SAFETY: Export nevrací chybu a nemá argumenty.
            let version = unsafe { version() };
            if version < MIN_ABI {
                return Err(io::Error::new(
                    io::ErrorKind::Unsupported,
                    format!("NativeCore ABI 0x{version:08X} is below 0x{MIN_ABI:08X}"),
                ));
            }
            Ok(Self {
                _module: module.0 as usize,
                version,
                should_run,
                find_hid,
                lianli_read,
                shutdown_nvml,
                watchdog_should_restart,
                watchdog_periodic_due,
                watchdog_matches_start,
                watchdog_heartbeat_fresh,
                fan_curve,
                fan_target,
                ai_fan_bias,
                ai_fan_target,
                ai_fan_average,
                smart_tick,
                smart_adjust_target,
                smart_confidence_telemetry,
                smart_confidence_stability,
                smart_trend,
                smart_direction,
                smart_action,
                smart_log_due,
                smart_baseline_eligible,
                smart_learn,
                smart_model_update,
                smart_sanitize,
                smart_workload_key,
                smart_average_rpm,
                smart_blocker,
                smart_persist_due,
                register_task_from_xml,
                delete_task,
                get_task_state,
                get_task_xml,
                power: power::Functions::load(module)?,
                process: process::Functions::load(module)?,
            })
        })();
        if loaded.is_err() {
            // SAFETY: Module byl načten a vlastní se teprve úspěšnému výsledku.
            let _ = unsafe { FreeLibrary(module) };
        }
        loaded
    }

    pub fn version(&self) -> u32 {
        self.version
    }

    pub fn create_process_cpu_history(&self) -> io::Result<process::ProcessCpuHistory> {
        process::ProcessCpuHistory::create(self.process.clone())
    }

    pub(crate) fn export<T: Copy>(&self, name: &str) -> io::Result<T> {
        symbol::<T>(
            HMODULE(self._module as *mut c_void),
            &format!("spanky_{name}"),
        )
        .ok_or_else(|| missing(&format!("spanky_{name}")))
    }
}

impl Drop for NativeCore {
    fn drop(&mut self) {
        self.shutdown_nvml();
        // SAFETY: Handle je vlastněn touto instancí a exporty se po drop nepoužívají.
        let _ = unsafe { FreeLibrary(HMODULE(self._module as *mut c_void)) };
    }
}

fn native_core_path() -> io::Result<PathBuf> {
    if let Some(path) = std::env::var_os("SPANKY_NATIVE_CORE_PATH") {
        return Ok(PathBuf::from(path));
    }
    let executable = std::env::current_exe()?;
    let parent = executable.parent().ok_or_else(|| {
        io::Error::new(io::ErrorKind::NotFound, "RuntimeHost executable directory")
    })?;
    Ok(parent.join("Spanky.NativeCore.dll"))
}
