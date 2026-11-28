use std::ffi::{c_void, CString};
use std::io;
use std::os::windows::ffi::OsStrExt;
use std::path::{Path, PathBuf};
use std::ptr::NonNull;

use windows::core::PCWSTR;
use windows::Win32::Foundation::{FreeLibrary, HANDLE, HMODULE};
use windows::Win32::System::LibraryLoader::{
    GetProcAddress, LoadLibraryExW, LOAD_LIBRARY_SEARCH_DEFAULT_DIRS,
    LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR,
};

pub(crate) mod power;
pub(crate) mod process;
mod smart;

pub(crate) use power::AiCpuLoadSource;
pub use power::AiWorkloadClass;

pub const MIN_ABI: u32 = 0x000D_6E00;
const MAX_CIM_TEXT: usize = 4 * 1024 * 1024;

type NativeVersion = unsafe extern "C" fn() -> u32;
type ShouldRunInSession = unsafe extern "C" fn(i32, i32, i32, i32) -> i32;
type FindHidController = unsafe extern "C" fn(u16, u16, *mut u8, usize) -> isize;
type LianLiReadFanRpms = unsafe extern "C" fn(isize, *mut i32, *mut u32, *mut u32) -> i32;
type ReadNvmlUtilization = unsafe extern "C" fn(*mut u32) -> i32;
type ReadNvmlTemperature = unsafe extern "C" fn(*mut u32) -> i32;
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
type CpuTelemetryCreate = unsafe extern "C" fn() -> isize;
type CpuTelemetryDestroy = unsafe extern "C" fn(isize);
type CpuTelemetryAdd =
    unsafe extern "C" fn(isize, u32, f32, u32, *const u16, u32, *const u16, u32) -> i32;
type RegisterTaskFromXml = unsafe extern "C" fn(*const u16, *const u16) -> i32;
type DeleteTask = unsafe extern "C" fn(*const u16) -> i32;
type GetTaskState = unsafe extern "C" fn(*const u16) -> i32;
type GetTaskXmlUtf16 = unsafe extern "C" fn(*const u16, *mut u8, usize, *mut i32) -> isize;

#[repr(C)]
struct RawCpuTelemetrySnapshot {
    celsius: f64,
    load_percent: f64,
    effective_clock_mhz: f64,
    package_power_w: f64,
    motherboard_temp_c: f64,
    has_temperature: u32,
    has_load: u32,
    has_power: u32,
    has_board: u32,
    temperature_sensor: *const u16,
    temperature_sensor_len: u32,
    cpu_name: *const u16,
    cpu_name_len: u32,
    motherboard_sensor: *const u16,
    motherboard_sensor_len: u32,
}

type CpuTelemetryBuild = unsafe extern "C" fn(isize, *mut RawCpuTelemetrySnapshot) -> i32;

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

#[derive(Clone, Debug)]
pub struct CpuTelemetrySnapshot {
    pub celsius: Option<f64>,
    pub load_percent: Option<f64>,
    pub effective_clock_mhz: Option<f64>,
    pub package_power_w: Option<f64>,
    pub motherboard_temp_c: Option<f64>,
    pub temperature_sensor: String,
    pub cpu_name: String,
    pub motherboard_sensor: Option<String>,
}

pub struct CpuTelemetryReducer {
    handle: isize,
    destroy: unsafe extern "C" fn(isize),
}

impl Drop for CpuTelemetryReducer {
    fn drop(&mut self) {
        if self.handle != 0 {
            // SAFETY: Handle vytvořil stejný NativeCore a tato instance jej uvolňuje právě jednou.
            unsafe { (self.destroy)(self.handle) };
        }
    }
}

pub struct NativeCore {
    _module: usize,
    version: u32,
    should_run: ShouldRunInSession,
    find_hid: FindHidController,
    lianli_read: LianLiReadFanRpms,
    nvml_utilization: ReadNvmlUtilization,
    nvml_temperature: ReadNvmlTemperature,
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
    cpu_telemetry_create: CpuTelemetryCreate,
    cpu_telemetry_destroy: CpuTelemetryDestroy,
    cpu_telemetry_add: CpuTelemetryAdd,
    cpu_telemetry_build: CpuTelemetryBuild,
    register_task_from_xml: RegisterTaskFromXml,
    delete_task: DeleteTask,
    get_task_state: GetTaskState,
    get_task_xml: GetTaskXmlUtf16,
    power: power::Functions,
    process: process::Functions,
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
        .map_err(|error| io::Error::from_raw_os_error(error.code().0))?;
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
            let nvml_utilization =
                symbol::<ReadNvmlUtilization>(module, "spanky_read_nvml_utilization")
                    .ok_or_else(|| missing("spanky_read_nvml_utilization"))?;
            let nvml_temperature =
                symbol::<ReadNvmlTemperature>(module, "spanky_read_nvml_temperature")
                    .ok_or_else(|| missing("spanky_read_nvml_temperature"))?;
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
            let cpu_telemetry_create =
                symbol::<CpuTelemetryCreate>(module, "spanky_cpu_telemetry_create")
                    .ok_or_else(|| missing("spanky_cpu_telemetry_create"))?;
            let cpu_telemetry_destroy =
                symbol::<CpuTelemetryDestroy>(module, "spanky_cpu_telemetry_destroy")
                    .ok_or_else(|| missing("spanky_cpu_telemetry_destroy"))?;
            let cpu_telemetry_add = symbol::<CpuTelemetryAdd>(module, "spanky_cpu_telemetry_add")
                .ok_or_else(|| missing("spanky_cpu_telemetry_add"))?;
            let cpu_telemetry_build =
                symbol::<CpuTelemetryBuild>(module, "spanky_cpu_telemetry_build")
                    .ok_or_else(|| missing("spanky_cpu_telemetry_build"))?;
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
                nvml_utilization,
                nvml_temperature,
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
                cpu_telemetry_create,
                cpu_telemetry_destroy,
                cpu_telemetry_add,
                cpu_telemetry_build,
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

    pub fn should_run_in_session(
        &self,
        session_id: i32,
        watchdog: bool,
        watchdog_loop: bool,
        hardware_bridge: bool,
    ) -> bool {
        // SAFETY: Signatura odpovídá stabilnímu C ABI exportu.
        let result = unsafe {
            (self.should_run)(
                session_id,
                i32::from(watchdog),
                i32::from(watchdog_loop),
                i32::from(hardware_bridge),
            )
        };
        result != 0
    }

    pub fn find_hid_controller_path(
        &self,
        vendor_id: u16,
        product_id: u16,
    ) -> io::Result<Option<String>> {
        read_utf8_snapshot(|buffer, capacity| unsafe {
            (self.find_hid)(vendor_id, product_id, buffer, capacity)
        })
        .map(|text| (!text.is_empty()).then_some(text))
    }

    pub fn lianli_read_fan_rpms(
        &self,
        handle: HANDLE,
        rpms: &mut [i32; 4],
    ) -> io::Result<LianLiReadResult> {
        let mut detail_a = 0_u32;
        let mut detail_b = 0_u32;
        // SAFETY: Handle vlastní volající a pole mají požadované délky.
        let stage = unsafe {
            (self.lianli_read)(
                handle.0 as isize,
                rpms.as_mut_ptr(),
                &mut detail_a,
                &mut detail_b,
            )
        };
        Ok(LianLiReadResult {
            stage,
            rpms: *rpms,
            detail_a,
            detail_b,
        })
    }

    pub fn read_nvml_utilization(&self) -> io::Result<Option<u32>> {
        let mut value = 0_u32;
        // SAFETY: Výstupní ukazatel směřuje na platnou místní proměnnou.
        let result = unsafe { (self.nvml_utilization)(&mut value) };
        Ok((result == 1).then_some(value))
    }

    pub fn read_nvml_temperature(&self) -> io::Result<Option<u32>> {
        let mut value = 0_u32;
        // SAFETY: Výstupní ukazatel směřuje na platnou místní proměnnou.
        let result = unsafe { (self.nvml_temperature)(&mut value) };
        Ok((result == 1).then_some(value))
    }

    pub fn shutdown_nvml(&self) {
        // SAFETY: Export nemá argumenty ani vlastněný prostředek.
        unsafe { (self.shutdown_nvml)() };
    }

    pub fn register_task_from_xml(&self, name: &str, xml: &str) -> i32 {
        let name = wide(name);
        let xml = wide(xml);
        // SAFETY: Oba null-terminated UTF-16 řetězce žijí po celé volání.
        unsafe { (self.register_task_from_xml)(name.as_ptr(), xml.as_ptr()) }
    }

    pub fn delete_task(&self, name: &str) -> i32 {
        let name = wide(name);
        // SAFETY: Řetězec je null-terminated UTF-16 a žije po celé volání.
        unsafe { (self.delete_task)(name.as_ptr()) }
    }

    pub fn get_task_state(&self, name: &str) -> Option<TaskState> {
        if name.trim().is_empty() {
            return None;
        }
        let name = wide(name);
        // SAFETY: Řetězec je null-terminated UTF-16 a žije po celé volání.
        let flags = unsafe { (self.get_task_state)(name.as_ptr()) };
        (flags >= 0).then_some(TaskState {
            registered: flags & 1 != 0,
            enabled: flags & 2 != 0,
        })
    }

    pub fn get_task_xml(&self, path: &str) -> TaskXmlRead {
        const INITIAL_CAPACITY: usize = 16 * 1024;
        const MAX_CAPACITY: usize = 1024 * 1024;
        if path.trim().is_empty() || path.encode_utf16().count() > 260 {
            return TaskXmlRead::NoVerdict;
        }
        let path = wide(path);
        let mut capacity = INITIAL_CAPACITY;
        for _ in 0..2 {
            let mut buffer = vec![0_u8; capacity];
            let mut status = 0_i32;
            // SAFETY: Cesta, buffer a status žijí po celé volání; kapacita je v bajtech.
            let written = unsafe {
                (self.get_task_xml)(path.as_ptr(), buffer.as_mut_ptr(), capacity, &mut status)
            };
            if status != 0 {
                return if is_missing_task_hresult(status) {
                    TaskXmlRead::Missing
                } else {
                    TaskXmlRead::Refused(status)
                };
            }
            if written < -1 {
                let required = written.unsigned_abs() as usize;
                if required > MAX_CAPACITY {
                    return TaskXmlRead::NoVerdict;
                }
                capacity = required;
                continue;
            }
            let Ok(length) = usize::try_from(written) else {
                return TaskXmlRead::NoVerdict;
            };
            if !length.is_multiple_of(2) || length > capacity {
                return TaskXmlRead::NoVerdict;
            }
            let units: Vec<u16> = buffer[..length]
                .as_chunks::<2>()
                .0
                .iter()
                .map(|pair| u16::from_le_bytes([pair[0], pair[1]]))
                .collect();
            return match String::from_utf16(&units) {
                Ok(xml) => TaskXmlRead::Found(xml),
                Err(_) => TaskXmlRead::NoVerdict,
            };
        }
        TaskXmlRead::NoVerdict
    }

    pub fn watchdog_should_restart(&self, heartbeat_fresh: bool) -> io::Result<bool> {
        // SAFETY: Export přebírá jedinou bool hodnotu.
        verdict(unsafe { (self.watchdog_should_restart)(u8::from(heartbeat_fresh)) })
    }

    pub fn watchdog_periodic_due(
        &self,
        last_utc: i64,
        now_utc: i64,
        interval_ticks: i64,
    ) -> io::Result<bool> {
        // SAFETY: Export přebírá tři hodnoty .NET ticků.
        verdict(unsafe { (self.watchdog_periodic_due)(last_utc, now_utc, interval_ticks) })
    }

    pub fn watchdog_matches_process_start(
        &self,
        started_utc: i64,
        heartbeat_utc: i64,
    ) -> io::Result<bool> {
        // SAFETY: Export přebírá dvě hodnoty .NET ticků.
        verdict(unsafe { (self.watchdog_matches_start)(started_utc, heartbeat_utc) })
    }

    pub fn watchdog_heartbeat_fresh(
        &self,
        written_utc: i64,
        now_utc: i64,
        max_age_ticks: i64,
    ) -> io::Result<bool> {
        // SAFETY: Export přebírá tři hodnoty .NET ticků.
        verdict(unsafe { (self.watchdog_heartbeat_fresh)(written_utc, now_utc, max_age_ticks) })
    }

    pub fn fan_curve_interpolate(&self, temperature: f64, points: [i32; 8], fallback: i32) -> i32 {
        // SAFETY: Export přebírá jen hodnoty a nemá ukazatele.
        unsafe {
            (self.fan_curve)(
                temperature,
                points[0],
                points[1],
                points[2],
                points[3],
                points[4],
                points[5],
                points[6],
                points[7],
                fallback,
            )
        }
    }

    pub fn fan_target_temperature_rpm(
        &self,
        current_rpm: i32,
        temperature: f64,
        target_c: i32,
        trend: f64,
    ) -> i32 {
        // SAFETY: Export přebírá jen hodnoty a nemá ukazatele.
        unsafe { (self.fan_target)(current_rpm, temperature, target_c, trend) }
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "Argumenty odpovídají ABI exportu ai_fan_bias."
    )]
    pub fn ai_fan_bias(
        &self,
        temperature: f64,
        predicted: f64,
        power: f64,
        load: f64,
        trend: f64,
        anomaly: f64,
        phase: &str,
        confidence: f64,
        workload: i32,
    ) -> i32 {
        let phase = wide(phase);
        // SAFETY: UTF-16 buffer žije po celé volání a délka je v UTF-16 jednotkách.
        unsafe {
            (self.ai_fan_bias)(
                temperature,
                predicted,
                power,
                load,
                trend,
                anomaly,
                phase.as_ptr(),
                phase.len() as u32,
                confidence,
                workload,
            )
        }
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "Argumenty odpovídají ABI exportu ai_fan_target."
    )]
    pub fn ai_fan_target(
        &self,
        current_rpm: i32,
        requested_rpm: i32,
        temperature: f64,
        predicted: f64,
        anomaly: f64,
        confidence: f64,
        workload: i32,
    ) -> i32 {
        // SAFETY: Export přebírá jen hodnoty a nemá ukazatele.
        unsafe {
            (self.ai_fan_target)(
                current_rpm,
                requested_rpm,
                temperature,
                predicted,
                anomaly,
                confidence,
                workload,
            )
        }
    }

    pub fn ai_fan_average_active(&self, rpms: &[i32]) -> io::Result<f64> {
        let mut average = 0_f64;
        // SAFETY: Slice žije po celé volání a výstupní ukazatel je platný.
        let result =
            unsafe { (self.ai_fan_average)(rpms.as_ptr(), rpms.len() as u32, &mut average) };
        if result == 1 {
            Ok(average)
        } else {
            Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "NativeCore rejected active fan RPM evidence",
            ))
        }
    }
}

impl Drop for NativeCore {
    fn drop(&mut self) {
        self.shutdown_nvml();
        // SAFETY: Handle je vlastněn touto instancí a exporty se po drop nepoužívají.
        let _ = unsafe { FreeLibrary(HMODULE(self._module as *mut c_void)) };
    }
}

fn read_utf8_snapshot(mut invoke: impl FnMut(*mut u8, usize) -> isize) -> io::Result<String> {
    let mut capacity = 16 * 1024_usize;
    let mut buffer = vec![0_u8; capacity];
    let written = invoke(buffer.as_mut_ptr(), capacity);
    if written >= 0 {
        let written = written as usize;
        if written > capacity {
            return Err(invalid_snapshot());
        }
        return decode_utf8(&buffer[..written]);
    }
    let required = invoke(std::ptr::null_mut(), 0);
    if required >= 0 || required == -1 {
        return Err(io::Error::new(
            io::ErrorKind::NotFound,
            "NativeCore snapshot unavailable",
        ));
    }
    capacity = required.unsigned_abs();
    if capacity == 0 {
        return Ok(String::new());
    }
    if capacity > MAX_CIM_TEXT {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            "NativeCore snapshot exceeds the RuntimeHost limit",
        ));
    }
    buffer.resize(capacity, 0);
    let written = invoke(buffer.as_mut_ptr(), capacity);
    if written < 0 || written as usize > capacity {
        return Err(invalid_snapshot());
    }
    decode_utf8(&buffer[..written as usize])
}

fn decode_utf8(bytes: &[u8]) -> io::Result<String> {
    String::from_utf8(bytes.to_vec()).map_err(|_| {
        io::Error::new(
            io::ErrorKind::InvalidData,
            "NativeCore snapshot is not UTF-8",
        )
    })
}

fn is_missing_task_hresult(value: i32) -> bool {
    const FILE_NOT_FOUND: i32 = 0x8007_0002_u32 as i32;
    const PATH_NOT_FOUND: i32 = 0x8007_0003_u32 as i32;
    const TASK_NOT_FOUND: i32 = 0x8004_130F_u32 as i32;
    matches!(value, FILE_NOT_FOUND | PATH_NOT_FOUND | TASK_NOT_FOUND)
}

fn verdict(value: i32) -> io::Result<bool> {
    match value {
        0 => Ok(false),
        1 => Ok(true),
        _ => Err(io::Error::new(
            io::ErrorKind::InvalidData,
            format!("NativeCore policy returned invalid verdict {value}"),
        )),
    }
}

fn missing(name: &str) -> io::Error {
    io::Error::new(
        io::ErrorKind::NotFound,
        format!("missing NativeCore export {name}"),
    )
}

fn invalid_snapshot() -> io::Error {
    io::Error::new(
        io::ErrorKind::InvalidData,
        "NativeCore snapshot changed during read",
    )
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

fn symbol<T: Copy>(module: HMODULE, name: &str) -> Option<T> {
    let name = CString::new(name).ok()?;
    let proc = unsafe { GetProcAddress(module, windows::core::PCSTR(name.as_ptr().cast())) };
    let proc = NonNull::new(proc? as *mut c_void)?;
    // SAFETY: GetProcAddress vrátil platnou adres exportu daného jména; T je
    // v tomto modulu deklarovaný funkční ukazatel stejné velikosti.
    Some(unsafe { std::mem::transmute_copy(&proc) })
}

fn wide(value: &str) -> Vec<u16> {
    value.encode_utf16().chain(Some(0)).collect()
}
