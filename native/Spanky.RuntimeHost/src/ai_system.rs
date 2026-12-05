use std::collections::{HashMap, HashSet};
use std::fs::{self, File, OpenOptions};
use std::io::{self, Write};
use std::os::windows::fs::OpenOptionsExt;
use std::path::{Component, Path, PathBuf};
use std::sync::Arc;
use std::time::{Duration, Instant};

use windows::core::PCWSTR;
use windows::Win32::Foundation::ERROR_SUCCESS;
use windows::Win32::System::Registry::{
    RegCloseKey, RegOpenKeyExW, RegQueryValueExW, RegSetValueExW, HKEY, HKEY_LOCAL_MACHINE,
    KEY_QUERY_VALUE, KEY_SET_VALUE, KEY_WOW64_64KEY, REG_DWORD, REG_SAM_FLAGS, REG_VALUE_TYPE,
};

use crate::ai_system_types::{
    self, AiSystemActionHistoryEntry, AiSystemRuntimeHealth, AiSystemRuntimeItemState,
    MAX_ACTION_HISTORY,
};
use crate::cancel::{CancellationToken, WaitOutcome};
use crate::native::{NativeCore, MIN_ABI};
use crate::paths;
use crate::time::DotNetDateTime;

pub use crate::ai_system_types::AiSystemRuntimeConfig;

const SERVICE_ALLOWLIST: &[&str] = &[
    "DiagTrack",
    "MapsBroker",
    "Fax",
    "RetailDemo",
    "RemoteRegistry",
    "WMPNetworkSvc",
    "diagnosticshub.standardcollector.service",
    "AJRouter",
    "Wecsvc",
    "WalletService",
    "WerSvc",
    "TrkWks",
    "wisvc",
    "dmwappushservice",
    "PhoneSvc",
    "SEMgrSvc",
    "SharedRealitySvc",
    "DPS",
    "WdiSystemHost",
    "WdiServiceHost",
    "ADPSvc",
    "InventorySvc",
    "GraphicsPerfSvc",
    "SNMPTrap",
    "SmsRouter",
    "AxInstSV",
    "pla",
    "EntAppSvc",
    "SensorDataService",
    "SensorService",
    "SensrSvc",
];

const DRIVER_ALLOWLIST: &[&str] = &[
    "Beep", "flpydisk", "sfloppy", "parport", "parvdm", "Changer", "sermouse", "Serial", "fdc",
    "serenum",
];

const TASK_ALLOWLIST: &[&str] = &[
    r"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser",
    r"\Microsoft\Windows\Application Experience\ProgramDataUpdater",
    r"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator",
    r"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip",
    r"\Microsoft\Windows\Feedback\Siuf\DmClient",
    r"\Microsoft\Windows\Feedback\Siuf\DmClientOnScenarioDownload",
    r"\Microsoft\Windows\Maps\MapsToastTask",
    r"\Microsoft\Windows\Maps\MapsUpdateTask",
    r"\Microsoft\Windows\Application Experience\PcaPatchDbTask",
    r"\Microsoft\Windows\Application Experience\StartupAppTask",
    r"\Microsoft\Windows\Customer Experience Improvement Program\KernelCeipTask",
    r"\Microsoft\Windows\Customer Experience Improvement Program\BthSQM",
    r"\Microsoft\Windows\Windows Error Reporting\QueueReporting",
    r"\Microsoft\Windows\PerformanceTrace\ShowFeedbackToast",
    r"\Microsoft\Windows\Application Experience\AitAgent",
    r"\Microsoft\Windows\Customer Experience Improvement Program\Uploader",
    r"\Microsoft\Windows\Maintenance\WinSAT",
    r"\Microsoft\Windows\Customer Experience Improvement Program\HypervisorFlightingTask",
    r"\Microsoft\Windows\Application Experience\MareBackup",
    r"\Microsoft\Windows\Customer Experience Improvement Program\Sqm-Tasks",
    r"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser Exp",
    r"\Microsoft\Windows\Shell\ThemesSyncedImageDownload",
    r"\Microsoft\Windows\Power Efficiency Diagnostics\AnalyzeSystem",
    r"\Microsoft\Windows\Flighting\FeatureConfig\UsageDataReporting",
    r"\Microsoft\Windows\Flighting\FeatureConfig\BootstrapUsageDataReporting",
    r"\Microsoft\Windows\Flighting\FeatureConfig\UsageDataFlushing",
    r"\Microsoft\Windows\Flighting\FeatureConfig\UsageDataReceiver",
    r"\Microsoft\Windows\Flighting\FeatureConfig\GovernedFeatureUsageProcessing",
];

const CRITICAL_SERVICES: &[&str] = &[
    "RpcSs",
    "DcomLaunch",
    "RpcEptMapper",
    "PlugPlay",
    "Power",
    "EventLog",
    "Schedule",
    "Winmgmt",
    "W32Time",
    "Dhcp",
    "Dnscache",
    "NlaSvc",
    "Netman",
    "LanmanWorkstation",
    "LanmanServer",
    "BFE",
    "MpsSvc",
    "WinDefend",
    "WdNisSvc",
    "SecurityHealthService",
    "CryptSvc",
    "TrustedInstaller",
    "wuauserv",
    "UsoSvc",
    "BITS",
    "DoSvc",
    "msiserver",
    "AudioSrv",
    "AudioEndpointBuilder",
    "MMCSS",
    "StorSvc",
    "stornvme",
    "disk",
    "partmgr",
    "USBHUB3",
    "usbhub",
    "HidServ",
    "PawnIO",
];

const CRITICAL_FRAGMENTS: &[&str] = &[
    "rpc",
    "storage",
    "stor",
    "disk",
    "nvme",
    "usb",
    "hid",
    "network",
    "defender",
    "security",
    "firewall",
    "update",
    "installer",
    "crypt",
    "eventlog",
    "audio",
];

const CLOUD_DISABLED: &str =
    "Google Drive cloud sync je v Rust RuntimeHost explicitně vypnutá (fail-closed)";
const SEARCH_DISABLED: &str =
    "Windows Search automatizace není v Rust RuntimeHost podporována (fail-closed)";
const MAX_QUIET_LOAD: f64 = 18.0;
const QUIET_LOAD_EXIT_MAX: f64 = 24.0;
const QUIET_LOAD_HARD_EXIT: f64 = 35.0;
const QUIET_ENTER_VOTES: u8 = 2;
const HIGH_LOAD_EXIT_VOTES: u8 = 2;
const POST_GAME_QUIET_HOLD: Duration = Duration::from_secs(45);
const HEALTH_HEARTBEAT_INTERVAL: Duration = Duration::from_secs(60);
const HEALTH_LOAD_DEADBAND_PP: f64 = 1.5;
const MIN_BASELINE_SAMPLE_GAP: Duration = Duration::from_secs(10);
const MIN_TRIAL_SAMPLE_GAP_SECONDS: i64 = 15;
const DISCOVERY_RECHECK_INTERVAL: Duration = Duration::from_secs(15);
const TRANSIENT_BLOCK_COOLDOWN_SECONDS: i64 = 20 * 60;
const REPEATED_TRANSIENT_BLOCK_COOLDOWN_SECONDS: i64 = 45 * 60;
const STRUCTURAL_BLOCK_COOLDOWN_SECONDS: i64 = 120 * 60;
const MIN_RAM_BENEFIT_MIB: f64 = 16.0;
const MAX_DISCOVERY_PROBES_PER_TICK: usize = 8;
const REQUIRED_SAMPLES: i32 = 3;
const MAX_PHASE_SECONDS: i64 = 30 * 60;
const MAX_SAMPLE_SILENCE_SECONDS: i64 = 5 * 60;
const PASSIVE_OBSERVATION_INTERVAL: Duration = Duration::from_secs(10 * 60);
const SERVICE_STOP_TIMEOUT: Duration = Duration::from_secs(5);
const DRIVER_MAX_HOLD_SECONDS: i64 = 24 * 60 * 60;
const KIND_UTC: u8 = 1;

// Read-only optional Windows feature catalog mirroring `AiOptionalWindowsFeatureCatalog`.
// Gathering long-idle samples here does NOT grant service-stop permissions.
const OPTIONAL_FEATURES: &[(&str, &str)] = &[
    ("Spooler", "Tiskárny"),
    ("PrintNotify", "Tiskárny"),
    ("StiSvc", "Skenery"),
    ("WiaRpc", "Skenery"),
    ("FrameServer", "Kamery"),
    ("WlanSvc", "Bezdrátová zařízení"),
    ("bthserv", "Bezdrátová zařízení"),
    ("BTAGService", "Bezdrátová zařízení"),
    ("BthAvctpSvc", "Bezdrátová zařízení"),
    ("WFDSConMgrSvc", "Bezdrátová zařízení"),
    ("lfsvc", "Poloha"),
    ("tzautoupdate", "Poloha"),
    ("SCardSvr", "Chytré karty"),
    ("ScDeviceEnum", "Chytré karty"),
    ("CertPropSvc", "Chytré karty"),
    ("TermService", "Vzdálený přístup"),
    ("UmRdpService", "Vzdálený přístup"),
    ("SessionEnv", "Vzdálený přístup"),
    ("RemoteAccess", "Vzdálený přístup"),
    ("RasMan", "Vzdálený přístup"),
    ("SSDPSRV", "Zjišťování a sdílení"),
    ("upnphost", "Zjišťování a sdílení"),
    ("FDResPub", "Zjišťování a sdílení"),
    ("fdPHost", "Zjišťování a sdílení"),
    ("SharedAccess", "Zjišťování a sdílení"),
    ("icssvc", "Zjišťování a sdílení"),
    ("WebClient", "Zjišťování a sdílení"),
    ("WbioSrvc", "Biometrika"),
    ("TabletInputService", "Zadávání"),
    ("TextInputManagementService", "Zadávání"),
    ("WpcMonSvc", "Rodičovská kontrola"),
    ("CscService", "Offline data"),
    ("WorkFoldersSvc", "Offline data"),
    ("PeerDistSvc", "Offline data"),
    ("EntAppSvc", "Podnikové funkce"),
    ("AppVClient", "Podnikové funkce"),
    ("CDPSvc", "Synchronizace"),
    ("DeviceAssociationService", "Synchronizace"),
    ("PushToInstall", "Synchronizace"),
    ("WpnService", "Aplikace a prostředí"),
    ("WSearch", "Aplikace a prostředí"),
    ("SysMain", "Aplikace a prostředí"),
    ("PcaSvc", "Aplikace a prostředí"),
    ("Themes", "Aplikace a prostředí"),
    ("DusmSvc", "Aplikace a prostředí"),
    ("XboxGipSvc", "Xbox a hry"),
    ("XblAuthManager", "Xbox a hry"),
    ("XblGameSave", "Xbox a hry"),
    ("XboxNetApiSvc", "Xbox a hry"),
    ("ADPSvc", "Diagnostika a telemetrie"),
    ("InventorySvc", "Diagnostika a telemetrie"),
    ("diagsvc", "Diagnostika a telemetrie"),
    ("GraphicsPerfSvc", "Diagnostika a telemetrie"),
    ("PerfHost", "Diagnostika a telemetrie"),
    ("pla", "Diagnostika a telemetrie"),
    ("AppReadiness", "Aplikace a prostředí"),
    ("AxInstSV", "Aplikace a prostředí"),
    ("LxpSvc", "Aplikace a prostředí"),
    ("DsSvc", "Synchronizace"),
    ("DmEnrollmentSvc", "Podnikové funkce"),
    ("fhsvc", "Zálohování a obnova"),
    ("SDRSVC", "Zálohování a obnova"),
    ("FrameServerMonitor", "Kamery"),
    ("PrintDeviceConfigurationService", "Tiskárny"),
    ("PrintScanBrokerService", "Tisk a skenování"),
    ("midisrv", "Multimédia"),
    ("QWAVE", "Multimédia"),
    ("SensorDataService", "Senzory"),
    ("SensorService", "Senzory"),
    ("SensrSvc", "Senzory"),
    ("DisplayEnhancementService", "Displej"),
    ("NaturalAuthentication", "Biometrika"),
    ("DevQueryBroker", "Další periferie"),
    ("lltdsvc", "Zjišťování a sdílení"),
    ("SmsRouter", "Telefon a zprávy"),
    ("autotimesvc", "Telefon a zprávy"),
    ("SNMPTrap", "Správa a monitoring"),
    ("RasAuto", "Vzdálený přístup"),
    ("SstpSvc", "Vzdálený přístup"),
    ("DeviceInstall", "Další periferie"),
    ("NcdAutoSetup", "Další periferie"),
];

// Both processes publish the same `Blocked` health field from the same journal,
// so the host must hide read-only optional-feature inventory exactly like the
// managed `AiOptionalFeatureSummaryPolicy.CountsAsBlocked` rule (backed by
// `spanky_ai_counts_as_blocked`) does; otherwise the panel reports every
// inventory row as a veto and contradicts its own list.
fn is_passive_observation(item: &AiSystemRuntimeItemState) -> bool {
    item.feature_observation_samples > 0
        && !item.managed
        && !item.sleeping
        && item.rollbacks == 0
        && item.verification_samples == 0
        && item.kind == "service"
        && item.last_action == "none"
        && item.blocked_reason.starts_with("Sledování [")
}
const TASK_MIN_NEXT_RUN_SECONDS: i64 = 30 * 60;
const TASK_MIN_LAST_RUN_AGE_SECONDS: i64 = 2 * 60 * 60;

#[derive(Clone, Debug)]
pub struct AiSystemTickInput {
    pub config: Option<AiSystemRuntimeConfig>,
    pub cpu_load_percent: f64,
    pub game_active: bool,
    pub real_idle: bool,
    pub smoothness_allows_experiment: bool,
    pub scheduler_allows_priority_trial: bool,
    pub available_ram_mib: Option<f64>,
}

#[derive(Clone, Copy, Debug)]
struct Baseline {
    started: Instant,
    last_sample: Instant,
    last_probe: Instant,
    samples: i32,
    total: f64,
    minimum: f64,
    maximum: f64,
}

impl Baseline {
    fn new() -> Self {
        let now = Instant::now();
        Self {
            started: now,
            last_sample: now,
            last_probe: now,
            samples: 0,
            total: 0.0,
            minimum: f64::INFINITY,
            maximum: f64::NEG_INFINITY,
        }
    }

    fn is_stale(&self) -> bool {
        self.last_sample.elapsed() > Duration::from_secs(MAX_SAMPLE_SILENCE_SECONDS as u64)
    }

    fn sample_due(&self) -> bool {
        self.samples == 0 || self.last_sample.elapsed() >= MIN_BASELINE_SAMPLE_GAP
    }

    fn probe_due(&self) -> bool {
        self.last_probe.elapsed() >= DISCOVERY_RECHECK_INTERVAL
    }

    fn mark_probed(&mut self) {
        self.last_probe = Instant::now();
    }

    fn add(&mut self, load: f64) {
        self.last_sample = Instant::now();
        self.samples = self.samples.saturating_add(1);
        self.total += load;
        self.minimum = self.minimum.min(load);
        self.maximum = self.maximum.max(load);
    }

    fn mean(&self) -> f64 {
        self.total / self.samples as f64
    }
}

/// Hysterézní brána tichého okna: zabraňuje flappingu/thrashingu kolem 18 % CPU
/// i okamžitému spouštění nových experimentů při krátkém alt-tabu ze hry.
#[derive(Clone, Copy, Debug, Default)]
struct SafeWindowGate {
    quiet_active: bool,
    quiet_enter_votes: u8,
    high_load_exit_votes: u8,
    was_game_active: bool,
    last_game_ended_at: Option<Instant>,
}

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
struct SafeWindowVerdict {
    allow_managed_continue: bool,
    allow_new_discovery: bool,
}

impl SafeWindowGate {
    fn evaluate_at(
        &mut self,
        enabled: bool,
        self_optimization_enabled: bool,
        cpu_load_percent: f64,
        game_active: bool,
        smoothness_allows_experiment: bool,
        now: Instant,
    ) -> SafeWindowVerdict {
        if game_active {
            self.was_game_active = true;
            self.quiet_active = false;
            self.quiet_enter_votes = 0;
            self.high_load_exit_votes = 0;
            return SafeWindowVerdict {
                allow_managed_continue: false,
                allow_new_discovery: false,
            };
        }
        if self.was_game_active {
            self.was_game_active = false;
            self.last_game_ended_at = Some(now);
        }

        if !enabled
            || !self_optimization_enabled
            || !smoothness_allows_experiment
            || !cpu_load_percent.is_finite()
            || !(0.0..=100.0).contains(&cpu_load_percent)
        {
            self.quiet_active = false;
            self.quiet_enter_votes = 0;
            self.high_load_exit_votes = 0;
            return SafeWindowVerdict {
                allow_managed_continue: false,
                allow_new_discovery: false,
            };
        }

        let in_post_game_hold = self
            .last_game_ended_at
            .is_some_and(|ended| now.saturating_duration_since(ended) < POST_GAME_QUIET_HOLD);

        if cpu_load_percent <= MAX_QUIET_LOAD {
            self.high_load_exit_votes = 0;
            self.quiet_enter_votes = self
                .quiet_enter_votes
                .saturating_add(1)
                .min(QUIET_ENTER_VOTES);
            if self.quiet_enter_votes >= QUIET_ENTER_VOTES {
                self.quiet_active = true;
            }
            return SafeWindowVerdict {
                allow_managed_continue: true,
                allow_new_discovery: self.quiet_active && !in_post_game_hold,
            };
        }

        if cpu_load_percent >= QUIET_LOAD_HARD_EXIT {
            self.quiet_active = false;
            self.quiet_enter_votes = 0;
            self.high_load_exit_votes = HIGH_LOAD_EXIT_VOTES;
            return SafeWindowVerdict {
                allow_managed_continue: false,
                allow_new_discovery: false,
            };
        }

        if cpu_load_percent > QUIET_LOAD_EXIT_MAX {
            self.quiet_enter_votes = 0;
            self.high_load_exit_votes = self
                .high_load_exit_votes
                .saturating_add(1)
                .min(HIGH_LOAD_EXIT_VOTES);
            if self.high_load_exit_votes >= HIGH_LOAD_EXIT_VOTES {
                self.quiet_active = false;
            }
            return SafeWindowVerdict {
                allow_managed_continue: self.quiet_active,
                allow_new_discovery: false,
            };
        }

        // Hysterézní pásmo (MAX_QUIET_LOAD..=QUIET_LOAD_EXIT_MAX):
        // nové discovery se nespouští, ale rozběhnutý experiment neflappuje.
        self.quiet_enter_votes = 0;
        self.high_load_exit_votes = 0;
        SafeWindowVerdict {
            allow_managed_continue: self.quiet_active,
            allow_new_discovery: false,
        }
    }
}

#[derive(Clone, Debug, Eq, PartialEq)]
struct AiSystemHealthFingerprint {
    enabled: bool,
    services_enabled: bool,
    scheduled_tasks_enabled: bool,
    optional_devices_enabled: bool,
    managed: i32,
    sleeping: i32,
    blocked: i32,
    restored: i32,
    service_managed: i32,
    task_managed: i32,
    device_managed: i32,
    active_verified_optimizations: i32,
    recent_verified_wins: i32,
    last_action: String,
    last_error: String,
    last_game_active: bool,
    last_real_idle: bool,
    latest_verified_target: String,
    latest_verified_at_ticks: Option<i64>,
}

impl AiSystemHealthFingerprint {
    fn from_health(health: &AiSystemRuntimeHealth) -> Self {
        Self {
            enabled: health.enabled,
            services_enabled: health.services_enabled,
            scheduled_tasks_enabled: health.scheduled_tasks_enabled,
            optional_devices_enabled: health.optional_devices_enabled,
            managed: health.managed,
            sleeping: health.sleeping,
            blocked: health.blocked,
            restored: health.restored,
            service_managed: health.service_managed,
            task_managed: health.task_managed,
            device_managed: health.device_managed,
            active_verified_optimizations: health.active_verified_optimizations,
            recent_verified_wins: health.recent_verified_wins,
            last_action: health.last_action.clone(),
            last_error: health.last_error.clone(),
            last_game_active: health.last_game_active,
            last_real_idle: health.last_real_idle,
            latest_verified_target: health.latest_verified_target.clone(),
            latest_verified_at_ticks: health.latest_verified_at_utc.map(DotNetDateTime::ticks),
        }
    }
}

fn round_load_tenth(value: f64) -> f64 {
    if !value.is_finite() {
        return 0.0;
    }
    ((value.clamp(0.0, 100.0) * 10.0).round_ties_even()) / 10.0
}

fn is_structural_block_reason(reason: &str) -> bool {
    let lower = reason.to_ascii_lowercase();
    [
        "denylist",
        "není registrovaný",
        "neexistuje",
        "cannot find the file",
        "cannot find the path",
        "system cannot find",
        "nemá podporovaný",
        "nemá kernel driver",
        "imagepath není přímo",
        "servicedll není přímo",
        "nepodporovaný image host",
        "nepodporovaný start",
        "nepředvídatelný nebo neznámý trigger",
        "nemá právě jednu triggers",
        "nemá povolený předvídatelný trigger",
        "nepodporuje bezpečné zastavení",
        "dependenty",
        "připojené zařízení",
        "kořen xml není task",
        "os error 2",
        "os error 3",
        "os error 1060",
    ]
    .iter()
    .any(|pattern| lower.contains(pattern))
}

fn unsupported_config_error(config: &AiSystemRuntimeConfig) -> String {
    if config.cloud_sync_enabled {
        CLOUD_DISABLED.to_string()
    } else if config.disable_windows_search_indexing {
        SEARCH_DISABLED.to_string()
    } else {
        String::new()
    }
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
struct TaskRuntimeRow {
    status: i32,
    flags: i32,
    next_date: f64,
    last_date: f64,
}

const _: () = assert!(std::mem::size_of::<TaskRuntimeRow>() == 24);

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
struct FeedbackNativeResult {
    ready: i32,
    accepted: i32,
    reason: i32,
    range_reason: i32,
    improvement_percent: f64,
    improvement_absolute: f64,
    candidate: f64,
    reference: f64,
    median_improvement: f64,
    spread: f64,
    allowed: f64,
}

const _: () = assert!(std::mem::size_of::<FeedbackNativeResult>() == 72);

type QueryServiceConfig = unsafe extern "C" fn(*const u16, *mut u32, *mut u32, *mut i32) -> i32;
type ReadServiceRegistry = unsafe extern "C" fn(*const u16, u32, *mut u8, usize) -> isize;
type ServiceDependents = unsafe extern "C" fn(*const u16, *mut u8, usize) -> isize;
type ServiceStatusSnapshot = unsafe extern "C" fn(*mut u8, usize) -> isize;
type GetTaskRuntime = unsafe extern "C" fn(*const u16, i32, i32, *mut TaskRuntimeRow, i32) -> i32;
type SetTaskEnabled = unsafe extern "C" fn(*const u16, i32) -> i32;
type ObservationNext = unsafe extern "C" fn(
    u8,
    i64,
    u8,
    i64,
    u8,
    i32,
    u8,
    i64,
    u8,
    u8,
    *mut i64,
    *mut u8,
    *mut i64,
    *mut u8,
    *mut i32,
    *mut u8,
) -> i32;
type HasLongStoppedObservation = unsafe extern "C" fn(i64, u8, i64, u8, i32, u8, i64) -> i32;
type ProbeMustRefresh =
    unsafe extern "C" fn(u8, u8, i64, i64, i32, u8, i64, i64, i32, u8) -> i32;
type Feedback =
    unsafe extern "C" fn(f64, i32, f64, u8, f64, u8, f64, *mut FeedbackNativeResult) -> i32;
type FeedbackAba = unsafe extern "C" fn(
    f64,
    f64,
    i32,
    f64,
    u8,
    f64,
    u8,
    f64,
    u8,
    f64,
    u8,
    f64,
    *mut FeedbackNativeResult,
) -> i32;

#[derive(Clone, Copy)]
struct Abi {
    query_service_config: QueryServiceConfig,
    read_service_registry: ReadServiceRegistry,
    service_dependents: ServiceDependents,
    service_status_snapshot: ServiceStatusSnapshot,
    get_task_runtime: GetTaskRuntime,
    set_task_enabled: SetTaskEnabled,
    observation_next: ObservationNext,
    has_long_stopped_observation: HasLongStoppedObservation,
    probe_must_refresh: ProbeMustRefresh,
    feedback: Feedback,
    feedback_aba: FeedbackAba,
}

impl Abi {
    fn load(native: &NativeCore) -> io::Result<Self> {
        if native.version() < MIN_ABI {
            return Err(io::Error::new(
                io::ErrorKind::Unsupported,
                "NativeCore nesplňuje minimální AI System ABI",
            ));
        }
        Ok(Self {
            query_service_config: native.export("query_service_config")?,
            read_service_registry: native.export("read_service_registry_utf8")?,
            service_dependents: native.export("get_service_dependents_status_utf8")?,
            service_status_snapshot: native.export("get_service_status_snapshot_utf8")?,
            get_task_runtime: native.export("get_task_runtime_list")?,
            set_task_enabled: native.export("set_task_enabled")?,
            observation_next: native.export("ai_observation_next")?,
            has_long_stopped_observation: native.export("ai_has_long_stopped_observation")?,
            probe_must_refresh: native.export("ai_probe_must_refresh")?,
            feedback: native.export("ai_feedback_evaluate")?,
            feedback_aba: native.export("ai_feedback_evaluate_aba")?,
        })
    }
}

#[derive(Clone, Debug)]
struct ServiceRegistryRow {
    name: String,
    image_path: Option<String>,
    service_type: Option<u32>,
    start: Option<i32>,
    service_dll: Option<String>,
    enum_count: Option<u32>,
}

#[derive(Clone, Debug)]
struct ServiceObservation {
    status: u32,
    controls_accepted: u32,
    start: i32,
}

#[derive(Clone, Debug)]
struct TaskObservation {
    enabled: bool,
    running: bool,
    next_run: Option<DotNetDateTime>,
    last_run: Option<DotNetDateTime>,
}

#[derive(Clone, Debug)]
struct DriverObservation {
    status: u32,
    start: i32,
    service_type: u32,
    attached: bool,
}

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
enum FeedbackVerdict {
    Collecting,
    Accepted,
    Rejected,
    Unavailable,
}

#[derive(Clone, Copy, Debug)]
struct FeedbackEvaluation {
    verdict: FeedbackVerdict,
    improvement_percent: f64,
    improvement_absolute: f64,
}

struct ExperimentLease {
    _file: File,
}

impl ExperimentLease {
    fn try_acquire() -> io::Result<Self> {
        let root = paths::local_app_data_root();
        fs::create_dir_all(&root)?;
        let path = root.join("ai-experiment-global.lock");
        let mut file = OpenOptions::new()
            .read(true)
            .write(true)
            .create(true)
            .truncate(true)
            .share_mode(0)
            .open(path)?;
        writeln!(file, "pid={}", std::process::id())?;
        file.flush()?;
        Ok(Self { _file: file })
    }
}

pub struct AiSystemResourceManagerService {
    native: Arc<NativeCore>,
    abi: Option<Abi>,
    abi_error: Option<String>,
    items: Vec<AiSystemRuntimeItemState>,
    history: Vec<AiSystemActionHistoryEntry>,
    health: AiSystemRuntimeHealth,
    journal_snapshot: Option<Vec<u8>>,
    journal_error: Option<String>,
    write_faulted: bool,
    recovery_required: bool,
    recovery_keys: HashSet<String>,
    lease: Option<ExperimentLease>,
    cursor: usize,
    focus: Option<usize>,
    baselines: HashMap<String, Baseline>,
    last_passive_observation: Option<Instant>,
    safe_window_gate: SafeWindowGate,
    last_health_fingerprint: Option<AiSystemHealthFingerprint>,
    last_health_saved_at: Option<Instant>,
    last_health_saved_load: f64,
    dirty: bool,
    shutdown: bool,
}

impl AiSystemResourceManagerService {
    pub fn new(native: Arc<NativeCore>) -> Self {
        let (abi, abi_error) = match Abi::load(&native) {
            Ok(abi) => (Some(abi), None),
            Err(error) => (None, Some(error.to_string())),
        };
        let (items, journal_snapshot, journal_error) = match ai_system_types::load_items() {
            Ok(items) => match serde_json::to_vec(&items) {
                Ok(snapshot) => (items, Some(snapshot), None),
                Err(error) => (Vec::new(), None, Some(error.to_string())),
            },
            Err(error) => (Vec::new(), None, Some(error.to_string())),
        };
        let mut recovery_keys = HashSet::new();
        let mut recovery_required = false;
        for item in &items {
            if item.managed || item.sleeping || !item.pending_mutation.is_empty() {
                recovery_keys.insert(item_key(&item.kind, &item.id));
                recovery_required = true;
            }
            if !item.pending_mutation.is_empty() && !item.managed {
                recovery_required = true;
            }
        }
        let mut health = ai_system_types::load_health().unwrap_or_else(|_| AiSystemRuntimeHealth {
            last_error: "AI runtime health journal je nečitelný".to_string(),
            ..AiSystemRuntimeHealth::default()
        });
        if let Some(error) = &abi_error {
            health.last_error = error.clone();
        }
        if let Some(error) = &journal_error {
            health.last_error = error.clone();
        }
        let history = ai_system_types::load_action_history().unwrap_or_default();
        Self {
            native,
            abi,
            abi_error,
            items,
            history,
            health,
            journal_snapshot,
            journal_error,
            write_faulted: false,
            recovery_required,
            recovery_keys,
            lease: None,
            cursor: 0,
            focus: None,
            baselines: HashMap::new(),
            last_passive_observation: None,
            safe_window_gate: SafeWindowGate::default(),
            last_health_fingerprint: None,
            last_health_saved_at: None,
            last_health_saved_load: f64::NAN,
            dirty: false,
            shutdown: false,
        }
    }

    fn item_index(&self, kind: &str, id: &str) -> Option<usize> {
        self.items.iter().position(|item| {
            item.kind.eq_ignore_ascii_case(kind) && item.id.eq_ignore_ascii_case(id)
        })
    }

    fn save_health_if_due(&mut self, force: bool) -> io::Result<()> {
        let now = Instant::now();
        let fingerprint = AiSystemHealthFingerprint::from_health(&self.health);
        let unchanged = self
            .last_health_fingerprint
            .as_ref()
            .is_some_and(|previous| *previous == fingerprint);
        let load_within_deadband = self.last_health_saved_load.is_finite()
            && (self.health.last_load_percent - self.last_health_saved_load).abs()
                < HEALTH_LOAD_DEADBAND_PP;
        let heartbeat_pending = self
            .last_health_saved_at
            .is_some_and(|saved| now.saturating_duration_since(saved) < HEALTH_HEARTBEAT_INTERVAL);
        if !force && unchanged && load_within_deadband && heartbeat_pending {
            return Ok(());
        }
        ai_system_types::save_health(&self.health)?;
        self.last_health_fingerprint = Some(fingerprint);
        self.last_health_saved_at = Some(now);
        self.last_health_saved_load = self.health.last_load_percent;
        Ok(())
    }

    fn ensure_item(&mut self, kind: &str, id: &str) -> usize {
        if let Some(index) = self.item_index(kind, id) {
            return index;
        }
        self.items.push(AiSystemRuntimeItemState {
            kind: kind.to_string(),
            id: id.to_string(),
            ..AiSystemRuntimeItemState::default()
        });
        self.items.len() - 1
    }

    fn persist_items(&mut self) -> io::Result<()> {
        if let Some(expected) = &self.journal_snapshot {
            let disk = ai_system_types::load_items()?;
            let actual = serde_json::to_vec(&disk)
                .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))?;
            if &actual != expected {
                return Err(invalid(
                    "AI ownership journal byl změněn jiným procesem; zápis byl odmítnut",
                ));
            }
        } else if ai_system_types::item_state_path().exists() {
            return Err(invalid(
                "AI ownership journal vznikl mezi startem a prvním zápisem; zápis byl odmítnut",
            ));
        }
        ai_system_types::save_items(&self.items)?;
        self.journal_snapshot = Some(
            serde_json::to_vec(&self.items)
                .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))?,
        );
        self.dirty = false;
        Ok(())
    }

    fn begin_mutation(
        &mut self,
        index: usize,
        intent: AiSystemRuntimeItemState,
        token: &CancellationToken,
    ) -> io::Result<()> {
        ensure_active(token)?;
        if self.write_faulted {
            return Err(invalid(
                "AI mutace jsou blokovány po selhání trvalého zápisu",
            ));
        }
        let prior = self.items[index].clone();
        let key = item_key(&intent.kind, &intent.id);
        self.items[index] = intent;
        if let Err(error) = self.persist_items() {
            self.items[index] = prior;
            self.write_faulted = true;
            return Err(error);
        }
        self.recovery_required = true;
        self.recovery_keys.insert(key);
        Ok(())
    }

    fn commit_mutation(
        &mut self,
        index: usize,
        completed: AiSystemRuntimeItemState,
    ) -> io::Result<()> {
        let intent = self.items[index].clone();
        self.items[index] = completed;
        if let Err(error) = self.persist_items() {
            self.items[index] = intent;
            self.write_faulted = true;
            self.recovery_required = true;
            return Err(error);
        }
        self.recovery_keys
            .remove(&item_key(&self.items[index].kind, &self.items[index].id));
        self.recovery_required = !self.recovery_keys.is_empty()
            || self
                .items
                .iter()
                .any(|item| !item.pending_mutation.is_empty());
        Ok(())
    }

    fn abort_mutation(&mut self, index: usize, prior: AiSystemRuntimeItemState) -> io::Result<()> {
        self.commit_mutation(index, prior)
    }

    fn ensure_lease(&mut self) -> io::Result<()> {
        if self.lease.is_none() {
            self.lease = Some(ExperimentLease::try_acquire()?);
        }
        Ok(())
    }

    fn release_lease_if_idle(&mut self) {
        let needed = self.recovery_required
            || self.recovery_keys.iter().any(|key| {
                self.items
                    .iter()
                    .any(|item| item_key(&item.kind, &item.id) == *key)
            })
            || self
                .items
                .iter()
                .any(|item| item.managed || item.sleeping || !item.pending_mutation.is_empty());
        if !needed {
            self.lease = None;
        }
    }

    fn record_action(&mut self, kind: &str, id: &str, action: &str, reason: &str) {
        self.history.push(AiSystemActionHistoryEntry {
            timestamp_utc: DotNetDateTime::utc_now(),
            kind: kind.to_string(),
            id: id.to_string(),
            action: action.to_string(),
            reason: reason.to_string(),
        });
        if self.history.len() > MAX_ACTION_HISTORY {
            self.history
                .drain(0..self.history.len() - MAX_ACTION_HISTORY);
        }
        if let Err(error) = ai_system_types::save_action_history(&self.history) {
            self.health.last_error = error.to_string();
        }
        self.health.last_action = format!("{kind} {id}: {action}");
    }

    fn update_health_counts(&mut self) {
        self.health.managed = self.items.iter().filter(|item| item.managed).count() as i32;
        self.health.sleeping = self.items.iter().filter(|item| item.sleeping).count() as i32;
        self.health.blocked = self
            .items
            .iter()
            .filter(|item| !item.blocked_reason.is_empty() && !is_passive_observation(item))
            .count() as i32;
        self.health.service_managed = self
            .items
            .iter()
            .filter(|item| item.managed && item.kind.eq_ignore_ascii_case("service"))
            .count() as i32;
        self.health.task_managed = self
            .items
            .iter()
            .filter(|item| item.managed && item.kind.eq_ignore_ascii_case("task"))
            .count() as i32;
        self.health.device_managed = self
            .items
            .iter()
            .filter(|item| item.managed && item.kind.eq_ignore_ascii_case("driver"))
            .count() as i32;
        self.health.active_verified_optimizations = self
            .items
            .iter()
            .filter(|item| item.managed && item.sleeping && item.performance_verified)
            .count() as i32;
        let now = DotNetDateTime::utc_now().ticks();
        self.health.recent_verified_wins = self
            .items
            .iter()
            .filter(|item| {
                item.last_benefit_verified_utc
                    .is_some_and(|at| now.saturating_sub(at.ticks()) <= 7 * 86_400 * 10_000_000)
            })
            .count() as i32;
    }

    fn abi(&self) -> io::Result<Abi> {
        self.abi.ok_or_else(|| {
            io::Error::new(
                io::ErrorKind::Unsupported,
                self.abi_error
                    .clone()
                    .unwrap_or_else(|| "NativeCore AI System exporty nejsou dostupné".to_string()),
            )
        })
    }

    fn read_service_registry(&self, name: &str) -> io::Result<ServiceRegistryRow> {
        let abi = self.abi()?;
        let packed = wide(name);
        let payload = read_utf8_snapshot(
            |buffer, capacity| unsafe {
                (abi.read_service_registry)(packed.as_ptr(), 0x1f, buffer, capacity)
            },
            64 * 1024,
        )?;
        parse_service_registry(name, &payload)
    }

    fn query_service_config(&self, name: &str) -> io::Result<(u32, u32)> {
        let abi = self.abi()?;
        let packed = wide(name);
        let mut service_type = 0_u32;
        let mut start = 0_u32;
        let mut error = 0_i32;
        let ok = unsafe {
            (abi.query_service_config)(packed.as_ptr(), &mut service_type, &mut start, &mut error)
        };
        if ok == 0 || error != 0 {
            return Err(io::Error::other(format!(
                "NativeCore nemohl číst konfiguraci služby {name:?} (HRESULT {error})"
            )));
        }
        Ok((service_type, start))
    }

    fn service_dependents(&self, name: &str) -> io::Result<Vec<u32>> {
        let abi = self.abi()?;
        let packed = wide(name);
        let payload = read_utf8_snapshot(
            |buffer, capacity| unsafe { (abi.service_dependents)(packed.as_ptr(), buffer, capacity) },
            4 * 1024 * 1024,
        )?;
        parse_service_dependents(&payload)
    }

    fn task_runtime(&self, path: &str) -> io::Result<TaskObservation> {
        let abi = self.abi()?;
        let packed = wide(path);
        let mut row = TaskRuntimeRow::default();
        let status = unsafe {
            (abi.get_task_runtime)(
                packed.as_ptr(),
                packed.len() as i32,
                1,
                &mut row,
                std::mem::size_of::<TaskRuntimeRow>() as i32,
            )
        };
        if status != 0 || row.status != 0 {
            return Err(io::Error::other(format!(
                "Task Scheduler odmítl čtení {path:?} (status {status}, row {})",
                row.status
            )));
        }
        Ok(TaskObservation {
            enabled: row.flags & 1 != 0,
            running: row.flags & 2 != 0,
            next_run: ole_date_to_utc(row.next_date),
            last_run: ole_date_to_utc(row.last_date),
        })
    }

    fn set_task_enabled(&self, path: &str, enabled: bool) -> io::Result<()> {
        let abi = self.abi()?;
        let packed = wide(path);
        let code = unsafe { (abi.set_task_enabled)(packed.as_ptr(), i32::from(enabled)) };
        if code != 0 {
            return Err(io::Error::other(format!(
                "Task Scheduler odmítl změnu Enabled={enabled} pro {path:?}: {code:#010x}"
            )));
        }
        Ok(())
    }

    fn feedback(
        &self,
        baseline: f64,
        samples: i32,
        total: f64,
        minimum: Option<f64>,
        maximum: Option<f64>,
    ) -> io::Result<FeedbackEvaluation> {
        let abi = self.abi()?;
        let mut result = FeedbackNativeResult::default();
        let status = unsafe {
            (abi.feedback)(
                baseline,
                samples,
                total,
                u8::from(minimum.is_some()),
                minimum.unwrap_or(0.0),
                u8::from(maximum.is_some()),
                maximum.unwrap_or(0.0),
                &mut result,
            )
        };
        if status != 0 {
            return Ok(FeedbackEvaluation {
                verdict: FeedbackVerdict::Unavailable,
                improvement_percent: 0.0,
                improvement_absolute: 0.0,
            });
        }
        Ok(classify_feedback(result, false))
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "osm naměřených vstupů jedné A/B/reference evaluace; struktura by byla vrstva navíc"
    )]
    fn feedback_aba(
        &self,
        baseline: f64,
        candidate: f64,
        samples: i32,
        total: f64,
        candidate_min: Option<f64>,
        candidate_max: Option<f64>,
        reference_min: Option<f64>,
        reference_max: Option<f64>,
    ) -> io::Result<FeedbackEvaluation> {
        let abi = self.abi()?;
        let mut result = FeedbackNativeResult::default();
        let status = unsafe {
            (abi.feedback_aba)(
                baseline,
                candidate,
                samples,
                total,
                u8::from(candidate_min.is_some()),
                candidate_min.unwrap_or(0.0),
                u8::from(candidate_max.is_some()),
                candidate_max.unwrap_or(0.0),
                u8::from(reference_min.is_some()),
                reference_min.unwrap_or(0.0),
                u8::from(reference_max.is_some()),
                reference_max.unwrap_or(0.0),
                &mut result,
            )
        };
        if status != 0 {
            return Ok(FeedbackEvaluation {
                verdict: FeedbackVerdict::Unavailable,
                improvement_percent: 0.0,
                improvement_absolute: 0.0,
            });
        }
        Ok(classify_feedback(result, true))
    }
}

fn item_key(kind: &str, id: &str) -> String {
    format!("{}\0{}", kind.to_ascii_lowercase(), id.to_ascii_lowercase())
}

fn invalid(message: impl Into<String>) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, message.into())
}

fn ensure_active(token: &CancellationToken) -> io::Result<()> {
    if token.is_cancelled() {
        Err(io::Error::new(
            io::ErrorKind::Interrupted,
            "AI operace byla zrušena",
        ))
    } else {
        Ok(())
    }
}

fn wide(value: &str) -> Vec<u16> {
    value.encode_utf16().chain(std::iter::once(0)).collect()
}

fn read_utf8_snapshot(
    mut read: impl FnMut(*mut u8, usize) -> isize,
    maximum: usize,
) -> io::Result<Vec<u8>> {
    let mut capacity = 4096_usize;
    for _ in 0..2 {
        if capacity == 0 || capacity > maximum {
            return Err(invalid("Native snapshot překročil povolenou velikost"));
        }
        let mut buffer = vec![0_u8; capacity];
        let written = read(buffer.as_mut_ptr(), capacity);
        if written < -1 {
            capacity = written.unsigned_abs();
            continue;
        }
        if written < 0 {
            return Err(invalid("Native snapshot nemá verdikt"));
        }
        let length =
            usize::try_from(written).map_err(|_| invalid("Native snapshot má chybnou délku"))?;
        if length > capacity {
            return Err(invalid("Native snapshot překročil buffer"));
        }
        let text = std::str::from_utf8(&buffer[..length])
            .map_err(|error| invalid(format!("Native snapshot není UTF-8: {error}")))?;
        return Ok(text.as_bytes().to_vec());
    }
    Err(invalid("Native snapshot se nevešel do dvou pokusů"))
}

fn parse_service_registry(expected_name: &str, payload: &[u8]) -> io::Result<ServiceRegistryRow> {
    let text = std::str::from_utf8(payload)
        .map_err(|error| invalid(format!("Service registry payload není UTF-8: {error}")))?;
    if !text.ends_with('\n') || text.bytes().filter(|byte| *byte == b'\n').count() != 1 {
        return Err(invalid("Service registry payload nemá přesně jeden řádek"));
    }
    let cells: Vec<&str> = text[..text.len() - 1].split('\t').collect();
    if cells.len() != 6 || cells[0] != expected_name {
        return Err(invalid("Service registry payload má neplatnou identitu"));
    }
    Ok(ServiceRegistryRow {
        name: cells[0].to_string(),
        image_path: decode_registry_cell(cells[1])?,
        service_type: decode_registry_number(cells[2])?,
        // Registry DWORDs are unsigned, so a value above 2^31 is legal content
        // rather than a malformed row. Reading `Start` straight into an i32
        // refused it and lost the whole row, so the number is parsed as the
        // producer wrote it and then reinterpreted the way Win32 hands a
        // DWORD to a caller expecting a signed LONG.
        start: decode_registry_number::<u32>(cells[3])?.map(|value| value as i32),
        enum_count: decode_registry_number(cells[4])?,
        service_dll: decode_registry_cell(cells[5])?,
    })
}

fn decode_registry_cell(cell: &str) -> io::Result<Option<String>> {
    if cell == "-" {
        return Ok(None);
    }
    if cell == "~" {
        return Ok(Some(String::new()));
    }
    // This export marks an escaped value with exactly one leading caret and
    // otherwise writes the text as it is, because the producer already folds
    // tab, CR and LF into spaces. Treating a caret anywhere else as an escape
    // code rejected every path that legitimately contains one and, worse,
    // rewrote a literal "^I" inside a real ImagePath into a tab.
    if let Some(rest) = cell.strip_prefix('^') {
        if rest.is_empty() {
            return Err(invalid("Service registry payload má osamělý escape"));
        }
        return Ok(Some(rest.to_string()));
    }
    if cell.contains(['\t', '\r', '\n']) {
        return Err(invalid("Service registry payload má nestištěný znak"));
    }
    Ok(Some(cell.to_string()))
}

fn decode_registry_number<T: std::str::FromStr>(cell: &str) -> io::Result<Option<T>> {
    if cell == "-" {
        return Ok(None);
    }
    cell.parse::<T>()
        .map(Some)
        .map_err(|_| invalid("Service registry payload má neplatné číslo"))
}

fn parse_service_dependents(payload: &[u8]) -> io::Result<Vec<u32>> {
    let text = std::str::from_utf8(payload)
        .map_err(|error| invalid(format!("Service dependents payload není UTF-8: {error}")))?;
    if text.is_empty() {
        return Ok(Vec::new());
    }
    if !text.ends_with('\n') {
        return Err(invalid("Service dependents payload nemá ukončení řádku"));
    }
    let mut seen = HashSet::new();
    let mut states = Vec::new();
    for line in text.lines() {
        let Some((name, state)) = line.rsplit_once('\t') else {
            return Err(invalid("Service dependents payload má neplatný řádek"));
        };
        if name.is_empty()
            || name.contains(['\r', '\n', '\t'])
            || !seen.insert(name.to_ascii_lowercase())
        {
            return Err(invalid(
                "Service dependents payload má duplicitní nebo neplatný název",
            ));
        }
        let state = state
            .parse::<u32>()
            .map_err(|_| invalid("Service dependents payload má neplatný stav"))?;
        if !(1..=7).contains(&state) {
            return Err(invalid("Service dependents payload má neznámý stav"));
        }
        states.push(state);
    }
    Ok(states)
}

fn classify_feedback_verdict(result: FeedbackNativeResult, aba: bool) -> FeedbackVerdict {
    if !matches!(result.ready, 0 | 1)
        || !matches!(result.accepted, 0 | 1)
        || ![
            result.improvement_percent,
            result.improvement_absolute,
            result.candidate,
            result.reference,
            result.median_improvement,
            result.spread,
            result.allowed,
        ]
        .into_iter()
        .all(f64::is_finite)
    {
        return FeedbackVerdict::Unavailable;
    }
    let expected_ready = i32::from(!matches!(result.reason, 5 | 15));
    let expected_accepted = i32::from(matches!(result.reason, 9 | 20));
    if result.ready != expected_ready || result.accepted != expected_accepted {
        return FeedbackVerdict::Unavailable;
    }
    if matches!(result.reason, 8 | 18) {
        if !matches!(result.range_reason, 1..=4) {
            return FeedbackVerdict::Unavailable;
        }
    } else if result.range_reason != 0 {
        return FeedbackVerdict::Unavailable;
    }
    if result.ready == 0 {
        FeedbackVerdict::Collecting
    } else if result.accepted == 1 && ((aba && result.reason == 20) || (!aba && result.reason == 9))
    {
        FeedbackVerdict::Accepted
    } else if (1..=21).contains(&result.reason) {
        FeedbackVerdict::Rejected
    } else {
        FeedbackVerdict::Unavailable
    }
}

fn classify_feedback(result: FeedbackNativeResult, aba: bool) -> FeedbackEvaluation {
    let verdict = classify_feedback_verdict(result, aba);
    let accepted = verdict == FeedbackVerdict::Accepted;
    FeedbackEvaluation {
        verdict,
        improvement_percent: if accepted {
            result.improvement_percent
        } else {
            0.0
        },
        improvement_absolute: if accepted {
            result.improvement_absolute
        } else {
            0.0
        },
    }
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
struct ServiceStatus {
    service_type: u32,
    current_state: u32,
    controls_accepted: u32,
    win32_exit_code: u32,
    service_specific_exit_code: u32,
    check_point: u32,
    wait_hint: u32,
}

const SC_MANAGER_CONNECT: u32 = 0x0001;
const SERVICE_QUERY_STATUS: u32 = 0x0004;
const SERVICE_START: u32 = 0x0010;
const SERVICE_STOP: u32 = 0x0020;
const SERVICE_ACCEPT_STOP: u32 = 0x0001;
const SERVICE_CONTROL_STOP: u32 = 0x0001;
const SERVICE_STOPPED: u32 = 1;
const SERVICE_RUNNING: u32 = 4;

struct ServiceHandle(isize);

impl Drop for ServiceHandle {
    fn drop(&mut self) {
        // SAFETY: Handle pochází z OpenServiceW a je uvolněn právě jednou.
        if self.0 != 0 {
            unsafe { CloseServiceHandle(self.0) };
        }
    }
}

#[link(name = "advapi32")]
unsafe extern "system" {
    fn OpenSCManagerW(machine: *const u16, database: *const u16, access: u32) -> isize;
    fn OpenServiceW(manager: isize, name: *const u16, access: u32) -> isize;
    fn CloseServiceHandle(handle: isize) -> i32;
    fn QueryServiceStatus(handle: isize, status: *mut ServiceStatus) -> i32;
    fn ControlService(handle: isize, control: u32, status: *mut ServiceStatus) -> i32;
    fn StartServiceW(handle: isize, count: u32, arguments: *const *const u16) -> i32;
}

struct ScManager(isize);

impl Drop for ScManager {
    fn drop(&mut self) {
        // SAFETY: Handle pochází z OpenSCManagerW a je uvolněn právě jednou.
        if self.0 != 0 {
            unsafe { CloseServiceHandle(self.0) };
        }
    }
}

fn open_service(name: &str) -> io::Result<(ScManager, ServiceHandle)> {
    let manager = unsafe { OpenSCManagerW(std::ptr::null(), std::ptr::null(), SC_MANAGER_CONNECT) };
    if manager == 0 {
        return Err(io::Error::last_os_error());
    }
    let manager = ScManager(manager);
    let name = wide(name);
    let handle = unsafe {
        OpenServiceW(
            manager.0,
            name.as_ptr(),
            SERVICE_QUERY_STATUS | SERVICE_START | SERVICE_STOP,
        )
    };
    if handle == 0 {
        return Err(io::Error::last_os_error());
    }
    Ok((manager, ServiceHandle(handle)))
}

fn query_service_status(name: &str) -> io::Result<ServiceStatus> {
    let (_manager, service) = open_service(name)?;
    query_status_handle(&service)
}

fn query_status_handle(service: &ServiceHandle) -> io::Result<ServiceStatus> {
    let mut status = ServiceStatus::default();
    let ok = unsafe { QueryServiceStatus(service.0, &mut status) };
    if ok == 0 {
        return Err(io::Error::last_os_error());
    }
    Ok(status)
}

fn stop_service(name: &str, token: &CancellationToken) -> io::Result<()> {
    ensure_active(token)?;
    let (_manager, service) = open_service(name)?;
    ensure_active(token)?;
    let mut status = ServiceStatus::default();
    let ok = unsafe { ControlService(service.0, SERVICE_CONTROL_STOP, &mut status) };
    if ok == 0 {
        return Err(io::Error::last_os_error());
    }
    wait_for_service_state(&service, SERVICE_STOPPED, token, SERVICE_STOP_TIMEOUT)
}

fn start_service(name: &str, token: &CancellationToken) -> io::Result<()> {
    ensure_active(token)?;
    let (_manager, service) = open_service(name)?;
    ensure_active(token)?;
    let ok = unsafe { StartServiceW(service.0, 0, std::ptr::null()) };
    if ok == 0 {
        return Err(io::Error::last_os_error());
    }
    wait_for_service_state(&service, SERVICE_RUNNING, token, SERVICE_STOP_TIMEOUT)
}

fn wait_for_service_state(
    service: &ServiceHandle,
    wanted: u32,
    token: &CancellationToken,
    timeout: Duration,
) -> io::Result<()> {
    let deadline = Instant::now() + timeout;
    loop {
        ensure_active(token)?;
        if query_status_handle(service)?.current_state == wanted {
            return Ok(());
        }
        if Instant::now() >= deadline {
            return Err(io::Error::new(
                io::ErrorKind::TimedOut,
                "služba nepotvrdila požadovaný stav v limitu",
            ));
        }
        if token.sleep(Duration::from_millis(100)) == WaitOutcome::Cancelled {
            return Err(io::Error::new(
                io::ErrorKind::Interrupted,
                "čekání na službu bylo zrušeno",
            ));
        }
    }
}

struct RegistryKey(HKEY);

impl Drop for RegistryKey {
    fn drop(&mut self) {
        // SAFETY: Struktura vlastní pouze úspěšně otevřený klíč.
        let _ = unsafe { RegCloseKey(self.0) };
    }
}

fn open_registry(name: &str, writable: bool) -> io::Result<RegistryKey> {
    let subkey = format!(r"SYSTEM\CurrentControlSet\Services\{name}");
    let subkey = wide(&subkey);
    let mut handle = HKEY::default();
    let access = KEY_QUERY_VALUE
        | KEY_WOW64_64KEY
        | if writable {
            KEY_SET_VALUE
        } else {
            REG_SAM_FLAGS(0)
        };
    let status = unsafe {
        RegOpenKeyExW(
            HKEY_LOCAL_MACHINE,
            PCWSTR(subkey.as_ptr()),
            Some(0),
            access,
            &mut handle,
        )
    };
    if status != ERROR_SUCCESS {
        return Err(io::Error::from_raw_os_error(status.0 as i32));
    }
    Ok(RegistryKey(handle))
}

fn read_service_start(name: &str) -> io::Result<i32> {
    let key = open_registry(name, false)?;
    let value = wide("Start");
    let mut bytes = [0_u8; 4];
    let mut kind = REG_VALUE_TYPE::default();
    let mut size = bytes.len() as u32;
    let status = unsafe {
        RegQueryValueExW(
            key.0,
            PCWSTR(value.as_ptr()),
            None,
            Some(&mut kind),
            Some(bytes.as_mut_ptr()),
            Some(&mut size),
        )
    };
    if status != ERROR_SUCCESS || kind.0 != REG_DWORD.0 || size != 4 {
        return Err(invalid("služba nemá čitelný DWORD Start"));
    }
    Ok(i32::from_le_bytes(bytes))
}

fn write_service_start(name: &str, start: i32) -> io::Result<()> {
    let key = open_registry(name, true)?;
    let value = wide("Start");
    let bytes = start.to_le_bytes();
    let status =
        unsafe { RegSetValueExW(key.0, PCWSTR(value.as_ptr()), None, REG_DWORD, Some(&bytes)) };
    if status != ERROR_SUCCESS {
        return Err(io::Error::from_raw_os_error(status.0 as i32));
    }
    let readback = read_service_start(name)?;
    if readback != start {
        return Err(invalid("služba nepotvrdila požadovanou hodnotu Start"));
    }
    Ok(())
}

fn expand_environment(value: &str) -> String {
    let input = wide(value);
    let mut output = vec![0_u16; 32_768];
    let length = unsafe {
        windows::Win32::System::Environment::ExpandEnvironmentStringsW(
            PCWSTR(input.as_ptr()),
            Some(&mut output),
        )
    };
    if length == 0 || length as usize > output.len() {
        return value.to_string();
    }
    String::from_utf16(&output[..length as usize - 1]).unwrap_or_else(|_| value.to_string())
}

fn split_executable(value: &str) -> Option<(String, Option<String>)> {
    let value = expand_environment(value.trim());
    if value.is_empty() {
        return None;
    }
    if let Some(inner) = value.strip_prefix('"') {
        let close = inner.find('"')?;
        let executable = inner[..close].to_string();
        let rest = inner[close + 1..].trim();
        return Some((executable, (!rest.is_empty()).then(|| rest.to_string())));
    }
    if let Some((head, tail)) = value.split_once(char::is_whitespace) {
        let rest = tail.trim();
        // Standardní Windows svchost/služby v System32 jsou bez uvozovek s argumenty
        // (např. C:\WINDOWS\System32\svchost.exe -k ...). Nejednoznačné cesty s mezerou
        // v názvu adresáře (např. C:\Program Files\...) mají head bez přípony a dál fail-closed selžou.
        let lower_head = head.to_ascii_lowercase();
        if lower_head.ends_with(".exe") || lower_head.ends_with(".com") {
            return Some((head.to_string(), (!rest.is_empty()).then(|| rest.to_string())));
        }
        return None;
    }
    Some((value, None))
}

fn trusted_direct_file(
    raw: &str,
    directory: &Path,
    extensions: &[&str],
    allow_arguments: bool,
) -> Option<PathBuf> {
    let (executable, arguments) = split_executable(raw)?;
    if arguments.is_some() && !allow_arguments {
        return None;
    }
    if executable.len() < 3
        || !executable.as_bytes()[1].eq_ignore_ascii_case(&b':')
        || executable[2..].contains(':')
    {
        return None;
    }
    let path = Path::new(&executable);
    if path
        .components()
        .any(|component| matches!(component, Component::ParentDir | Component::CurDir))
    {
        return None;
    }
    let extension = path.extension()?.to_str()?.to_ascii_lowercase();
    if !extensions.iter().any(|allowed| extension == *allowed) {
        return None;
    }
    let canonical_file = fs::canonicalize(path).ok()?;
    let canonical_directory = fs::canonicalize(directory).ok()?;
    (canonical_file.parent()? == canonical_directory).then_some(canonical_file)
}

fn validate_service_provenance(row: &ServiceRegistryRow) -> Result<(), String> {
    let name = row.name.to_ascii_lowercase();
    if CRITICAL_SERVICES
        .iter()
        .any(|critical| name == critical.to_ascii_lowercase())
        || CRITICAL_FRAGMENTS
            .iter()
            .any(|fragment| name.contains(fragment))
    {
        return Err("kritická služba je chráněná denylistou".to_string());
    }
    if !matches!(row.service_type, Some(0x10 | 0x20)) {
        return Err("služba nemá podporovaný Win32 service type".to_string());
    }
    if !matches!(row.start, Some(2 | 3)) {
        return Err("služba není v Automatic/Demand stavu".to_string());
    }
    let system32 = paths::system32_directory();
    let image = row
        .image_path
        .as_deref()
        .ok_or_else(|| "služba nemá ImagePath".to_string())?;
    let executable = trusted_direct_file(image, &system32, &["exe", "com"], true)
        .ok_or_else(|| "ImagePath není přímo v System32".to_string())?;
    let stem = executable
        .file_stem()
        .and_then(|stem| stem.to_str())
        .unwrap_or_default()
        .to_ascii_lowercase();
    if matches!(stem.as_str(), "rundll32" | "dllhost") {
        return Err("nepodporovaný image host".to_string());
    }
    if stem == "svchost" {
        let dll = row
            .service_dll
            .as_deref()
            .ok_or_else(|| "svchost služba nemá ServiceDll".to_string())?;
        trusted_direct_file(dll, &system32, &["dll"], false)
            .ok_or_else(|| "ServiceDll není přímo v System32".to_string())?;
    } else if let Some(dll) = row.service_dll.as_deref() {
        trusted_direct_file(dll, &system32, &["dll"], false)
            .ok_or_else(|| "ServiceDll není přímo v System32".to_string())?;
    }
    Ok(())
}

fn validate_driver_provenance(row: &ServiceRegistryRow) -> Result<(), String> {
    if row.service_type != Some(1) {
        return Err("driver nemá kernel driver type".to_string());
    }
    if !matches!(row.start, Some(2..=4)) {
        return Err("driver má nepodporovaný Start".to_string());
    }
    if row.service_dll.is_some() {
        return Err("driver má nečekanou ServiceDll".to_string());
    }
    let image = row
        .image_path
        .as_deref()
        .ok_or_else(|| "driver nemá ImagePath".to_string())?;
    trusted_direct_file(
        image,
        &paths::system32_directory().join("drivers"),
        &["sys"],
        false,
    )
    .ok_or_else(|| "driver ImagePath není přímo v System32\\drivers".to_string())?;
    Ok(())
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
struct SystemTime {
    year: u16,
    month: u16,
    day: u16,
    hour: u16,
    minute: u16,
    second: u16,
    milliseconds: u16,
}

#[link(name = "kernel32")]
unsafe extern "system" {
    fn TzSpecificLocalTimeToSystemTime(local: *const SystemTime, universal: *mut SystemTime)
        -> i32;
}

fn ole_date_to_utc(days: f64) -> Option<DotNetDateTime> {
    if !days.is_finite() || days <= 1.0 {
        return None;
    }
    let whole_days = days.floor() as i64;
    let unix_days = whole_days.checked_add(25_569)?;
    let (year, month, day) = civil_from_days(unix_days);
    let fraction = (days - whole_days as f64) * 86_400.0;
    let seconds = fraction.floor() as u32;
    let local = SystemTime {
        year: year as u16,
        month: month as u16,
        day: day as u16,
        hour: (seconds / 3600) as u16,
        minute: (seconds / 60 % 60) as u16,
        second: (seconds % 60) as u16,
        milliseconds: ((fraction - seconds as f64) * 1000.0).round() as u16,
    };
    let mut utc = SystemTime::default();
    let ok = unsafe { TzSpecificLocalTimeToSystemTime(&local, &mut utc) };
    if ok == 0 {
        return None;
    }
    let days = days_from_civil(
        i32::from(utc.year),
        u32::from(utc.month),
        u32::from(utc.day),
    );
    let ticks = days
        .checked_mul(864_000_000_000)?
        .checked_add(i64::from(utc.hour) * 3_600_000_000_000)?
        .checked_add(i64::from(utc.minute) * 60_000_000_000)?
        .checked_add(i64::from(utc.second) * 10_000_000)?
        .checked_add(i64::from(utc.milliseconds) * 10_000)?;
    DotNetDateTime::from_ticks(ticks)
}

fn days_from_civil(mut year: i32, month: u32, day: u32) -> i64 {
    year -= i32::from(month <= 2);
    let era = if year >= 0 { year } else { year - 399 } / 400;
    let yoe = year - era * 400;
    let mp = i64::from(month) + if month > 2 { -3 } else { 9 };
    let doy = (153 * mp + 2) / 5 + i64::from(day) - 1;
    let doe = yoe as i64 * 365 + yoe as i64 / 4 - yoe as i64 / 100 + doy;
    era as i64 * 146_097 + doe - 719_468
}

fn civil_from_days(days: i64) -> (i32, u32, u32) {
    let days = days + 719_468;
    let era = if days >= 0 { days } else { days - 146_096 } / 146_097;
    let doe = days - era * 146_097;
    let yoe = (doe - doe / 1460 + doe / 36_524 - doe / 146_096) / 365;
    let mut year = yoe + era * 400;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let day = doy - (153 * mp + 2) / 5 + 1;
    let month = mp + if mp < 10 { 3 } else { -9 };
    year += i64::from(month <= 2);
    (year as i32, month as u32, day as u32)
}

#[derive(Debug)]
struct XmlTag {
    name: String,
    parent: Option<usize>,
    content_start: usize,
    close_start: usize,
}

fn parse_task_xml_tags(xml: &str) -> Result<Vec<XmlTag>, String> {
    let bytes = xml.as_bytes();
    let mut tags: Vec<XmlTag> = Vec::new();
    let mut stack: Vec<usize> = Vec::new();
    let mut position = 0_usize;
    let mut root_seen = false;
    while position < bytes.len() {
        let Some(relative) = xml[position..].find('<') else {
            break;
        };
        let start = position + relative;
        if bytes[start..].starts_with(b"<!--") || bytes[start..].starts_with(b"<!") {
            return Err("DTD, komentáře a deklarace nejsou povoleny".to_string());
        }
        if bytes[start..].starts_with(b"<?") {
            if !stack.is_empty() || xml[..start].trim().is_empty() {
                let Some(end) = xml[start + 2..].find("?>") else {
                    return Err("neplatná XML deklarace".to_string());
                };
                position = start + 2 + end + 2;
                continue;
            }
            return Err("XML processing instruction mimo hlavičku".to_string());
        }
        let closing = bytes.get(start + 1) == Some(&b'/');
        let mut cursor = start + if closing { 2 } else { 1 };
        let name_start = cursor;
        while cursor < bytes.len()
            && (bytes[cursor].is_ascii_alphanumeric()
                || matches!(bytes[cursor], b'_' | b'-' | b':' | b'.'))
        {
            cursor += 1;
        }
        if cursor == name_start {
            return Err("neplatný XML tag".to_string());
        }
        let name = xml[name_start..cursor]
            .rsplit(':')
            .next()
            .unwrap_or_default()
            .to_string();
        if closing {
            if bytes.get(cursor) != Some(&b'>') {
                return Err("neplatný uzavírací XML tag".to_string());
            }
            let Some(open) = stack.pop() else {
                return Err("XML tag nemá odpovídající otevření".to_string());
            };
            if tags[open].name != name {
                return Err("XML tagy nejsou správně vnořené".to_string());
            }
            tags[open].close_start = start;
            position = cursor + 1;
            continue;
        }
        let parent = stack.last().copied();
        if parent.is_none() {
            if root_seen {
                return Err("XML má více root elementů".to_string());
            }
            root_seen = true;
        }
        let mut quote = None;
        while cursor < bytes.len() {
            let byte = bytes[cursor];
            if let Some(active) = quote {
                if byte == active {
                    quote = None;
                }
            } else {
                match byte {
                    b'\'' | b'"' => quote = Some(byte),
                    b'>' => break,
                    b'<' => return Err("neplatný znak v XML atributu".to_string()),
                    _ => {}
                }
            }
            cursor += 1;
        }
        if cursor >= bytes.len() || quote.is_some() {
            return Err("nedokončený XML tag".to_string());
        }
        let trimmed = &xml[cursor.saturating_sub(1)..cursor];
        let self_closing = trimmed == "/";
        let content_start = cursor + 1;
        let index = tags.len();
        tags.push(XmlTag {
            name: name.clone(),
            parent,
            content_start,
            close_start: if self_closing {
                content_start
            } else {
                xml.len()
            },
        });
        if name == "Task" && parent.is_none() {
            root_seen = true;
        }
        if !self_closing {
            stack.push(index);
        }
        position = cursor + 1;
    }
    if !stack.is_empty() || !root_seen {
        return Err("XML není kompletní".to_string());
    }
    Ok(tags)
}

fn task_trigger_block_reason(
    xml: &str,
    next_run: Option<DotNetDateTime>,
    now: DotNetDateTime,
) -> Option<String> {
    if xml.trim().is_empty() || xml.len() > 262_144 {
        return Some("definice tasku chybí nebo je příliš velká".to_string());
    }
    let Some(next) = next_run else {
        return Some("příští běh tasku není známý".to_string());
    };
    if next.ticks()
        <= now
            .saturating_add_seconds(TASK_MIN_NEXT_RUN_SECONDS)
            .ticks()
    {
        return Some("task běží brzy, je overdue nebo má neplatný čas".to_string());
    }
    let tags = match parse_task_xml_tags(xml) {
        Ok(tags) => tags,
        Err(error) => return Some(error),
    };
    let Some(root) = tags
        .first()
        .filter(|tag| tag.parent.is_none() && tag.name == "Task")
    else {
        return Some("kořen XML není Task".to_string());
    };
    let triggers: Vec<usize> = tags
        .iter()
        .enumerate()
        .filter(|(index, tag)| tag.parent == Some(0) && tag.name == "Triggers" && *index != 0)
        .map(|(index, _)| index)
        .collect();
    if triggers.len() != 1 || root.name != "Task" {
        return Some("task nemá právě jednu Triggers sekci".to_string());
    }
    let triggers_index = triggers[0];
    let mut schedulable = 0;
    for (index, tag) in tags.iter().enumerate() {
        if tag.parent != Some(triggers_index) {
            continue;
        }
        if !matches!(tag.name.as_str(), "CalendarTrigger" | "TimeTrigger") {
            return Some("nepředvídatelný nebo neznámý trigger".to_string());
        }
        let enabled: Vec<usize> = tags
            .iter()
            .enumerate()
            .filter(|(_, child_tag)| child_tag.parent == Some(index) && child_tag.name == "Enabled")
            .map(|(child, _)| child)
            .collect();
        if enabled.len() > 1 {
            return Some("trigger má více Enabled elementů".to_string());
        }
        if let Some(enabled_index) = enabled.first() {
            let enabled_tag = &tags[*enabled_index];
            let value = xml[enabled_tag.content_start..enabled_tag.close_start].trim();
            if value.eq_ignore_ascii_case("false") {
                continue;
            }
            if !value.eq_ignore_ascii_case("true") {
                return Some("trigger má neplatnou hodnotu Enabled".to_string());
            }
        }
        schedulable += 1;
    }
    if schedulable > 0 {
        None
    } else {
        Some("task nemá povolený předvídatelný trigger".to_string())
    }
}

impl AiSystemResourceManagerService {
    fn observe_service(&self, name: &str) -> io::Result<ServiceObservation> {
        let registry = self.read_service_registry(name)?;
        validate_service_provenance(&registry)
            .map_err(|reason| io::Error::new(io::ErrorKind::PermissionDenied, reason))?;
        let (service_type, start) = self.query_service_config(name)?;
        let registry_start = registry
            .start
            .ok_or_else(|| invalid("služba nemá Start v registry"))?;
        let direct_start = read_service_start(name)?;
        if start as i32 != registry_start
            || direct_start != registry_start
            || registry.service_type != Some(service_type)
        {
            return Err(invalid(
                "konfigurace služby není konzistentní mezi SCM a registry",
            ));
        }
        let status = query_service_status(name)?;
        if !(1..=7).contains(&status.current_state) {
            return Err(invalid("služba má neznámý runtime stav"));
        }
        Ok(ServiceObservation {
            status: status.current_state,
            controls_accepted: status.controls_accepted,
            start: registry_start,
        })
    }

    fn service_candidate_reason(
        &self,
        name: &str,
        observed: &ServiceObservation,
    ) -> io::Result<()> {
        if observed.status != SERVICE_RUNNING {
            return Err(invalid(
                "služba není běžící a nemá měřitelný kandidátský benefit",
            ));
        }
        if observed.controls_accepted & SERVICE_ACCEPT_STOP == 0 {
            return Err(invalid("služba nepodporuje bezpečné zastavení"));
        }
        if !self.service_dependents(name)?.is_empty() {
            return Err(invalid("služba má aktivní nebo neznámé dependenty"));
        }
        Ok(())
    }

    fn observe_driver(&self, name: &str) -> io::Result<DriverObservation> {
        let registry = self.read_service_registry(name)?;
        validate_driver_provenance(&registry)
            .map_err(|reason| io::Error::new(io::ErrorKind::PermissionDenied, reason))?;
        let start = registry
            .start
            .ok_or_else(|| invalid("driver nemá Start v registry"))?;
        let direct_start = read_service_start(name)?;
        let service_type = registry
            .service_type
            .ok_or_else(|| invalid("driver nemá Type v registry"))?;
        if direct_start != start {
            return Err(invalid(
                "driver Start není konzistentní s registry snapshot",
            ));
        }
        let status = query_service_status(name)?;
        if !(1..=7).contains(&status.current_state) {
            return Err(invalid("driver má neznámý runtime stav"));
        }
        Ok(DriverObservation {
            attached: registry.enum_count.unwrap_or(0) != 0,
            status: status.current_state,
            start,
            service_type,
        })
    }

    fn driver_candidate_reason(observed: &DriverObservation) -> io::Result<()> {
        if !matches!(observed.start, 2 | 3) {
            return Err(invalid("driver není v Automatic/Demand stavu"));
        }
        if observed.status != SERVICE_STOPPED {
            return Err(invalid("driver není zastavený"));
        }
        if observed.attached {
            return Err(invalid("driver má připojené zařízení"));
        }
        if observed.service_type != 1 {
            return Err(invalid("driver nemá kernel driver type"));
        }
        Ok(())
    }

    fn task_definition_safe(&self, path: &str, next_run: Option<DotNetDateTime>) -> io::Result<()> {
        let xml = match self.native.get_task_xml(path) {
            crate::native::TaskXmlRead::Found(xml) => xml,
            crate::native::TaskXmlRead::Missing => {
                return Err(invalid("task není registrovaný"));
            }
            crate::native::TaskXmlRead::Refused(code) => {
                return Err(io::Error::other(format!(
                    "Task Scheduler odmítl XML tasku {path:?}: {code:#010x}"
                )));
            }
            crate::native::TaskXmlRead::NoVerdict => {
                return Err(invalid("XML tasku nemá verdikt"));
            }
        };
        if let Some(reason) = task_trigger_block_reason(&xml, next_run, DotNetDateTime::utc_now()) {
            return Err(invalid(reason));
        }
        Ok(())
    }

    fn task_candidate_reason(&self, path: &str, observed: &TaskObservation) -> io::Result<()> {
        let now = DotNetDateTime::utc_now();
        if !observed.enabled {
            return Err(invalid("task není povolený"));
        }
        if observed.running {
            return Err(invalid("task právě běží"));
        }
        if observed.last_run.is_some_and(|last| {
            last.ticks()
                > now
                    .ticks()
                    .saturating_sub(TASK_MIN_LAST_RUN_AGE_SECONDS * 10_000_000)
        }) {
            return Err(invalid("task běžel nedávno nebo má budoucí LastRunTime"));
        }
        self.task_definition_safe(path, observed.next_run)
    }

    fn start_service_trial(
        &mut self,
        index: usize,
        name: &str,
        baseline: f64,
        baseline_ram: Option<f64>,
        token: &CancellationToken,
    ) -> io::Result<()> {
        let observed = self.observe_service(name)?;
        self.service_candidate_reason(name, &observed)?;
        let prior = self.items[index].clone();
        let now = DotNetDateTime::utc_now();
        let mut intent = prior.clone();
        intent.managed = true;
        intent.sleeping = true;
        intent.blocked_reason.clear();
        intent.original_service_start = Some(observed.start);
        intent.was_running_before = observed.status == SERVICE_RUNNING;
        intent.baseline_load_percent = Some(baseline);
        intent.baseline_available_ram_mib = baseline_ram;
        intent.verification_started_utc = Some(now);
        intent.verification_last_sample_utc = None;
        intent.verification_samples = 0;
        intent.verification_load_total = 0.0;
        intent.verification_load_min = None;
        intent.verification_load_max = None;
        intent.verification_memory_samples = 0;
        intent.verification_memory_total_mib = 0.0;
        intent.verification_memory_min_mib = None;
        intent.verification_memory_max_mib = None;
        intent.verification_phase = "CandidateB".to_string();
        intent.pending_mutation = "ServiceStop".to_string();
        intent.last_action = "Candidate B WAL".to_string();
        intent.last_changed_utc = Some(now);
        self.begin_mutation(index, intent, token)?;

        let fresh = match self.observe_service(name).and_then(|observed| {
            self.service_candidate_reason(name, &observed)?;
            Ok(observed)
        }) {
            Ok(observed) => observed,
            Err(error) => {
                self.abort_mutation(index, prior)?;
                self.items[index].blocked_reason = error.to_string();
                self.dirty = true;
                return Err(error);
            }
        };
        if fresh.start != observed.start || fresh.status != observed.status {
            self.abort_mutation(index, prior)?;
            return Err(invalid("služba se změnila mezi WAL a mutací"));
        }
        if let Err(error) = stop_service(name, token) {
            let cleanup = CancellationToken::new();
            let rollback = self.perform_service_restore(index, &cleanup, false);
            return Err(match rollback {
                Ok(()) => error,
                Err(rollback) => io::Error::new(
                    error.kind(),
                    format!("{error}; rollback selhal: {rollback}"),
                ),
            });
        }
        let expected_start = if observed.start == 2 {
            3
        } else {
            observed.start
        };
        if observed.start == 2 {
            if let Err(error) = write_service_start(name, 3) {
                let cleanup = CancellationToken::new();
                let rollback = self.perform_service_restore(index, &cleanup, false);
                return Err(match rollback {
                    Ok(()) => error,
                    Err(rollback) => io::Error::new(
                        error.kind(),
                        format!("{error}; rollback selhal: {rollback}"),
                    ),
                });
            }
        }
        let readback = match self.observe_service(name) {
            Ok(readback) => readback,
            Err(error) => {
                let cleanup = CancellationToken::new();
                let rollback = self.perform_service_restore(index, &cleanup, false);
                return Err(match rollback {
                    Ok(()) => error,
                    Err(rollback) => io::Error::new(
                        error.kind(),
                        format!("{error}; rollback selhal: {rollback}"),
                    ),
                });
            }
        };
        if readback.status != SERVICE_STOPPED || readback.start != expected_start {
            let cleanup = CancellationToken::new();
            let rollback = self.perform_service_restore(index, &cleanup, false);
            let error = invalid("Candidate B nebyla potvrzena read-backem");
            return Err(match rollback {
                Ok(()) => error,
                Err(rollback) => io::Error::new(
                    error.kind(),
                    format!("{error}; rollback selhal: {rollback}"),
                ),
            });
        }
        let mut completed = self.items[index].clone();
        completed.pending_mutation.clear();
        completed.last_action = "Candidate B potvrzena".to_string();
        completed.last_changed_utc = Some(DotNetDateTime::utc_now());
        self.commit_mutation(index, completed)?;
        self.record_action(
            "service",
            name,
            "Candidate B",
            "stop a Start read-back potvrzeny",
        );
        Ok(())
    }

    fn reapply_service(
        &mut self,
        index: usize,
        name: &str,
        token: &CancellationToken,
    ) -> io::Result<()> {
        let observed = self.observe_service(name)?;
        self.service_candidate_reason(name, &observed)?;
        let original = self.items[index]
            .original_service_start
            .ok_or_else(|| invalid("service ownership nemá original Start"))?;
        if observed.start != original {
            return Err(invalid("reference A nemá original Start"));
        }
        let prior = self.items[index].clone();
        let mut intent = prior.clone();
        intent.pending_mutation = "ServiceReapply".to_string();
        intent.sleeping = true;
        self.begin_mutation(index, intent, token)?;
        let _fresh = match self.observe_service(name).and_then(|observed| {
            self.service_candidate_reason(name, &observed)?;
            if observed.start != original {
                return Err(invalid("reference A se změnila před reapply"));
            }
            Ok(observed)
        }) {
            Ok(observed) => observed,
            Err(error) => {
                self.abort_mutation(index, prior)?;
                return Err(error);
            }
        };
        if let Err(error) = stop_service(name, token) {
            let cleanup = CancellationToken::new();
            let rollback = self.perform_service_restore(index, &cleanup, false);
            return Err(match rollback {
                Ok(()) => error,
                Err(rollback) => io::Error::new(
                    error.kind(),
                    format!("{error}; rollback selhal: {rollback}"),
                ),
            });
        }
        let expected_start = if original == 2 { 3 } else { original };
        if original == 2 {
            if let Err(error) = write_service_start(name, 3) {
                let cleanup = CancellationToken::new();
                let rollback = self.perform_service_restore(index, &cleanup, false);
                return Err(match rollback {
                    Ok(()) => error,
                    Err(rollback) => io::Error::new(
                        error.kind(),
                        format!("{error}; rollback selhal: {rollback}"),
                    ),
                });
            }
        }
        let readback = self.observe_service(name)?;
        if readback.status != SERVICE_STOPPED || readback.start != expected_start {
            let cleanup = CancellationToken::new();
            self.perform_service_restore(index, &cleanup, false)?;
            return Err(invalid("Service reapply nebyl potvrzen read-backem"));
        }
        let mut completed = self.items[index].clone();
        completed.pending_mutation.clear();
        completed.performance_verified = true;
        completed.last_action = "A/B/A benefit potvrzen".to_string();
        completed.last_changed_utc = Some(DotNetDateTime::utc_now());
        self.commit_mutation(index, completed)?;
        self.record_action(
            "service",
            name,
            "verified A/B/A",
            "druhá Candidate B potvrzena",
        );
        Ok(())
    }

    fn restore_service(
        &mut self,
        index: usize,
        token: &CancellationToken,
        externally_needed: bool,
    ) -> io::Result<()> {
        let mut intent = self.items[index].clone();
        intent.pending_mutation = "ServiceRestore".to_string();
        intent.sleeping = true;
        self.begin_mutation(index, intent, token)?;
        self.perform_service_restore(index, token, externally_needed)
    }

    fn perform_service_restore(
        &mut self,
        index: usize,
        token: &CancellationToken,
        externally_needed: bool,
    ) -> io::Result<()> {
        ensure_active(token)?;
        let state = self.items[index].clone();
        let name = state.id.clone();
        let original = state
            .original_service_start
            .ok_or_else(|| invalid("service ownership nemá original Start"))?;
        let observed = self.observe_service(&name)?;
        let expected_candidate = if original == 2 { 3 } else { original };
        let already_original = observed.start == original
            && (if state.was_running_before {
                observed.status == SERVICE_RUNNING
            } else {
                observed.status != SERVICE_RUNNING
            });
        if already_original {
            return self.finish_restore(index, externally_needed, "reference A již byla obnovena");
        }
        if observed.start != expected_candidate {
            return Err(invalid("služba byla změněna zvenčí; AI ji nepřepíše zpět"));
        }
        if !state.was_running_before && observed.status == SERVICE_RUNNING {
            return self.finish_restore(
                index,
                externally_needed,
                "externí běh služby byl zachován",
            );
        }
        if observed.start != original {
            ensure_active(token)?;
            write_service_start(&name, original)?;
        }
        if state.was_running_before && observed.status != SERVICE_RUNNING {
            start_service(&name, token)?;
        }
        let readback = self.observe_service(&name)?;
        if readback.start != original
            || (state.was_running_before && readback.status != SERVICE_RUNNING)
            || (!state.was_running_before && readback.status == SERVICE_RUNNING)
        {
            return Err(invalid("service rollback nebyl potvrzen read-backem"));
        }
        self.finish_restore(
            index,
            externally_needed,
            "original Start a runtime stav potvrzeny",
        )
    }

    fn finish_restore(
        &mut self,
        index: usize,
        externally_needed: bool,
        reason: &str,
    ) -> io::Result<()> {
        let mut completed = release_item_state(self.items[index].clone(), externally_needed);
        completed.last_action = format!("obnoveno: {reason}");
        completed.last_changed_utc = Some(DotNetDateTime::utc_now());
        let kind = completed.kind.clone();
        let id = completed.id.clone();
        self.commit_mutation(index, completed)?;
        self.health.restored = self.health.restored.saturating_add(1);
        self.record_action(&kind, &id, "rollback", reason);
        Ok(())
    }

    fn release_external(&mut self, index: usize, reason: &str) -> io::Result<()> {
        if !self.items[index].pending_mutation.is_empty() {
            return Err(invalid(
                "externí změna během pending mutace vyžaduje recovery, ne tiše uvolnění",
            ));
        }
        let mut completed = release_item_state(self.items[index].clone(), true);
        completed.last_action = format!("externí změna: {reason}");
        completed.last_changed_utc = Some(DotNetDateTime::utc_now());
        let kind = completed.kind.clone();
        let id = completed.id.clone();
        self.commit_mutation(index, completed)?;
        self.record_action(&kind, &id, "external override", reason);
        Ok(())
    }

    fn start_task_trial(
        &mut self,
        index: usize,
        path: &str,
        baseline: f64,
        baseline_ram: Option<f64>,
        token: &CancellationToken,
    ) -> io::Result<()> {
        let observed = self.task_runtime(path)?;
        self.task_candidate_reason(path, &observed)?;
        let prior = self.items[index].clone();
        let now = DotNetDateTime::utc_now();
        let mut intent = prior.clone();
        intent.managed = true;
        intent.sleeping = true;
        intent.blocked_reason.clear();
        intent.original_task_enabled = Some(true);
        intent.was_running_before = false;
        intent.original_task_next_run_utc = observed.next_run;
        intent.baseline_load_percent = Some(baseline);
        intent.baseline_available_ram_mib = baseline_ram;
        intent.verification_started_utc = Some(now);
        intent.verification_last_sample_utc = None;
        intent.verification_samples = 0;
        intent.verification_load_total = 0.0;
        intent.verification_load_min = None;
        intent.verification_load_max = None;
        intent.verification_memory_samples = 0;
        intent.verification_memory_total_mib = 0.0;
        intent.verification_memory_min_mib = None;
        intent.verification_memory_max_mib = None;
        intent.verification_phase = "CandidateB".to_string();
        intent.pending_mutation = "TaskDisable".to_string();
        intent.last_action = "Candidate B WAL".to_string();
        intent.last_changed_utc = Some(now);
        self.begin_mutation(index, intent, token)?;

        let fresh = match self.task_runtime(path).and_then(|observed| {
            self.task_candidate_reason(path, &observed)?;
            Ok(observed)
        }) {
            Ok(observed) => observed,
            Err(error) => {
                self.abort_mutation(index, prior)?;
                self.items[index].blocked_reason = error.to_string();
                self.dirty = true;
                return Err(error);
            }
        };
        if let Err(error) = self.set_task_enabled(path, false) {
            let cleanup = CancellationToken::new();
            let rollback = self.perform_task_restore(index, &cleanup, false);
            return Err(match rollback {
                Ok(()) => error,
                Err(rollback) => io::Error::new(
                    error.kind(),
                    format!("{error}; rollback selhal: {rollback}"),
                ),
            });
        }
        let after = match self.task_runtime(path) {
            Ok(after) => after,
            Err(error) => {
                let cleanup = CancellationToken::new();
                let rollback = self.perform_task_restore(index, &cleanup, false);
                return Err(match rollback {
                    Ok(()) => error,
                    Err(rollback) => io::Error::new(
                        error.kind(),
                        format!("{error}; rollback selhal: {rollback}"),
                    ),
                });
            }
        };
        if after.enabled || after.running || !same_last_run(fresh.last_run, after.last_run) {
            let cleanup = CancellationToken::new();
            let rollback = self.perform_task_restore(index, &cleanup, false);
            let error = invalid("Task Disable nebyl potvrzen čistým read-backem");
            return Err(match rollback {
                Ok(()) => error,
                Err(rollback) => io::Error::new(
                    error.kind(),
                    format!("{error}; rollback selhal: {rollback}"),
                ),
            });
        }
        let mut completed = self.items[index].clone();
        completed.pending_mutation.clear();
        completed.last_action = "Candidate B potvrzena".to_string();
        completed.last_changed_utc = Some(DotNetDateTime::utc_now());
        self.commit_mutation(index, completed)?;
        self.record_action(
            "task",
            path,
            "Candidate B",
            "Enabled=false a LastRunTime read-back potvrzeny",
        );
        Ok(())
    }

    fn restore_task(
        &mut self,
        index: usize,
        token: &CancellationToken,
        externally_needed: bool,
    ) -> io::Result<()> {
        let mut intent = self.items[index].clone();
        intent.pending_mutation = "TaskRestore".to_string();
        intent.sleeping = true;
        self.begin_mutation(index, intent, token)?;
        self.perform_task_restore(index, token, externally_needed)
    }

    fn perform_task_restore(
        &mut self,
        index: usize,
        token: &CancellationToken,
        externally_needed: bool,
    ) -> io::Result<()> {
        ensure_active(token)?;
        let state = self.items[index].clone();
        let path = state.id.clone();
        let observed = self.task_runtime(&path)?;
        if observed.enabled {
            return self.finish_restore(index, externally_needed, "Enabled=true již bylo obnoveno");
        }
        ensure_active(token)?;
        self.set_task_enabled(&path, true)?;
        let readback = self.task_runtime(&path)?;
        if !readback.enabled {
            return Err(invalid("Task rollback nebyl potvrzen read-backem"));
        }
        self.finish_restore(index, externally_needed, "Enabled=true potvrzeno")
    }

    fn reapply_task(
        &mut self,
        index: usize,
        path: &str,
        token: &CancellationToken,
    ) -> io::Result<()> {
        let observed = self.task_runtime(path)?;
        self.task_candidate_reason(path, &observed)?;
        let prior = self.items[index].clone();
        let mut intent = prior.clone();
        intent.pending_mutation = "TaskReapply".to_string();
        intent.sleeping = true;
        self.begin_mutation(index, intent, token)?;
        let fresh = match self.task_runtime(path).and_then(|observed| {
            self.task_candidate_reason(path, &observed)?;
            Ok(observed)
        }) {
            Ok(observed) => observed,
            Err(error) => {
                self.abort_mutation(index, prior)?;
                return Err(error);
            }
        };
        self.set_task_enabled(path, false)?;
        let after = self.task_runtime(path)?;
        if after.enabled || after.running || !same_last_run(fresh.last_run, after.last_run) {
            let cleanup = CancellationToken::new();
            self.perform_task_restore(index, &cleanup, false)?;
            return Err(invalid("Task reapply nebyl potvrzen read-backem"));
        }
        let mut completed = self.items[index].clone();
        completed.pending_mutation.clear();
        completed.performance_verified = true;
        completed.last_action = "A/B/A benefit potvrzen".to_string();
        completed.last_changed_utc = Some(DotNetDateTime::utc_now());
        self.commit_mutation(index, completed)?;
        self.record_action(
            "task",
            path,
            "verified A/B/A",
            "druhá Candidate B potvrzena",
        );
        Ok(())
    }

    fn start_driver_trial(
        &mut self,
        index: usize,
        name: &str,
        baseline: f64,
        baseline_ram: Option<f64>,
        token: &CancellationToken,
    ) -> io::Result<()> {
        let observed = self.observe_driver(name)?;
        Self::driver_candidate_reason(&observed)?;
        let prior = self.items[index].clone();
        let now = DotNetDateTime::utc_now();
        let mut intent = prior.clone();
        intent.managed = true;
        intent.sleeping = true;
        intent.blocked_reason.clear();
        intent.original_service_start = Some(observed.start);
        intent.was_running_before = false;
        intent.baseline_load_percent = Some(baseline);
        intent.baseline_available_ram_mib = baseline_ram;
        intent.verification_started_utc = Some(now);
        intent.verification_last_sample_utc = None;
        intent.verification_samples = 0;
        intent.verification_load_total = 0.0;
        intent.verification_load_min = None;
        intent.verification_load_max = None;
        intent.verification_memory_samples = 0;
        intent.verification_memory_total_mib = 0.0;
        intent.verification_memory_min_mib = None;
        intent.verification_memory_max_mib = None;
        intent.verification_phase = "CandidateB".to_string();
        intent.pending_mutation = "DriverDisable".to_string();
        intent.last_action = "Candidate B WAL".to_string();
        intent.last_changed_utc = Some(now);
        self.begin_mutation(index, intent, token)?;
        let fresh = match self.observe_driver(name).and_then(|observed| {
            Self::driver_candidate_reason(&observed)?;
            Ok(observed)
        }) {
            Ok(observed) => observed,
            Err(error) => {
                self.abort_mutation(index, prior)?;
                self.items[index].blocked_reason = error.to_string();
                self.dirty = true;
                return Err(error);
            }
        };
        if fresh.start != observed.start {
            self.abort_mutation(index, prior)?;
            return Err(invalid("driver se změnil mezi WAL a mutací"));
        }
        if let Err(error) = write_service_start(name, 4) {
            let cleanup = CancellationToken::new();
            let rollback = self.perform_driver_restore(index, &cleanup, false);
            return Err(match rollback {
                Ok(()) => error,
                Err(rollback) => io::Error::new(
                    error.kind(),
                    format!("{error}; rollback selhal: {rollback}"),
                ),
            });
        }
        let readback = match self.observe_driver(name) {
            Ok(readback) => readback,
            Err(error) => {
                let cleanup = CancellationToken::new();
                let rollback = self.perform_driver_restore(index, &cleanup, false);
                return Err(match rollback {
                    Ok(()) => error,
                    Err(rollback) => io::Error::new(
                        error.kind(),
                        format!("{error}; rollback selhal: {rollback}"),
                    ),
                });
            }
        };
        if readback.start != 4 {
            let cleanup = CancellationToken::new();
            self.perform_driver_restore(index, &cleanup, false)?;
            return Err(invalid("Driver Disable nebyl potvrzen read-backem"));
        }
        let mut completed = self.items[index].clone();
        completed.pending_mutation.clear();
        completed.last_action = "Candidate B potvrzena".to_string();
        completed.last_changed_utc = Some(DotNetDateTime::utc_now());
        self.commit_mutation(index, completed)?;
        self.record_action("driver", name, "Candidate B", "Start=4 potvrzeno");
        Ok(())
    }

    fn restore_driver(
        &mut self,
        index: usize,
        token: &CancellationToken,
        externally_needed: bool,
    ) -> io::Result<()> {
        let mut intent = self.items[index].clone();
        intent.pending_mutation = "DriverRestore".to_string();
        intent.sleeping = true;
        self.begin_mutation(index, intent, token)?;
        self.perform_driver_restore(index, token, externally_needed)
    }

    fn perform_driver_restore(
        &mut self,
        index: usize,
        token: &CancellationToken,
        externally_needed: bool,
    ) -> io::Result<()> {
        ensure_active(token)?;
        let state = self.items[index].clone();
        let name = state.id.clone();
        let original = state
            .original_service_start
            .ok_or_else(|| invalid("driver ownership nemá original Start"))?;
        let mut observed = self.observe_driver(&name)?;
        if observed.start == original {
            return self.finish_restore(index, externally_needed, "original Start již byl obnoven");
        }
        if observed.start != 4 {
            return Err(invalid("driver byl změněn zvenčí; AI ho nepřepíše zpět"));
        }
        ensure_active(token)?;
        write_service_start(&name, original)?;
        observed = self.observe_driver(&name)?;
        if observed.start != original {
            return Err(invalid("Driver rollback nebyl potvrzen read-backem"));
        }
        self.finish_restore(index, externally_needed, "original Start potvrzen")
    }

    fn reapply_driver(
        &mut self,
        index: usize,
        name: &str,
        token: &CancellationToken,
    ) -> io::Result<()> {
        let observed = self.observe_driver(name)?;
        Self::driver_candidate_reason(&observed)?;
        let mut intent = self.items[index].clone();
        intent.pending_mutation = "DriverReapply".to_string();
        intent.sleeping = true;
        self.begin_mutation(index, intent, token)?;
        write_service_start(name, 4)?;
        let readback = self.observe_driver(name)?;
        if readback.start != 4 {
            let cleanup = CancellationToken::new();
            self.perform_driver_restore(index, &cleanup, false)?;
            return Err(invalid("Driver reapply nebyl potvrzen read-backem"));
        }
        let mut completed = self.items[index].clone();
        completed.pending_mutation.clear();
        completed.performance_verified = true;
        completed.last_action = "A/B/A benefit potvrzen".to_string();
        completed.last_changed_utc = Some(DotNetDateTime::utc_now());
        self.commit_mutation(index, completed)?;
        self.record_action(
            "driver",
            name,
            "verified A/B/A",
            "druhá Candidate B potvrzena",
        );
        Ok(())
    }
}

fn same_last_run(left: Option<DotNetDateTime>, right: Option<DotNetDateTime>) -> bool {
    match (left, right) {
        (Some(left), Some(right)) => left.ticks() == right.ticks(),
        (None, None) => true,
        _ => false,
    }
}

fn release_item_state(
    mut state: AiSystemRuntimeItemState,
    externally_needed: bool,
) -> AiSystemRuntimeItemState {
    state.managed = false;
    state.sleeping = false;
    state.pending_mutation.clear();
    state.original_service_start = None;
    state.original_task_enabled = None;
    state.was_running_before = false;
    state.observation_since_utc = None;
    state.baseline_load_percent = None;
    state.baseline_available_ram_mib = None;
    state.verification_started_utc = None;
    state.verification_last_sample_utc = None;
    state.verification_samples = 0;
    state.verification_load_total = 0.0;
    state.performance_verified = false;
    state.verification_phase.clear();
    state.candidate_load_percent = None;
    state.verification_load_min = None;
    state.verification_load_max = None;
    state.candidate_load_min = None;
    state.candidate_load_max = None;
    state.verification_memory_samples = 0;
    state.verification_memory_total_mib = 0.0;
    state.verification_memory_min_mib = None;
    state.verification_memory_max_mib = None;
    state.verification_last_memory_snapshot_utc = None;
    state.candidate_memory_samples = 0;
    state.candidate_available_ram_mib = None;
    state.candidate_memory_min_mib = None;
    state.candidate_memory_max_mib = None;
    state.rollbacks = state.rollbacks.saturating_add(1);
    let cooldown_minutes = if externally_needed {
        360
    } else {
        10_i64.saturating_mul(state.rollbacks as i64)
    };
    state.cooldown_until_utc =
        Some(DotNetDateTime::utc_now().saturating_add_seconds(cooldown_minutes * 60));
    state
}

impl AiSystemResourceManagerService {
    fn evaluate_safe_window(
        &mut self,
        input: &AiSystemTickInput,
        config: &AiSystemRuntimeConfig,
    ) -> SafeWindowVerdict {
        self.safe_window_gate.evaluate_at(
            config.enabled,
            config.self_optimization_enabled,
            input.cpu_load_percent,
            input.game_active,
            input.smoothness_allows_experiment,
            Instant::now(),
        )
    }

    fn category_enabled(config: &AiSystemRuntimeConfig, kind: &str) -> bool {
        match kind {
            "service" => config.services_enabled,
            "task" => config.scheduled_tasks_enabled,
            "driver" => config.optional_devices_enabled,
            _ => false,
        }
    }

    fn restore_one(
        &mut self,
        index: usize,
        token: &CancellationToken,
        externally_needed: bool,
    ) -> io::Result<()> {
        match self.items[index].kind.to_ascii_lowercase().as_str() {
            "service" => self.restore_service(index, token, externally_needed),
            "task" => self.restore_task(index, token, externally_needed),
            "driver" => self.restore_driver(index, token, externally_needed),
            _ => Err(invalid("ownership journal má neznámý kind")),
        }
    }

    fn restore_all_owned(&mut self, token: &CancellationToken) -> io::Result<()> {
        let keys: Vec<String> = self
            .items
            .iter()
            .filter(|item| item.managed || item.sleeping || !item.pending_mutation.is_empty())
            .map(|item| item_key(&item.kind, &item.id))
            .collect();
        let mut first_error = None;
        for key in keys {
            let Some(index) = self
                .items
                .iter()
                .position(|item| item_key(&item.kind, &item.id) == key)
            else {
                self.recovery_keys.remove(&key);
                continue;
            };
            if let Err(error) = self.restore_one(index, token, true) {
                if first_error.is_none() {
                    first_error = Some(error);
                }
            }
        }
        match first_error {
            Some(error) => Err(error),
            None => Ok(()),
        }
    }

    fn recover_interrupted(&mut self, token: &CancellationToken) {
        let keys: Vec<String> = self.recovery_keys.iter().cloned().collect();
        for key in keys {
            let Some(index) = self
                .items
                .iter()
                .position(|item| item_key(&item.kind, &item.id) == key)
            else {
                self.recovery_keys.remove(&key);
                continue;
            };
            if !self.items[index].managed && !self.items[index].pending_mutation.is_empty() {
                self.health.last_error =
                    "ownership journal obsahuje pending mutaci bez vlastníka; recovery je blokován"
                        .to_string();
                continue;
            }
            let result = if !self.items[index].pending_mutation.is_empty() {
                match self.items[index].kind.to_ascii_lowercase().as_str() {
                    "service" => self.perform_service_restore(index, token, true),
                    "task" => self.perform_task_restore(index, token, true),
                    "driver" => self.perform_driver_restore(index, token, true),
                    _ => Err(invalid("ownership journal má neznámý kind")),
                }
            } else if self.items[index].sleeping {
                self.restore_one(index, token, true)
            } else {
                self.release_external(index, "po restartu nebyl důvěryhodný A/B/A baseline")
            };
            if let Err(error) = result {
                self.health.last_error = error.to_string();
            }
        }
        self.recovery_required = !self.recovery_keys.is_empty()
            || self
                .items
                .iter()
                .any(|item| !item.pending_mutation.is_empty());
    }

    fn managed_state_matches(&self, state: &AiSystemRuntimeItemState) -> io::Result<bool> {
        match state.kind.to_ascii_lowercase().as_str() {
            "service" => {
                let original = state
                    .original_service_start
                    .ok_or_else(|| invalid("service ownership nemá original Start"))?;
                let observed = self.observe_service(&state.id)?;
                let expected_start = if state.sleeping && original == 2 {
                    3
                } else {
                    original
                };
                let expected_running = !state.sleeping && state.was_running_before;
                Ok(observed.start == expected_start
                    && (observed.status == SERVICE_RUNNING) == expected_running)
            }
            "task" => {
                let observed = self.task_runtime(&state.id)?;
                Ok(observed.enabled == !state.sleeping && !observed.running)
            }
            "driver" => {
                let original = state
                    .original_service_start
                    .ok_or_else(|| invalid("driver ownership nemá original Start"))?;
                let observed = self.observe_driver(&state.id)?;
                Ok(observed.start == if state.sleeping { 4 } else { original }
                    && observed.status == SERVICE_STOPPED)
            }
            _ => Err(invalid("ownership journal má neznámý kind")),
        }
    }

    fn hold_expired(state: &AiSystemRuntimeItemState) -> bool {
        let hold_seconds = match state.kind.to_ascii_lowercase().as_str() {
            "service" => 6 * 60 * 60,
            "driver" | "task" => DRIVER_MAX_HOLD_SECONDS,
            _ => 0,
        };
        let changed = state
            .last_changed_utc
            .or(state.verification_started_utc)
            .unwrap_or(DotNetDateTime::MIN_VALUE);
        DotNetDateTime::utc_now()
            .ticks()
            .saturating_sub(changed.ticks())
            > hold_seconds * 10_000_000
    }

    fn trial_time_valid(state: &AiSystemRuntimeItemState) -> bool {
        let now = DotNetDateTime::utc_now();
        let Some(started) = state.verification_started_utc else {
            return false;
        };
        let elapsed = now.ticks().saturating_sub(started.ticks());
        if started.ticks() > now.ticks() || elapsed > MAX_PHASE_SECONDS * 10_000_000 {
            return false;
        }
        if state.verification_samples == 0 {
            return state.verification_last_sample_utc.is_none()
                && elapsed <= MAX_SAMPLE_SILENCE_SECONDS * 10_000_000;
        }
        if !(1..=REQUIRED_SAMPLES).contains(&state.verification_samples) {
            return false;
        }
        let Some(last) = state.verification_last_sample_utc else {
            return false;
        };
        last.ticks() >= started.ticks()
            && last.ticks() <= now.ticks()
            && now.ticks().saturating_sub(last.ticks()) <= MAX_SAMPLE_SILENCE_SECONDS * 10_000_000
    }

    fn collect_trial_sample(&mut self, index: usize, load: f64, ram: Option<f64>) {
        let state = &mut self.items[index];
        state.verification_samples = state.verification_samples.saturating_add(1);
        state.verification_load_total += load;
        state.verification_load_min = Some(
            state
                .verification_load_min
                .map_or(load, |minimum| minimum.min(load)),
        );
        state.verification_load_max = Some(
            state
                .verification_load_max
                .map_or(load, |maximum| maximum.max(load)),
        );
        state.verification_last_sample_utc = Some(DotNetDateTime::utc_now());
        if let Some(ram) = ram {
            state.verification_memory_samples = state.verification_memory_samples.saturating_add(1);
            state.verification_memory_total_mib += ram;
            state.verification_memory_min_mib = Some(
                state
                    .verification_memory_min_mib
                    .map_or(ram, |minimum| minimum.min(ram)),
            );
            state.verification_memory_max_mib = Some(
                state
                    .verification_memory_max_mib
                    .map_or(ram, |maximum| maximum.max(ram)),
            );
            state.verification_last_memory_snapshot_utc = Some(DotNetDateTime::utc_now());
        }
        self.dirty = true;
    }

    fn transition_to_reference(
        &mut self,
        index: usize,
        token: &CancellationToken,
    ) -> io::Result<()> {
        let state = self.items[index].clone();
        let candidate_mean = state.verification_load_total / state.verification_samples as f64;
        let candidate_memory_mean = (state.verification_memory_samples > 0).then(|| {
            state.verification_memory_total_mib / state.verification_memory_samples as f64
        });
        self.restore_one(index, token, false)?;
        let Some(reference_index) = self.item_index(&state.kind, &state.id) else {
            return Err(invalid("ownership zmizela při přechodu do Reference A"));
        };
        let now = DotNetDateTime::utc_now();
        let mut reference = self.items[reference_index].clone();
        reference.managed = true;
        reference.sleeping = false;
        reference.original_service_start = state.original_service_start;
        reference.original_task_enabled = state.original_task_enabled;
        reference.was_running_before = state.was_running_before;
        reference.baseline_load_percent = state.baseline_load_percent;
        reference.baseline_available_ram_mib = state.baseline_available_ram_mib;
        reference.candidate_load_percent = Some(candidate_mean);
        reference.candidate_load_min = state.verification_load_min;
        reference.candidate_load_max = state.verification_load_max;
        reference.candidate_memory_samples = state.verification_memory_samples;
        reference.candidate_available_ram_mib = candidate_memory_mean;
        reference.candidate_memory_min_mib = state.verification_memory_min_mib;
        reference.candidate_memory_max_mib = state.verification_memory_max_mib;
        reference.verification_started_utc = Some(now);
        reference.verification_last_sample_utc = None;
        reference.verification_samples = 0;
        reference.verification_load_total = 0.0;
        reference.verification_load_min = None;
        reference.verification_load_max = None;
        reference.verification_memory_samples = 0;
        reference.verification_memory_total_mib = 0.0;
        reference.verification_memory_min_mib = None;
        reference.verification_memory_max_mib = None;
        reference.verification_last_memory_snapshot_utc = None;
        reference.verification_phase = "ReferenceA".to_string();
        reference.pending_mutation.clear();
        reference.rollbacks = state.rollbacks;
        reference.cooldown_until_utc = None;
        reference.last_action = "Reference A".to_string();
        reference.last_changed_utc = Some(now);
        self.items[reference_index] = reference;
        self.dirty = true;
        self.record_action(
            &state.kind,
            &state.id,
            "Reference A",
            "Candidate B byla obnovena",
        );
        Ok(())
    }

    fn ram_regression(state: &AiSystemRuntimeItemState) -> bool {
        if state.verification_memory_samples < REQUIRED_SAMPLES
            || state.candidate_memory_samples < REQUIRED_SAMPLES
        {
            return false;
        }
        let (Some(candidate_min), Some(candidate_max)) = (
            state.candidate_memory_min_mib,
            state.candidate_memory_max_mib,
        ) else {
            return false;
        };
        let (Some(reference_min), Some(reference_max)) = (
            state.verification_memory_min_mib,
            state.verification_memory_max_mib,
        ) else {
            return false;
        };
        let Some(baseline) = state.baseline_available_ram_mib else {
            return false;
        };
        let candidate = state.candidate_available_ram_mib.unwrap_or(f64::NAN);
        let reference =
            state.verification_memory_total_mib / state.verification_memory_samples as f64;
        candidate.is_finite()
            && reference.is_finite()
            && candidate_max - candidate_min <= 64.0
            && reference_max - reference_min <= 64.0
            && (candidate - baseline).abs() <= 128.0
            && (reference - baseline).abs() <= 128.0
            && candidate - reference >= 256.0
    }

    fn ram_benefit(state: &AiSystemRuntimeItemState) -> Option<f64> {
        if state.verification_memory_samples < REQUIRED_SAMPLES
            || state.candidate_memory_samples < REQUIRED_SAMPLES
        {
            return None;
        }
        let candidate_min = state.candidate_memory_min_mib?;
        let candidate_max = state.candidate_memory_max_mib?;
        let reference_min = state.verification_memory_min_mib?;
        let reference_max = state.verification_memory_max_mib?;
        let baseline = state.baseline_available_ram_mib?;
        let candidate = state.candidate_available_ram_mib?;
        let reference =
            state.verification_memory_total_mib / state.verification_memory_samples as f64;
        let benefit = candidate - reference;
        (candidate.is_finite()
            && reference.is_finite()
            && candidate_max - candidate_min <= 64.0
            && reference_max - reference_min <= 64.0
            && (candidate - baseline).abs() <= 256.0
            && (reference - baseline).abs() <= 256.0
            && benefit >= MIN_RAM_BENEFIT_MIB)
            .then_some(benefit)
    }

    fn candidate_b_ram_benefit(state: &AiSystemRuntimeItemState) -> Option<f64> {
        if state.verification_memory_samples < REQUIRED_SAMPLES {
            return None;
        }
        let baseline = state.baseline_available_ram_mib?;
        let min = state.verification_memory_min_mib?;
        let max = state.verification_memory_max_mib?;
        let mean = state.verification_memory_total_mib / state.verification_memory_samples as f64;
        let benefit = mean - baseline;
        (mean.is_finite()
            && max - min <= 64.0
            && benefit >= MIN_RAM_BENEFIT_MIB)
            .then_some(benefit)
    }

    fn finish_verified(&mut self, index: usize, evaluation: FeedbackEvaluation) -> io::Result<()> {
        let state = self.items[index].clone();
        let ram = Self::ram_benefit(&state);
        let now = DotNetDateTime::utc_now();
        let mut completed = state;
        completed.performance_verified = true;
        completed.failed_benefit_trials = 0;
        completed.last_verified_benefit_absolute = evaluation.improvement_absolute;
        completed.last_verified_benefit_percent = evaluation.improvement_percent;
        completed.last_verified_available_ram_benefit_mib = ram;
        completed.last_benefit_verified_utc = Some(now);
        completed.verification_started_utc = None;
        completed.verification_last_sample_utc = None;
        completed.verification_samples = 0;
        completed.verification_load_total = 0.0;
        completed.verification_load_min = None;
        completed.verification_load_max = None;
        completed.verification_phase.clear();
        completed.candidate_load_percent = None;
        completed.candidate_load_min = None;
        completed.candidate_load_max = None;
        completed.baseline_load_percent = None;
        completed.baseline_available_ram_mib = None;
        completed.verification_memory_samples = 0;
        completed.verification_memory_total_mib = 0.0;
        completed.verification_memory_min_mib = None;
        completed.verification_memory_max_mib = None;
        completed.verification_last_memory_snapshot_utc = None;
        completed.candidate_memory_samples = 0;
        completed.candidate_available_ram_mib = None;
        completed.candidate_memory_min_mib = None;
        completed.candidate_memory_max_mib = None;
        completed.pending_mutation.clear();
        completed.last_action = "A/B/A benefit potvrzen".to_string();
        completed.last_changed_utc = Some(now);
        self.health.latest_measured_cpu_benefit_pp = evaluation.improvement_absolute;
        self.health.latest_measured_benefit_percent = evaluation.improvement_percent;
        self.health.latest_verified_target = format!("{} {}", completed.kind, completed.id);
        self.health.latest_verified_at_utc = Some(now);
        self.health.latest_measured_available_ram_benefit_mib = ram;
        self.items[index] = completed;
        self.dirty = true;
        Ok(())
    }

    fn process_managed(
        &mut self,
        input: &AiSystemTickInput,
        config: &AiSystemRuntimeConfig,
        safe: bool,
        token: &CancellationToken,
    ) -> bool {
        let keys: Vec<String> = self
            .items
            .iter()
            .filter(|item| item.managed && item.pending_mutation.is_empty())
            .map(|item| item_key(&item.kind, &item.id))
            .collect();
        let mut mutated = false;
        for key in keys {
            let Some(index) = self
                .items
                .iter()
                .position(|item| item_key(&item.kind, &item.id) == key)
            else {
                continue;
            };
            let state = self.items[index].clone();
            if !Self::category_enabled(config, &state.kind) || !safe {
                let externally_needed =
                    !Self::category_enabled(config, &state.kind) || input.game_active;
                if let Err(error) = self.restore_one(index, token, externally_needed) {
                    self.health.last_error = error.to_string();
                }
                mutated = true;
                continue;
            }
            match self.managed_state_matches(&state) {
                Err(error) => {
                    self.health.last_error = error.to_string();
                    continue;
                }
                Ok(false) => {
                    if let Err(error) =
                        self.release_external(index, "live state neodpovídá ownership")
                    {
                        self.health.last_error = error.to_string();
                    }
                    mutated = true;
                    continue;
                }
                Ok(true) => {}
            }
            if Self::hold_expired(&state) {
                if let Err(error) = self.restore_one(index, token, false) {
                    self.health.last_error = error.to_string();
                }
                mutated = true;
                continue;
            }
            if state.performance_verified && state.sleeping {
                continue;
            }
            if state.verification_phase.is_empty() || !Self::trial_time_valid(&state) {
                if let Err(error) = self.restore_one(index, token, false) {
                    self.health.last_error = error.to_string();
                }
                mutated = true;
                continue;
            }
            if (state.verification_phase.eq_ignore_ascii_case("CandidateB") && !state.sleeping)
                || (state.verification_phase.eq_ignore_ascii_case("ReferenceA") && state.sleeping)
            {
                if let Err(error) = self.restore_one(index, token, false) {
                    self.health.last_error = error.to_string();
                }
                mutated = true;
                continue;
            }
            if self.items[index]
                .verification_last_sample_utc
                .is_some_and(|last| {
                    DotNetDateTime::utc_now()
                        .ticks()
                        .saturating_sub(last.ticks())
                        < MIN_TRIAL_SAMPLE_GAP_SECONDS * 10_000_000
                })
            {
                continue;
            }
            self.collect_trial_sample(index, input.cpu_load_percent, input.available_ram_mib);
            if self.items[index].verification_samples < REQUIRED_SAMPLES {
                continue;
            }
            if self.items[index]
                .verification_phase
                .eq_ignore_ascii_case("CandidateB")
            {
                let evaluation = match self.feedback(
                    self.items[index].baseline_load_percent.unwrap_or(f64::NAN),
                    self.items[index].verification_samples,
                    self.items[index].verification_load_total,
                    self.items[index].verification_load_min,
                    self.items[index].verification_load_max,
                ) {
                    Ok(evaluation) => evaluation,
                    Err(error) => {
                        self.health.last_error = error.to_string();
                        if let Err(restore) = self.restore_one(index, token, false) {
                            self.health.last_error = restore.to_string();
                        }
                        mutated = true;
                        continue;
                    }
                };
                match evaluation.verdict {
                    FeedbackVerdict::Collecting => continue,
                    FeedbackVerdict::Accepted => {
                        if Self::ram_regression(&self.items[index]) {
                            self.items[index].failed_benefit_trials =
                                self.items[index].failed_benefit_trials.saturating_add(1);
                            if let Err(error) = self.restore_one(index, token, false) {
                                self.health.last_error = error.to_string();
                            }
                            mutated = true;
                            continue;
                        }
                        if let Err(error) = self.transition_to_reference(index, token) {
                            self.health.last_error = error.to_string();
                        }
                        mutated = true;
                    }
                    FeedbackVerdict::Rejected | FeedbackVerdict::Unavailable => {
                        let ram_gain = Self::candidate_b_ram_benefit(&self.items[index]);
                        let no_cpu_regression = evaluation.improvement_absolute.is_finite()
                            && evaluation.improvement_absolute >= -0.35;
                        if ram_gain.is_some()
                            && no_cpu_regression
                            && !Self::ram_regression(&self.items[index])
                        {
                            if let Err(error) = self.transition_to_reference(index, token) {
                                self.health.last_error = error.to_string();
                            }
                            mutated = true;
                            continue;
                        }
                        self.items[index].failed_benefit_trials =
                            self.items[index].failed_benefit_trials.saturating_add(1);
                        if let Err(error) = self.restore_one(index, token, false) {
                            self.health.last_error = error.to_string();
                        }
                        mutated = true;
                    }
                }
            } else {
                let candidate = self.items[index].candidate_load_percent.unwrap_or(f64::NAN);
                let evaluation = match self.feedback_aba(
                    self.items[index].baseline_load_percent.unwrap_or(f64::NAN),
                    candidate,
                    self.items[index].verification_samples,
                    self.items[index].verification_load_total,
                    self.items[index].candidate_load_min,
                    self.items[index].candidate_load_max,
                    self.items[index].verification_load_min,
                    self.items[index].verification_load_max,
                ) {
                    Ok(evaluation) => evaluation,
                    Err(error) => {
                        self.health.last_error = error.to_string();
                        if let Err(restore) = self.restore_one(index, token, false) {
                            self.health.last_error = restore.to_string();
                        }
                        mutated = true;
                        continue;
                    }
                };
                match evaluation.verdict {
                    FeedbackVerdict::Collecting => continue,
                    FeedbackVerdict::Accepted => {
                        if Self::ram_regression(&self.items[index]) {
                            if let Err(error) = self.restore_one(index, token, false) {
                                self.health.last_error = error.to_string();
                            }
                            mutated = true;
                            continue;
                        }
                        let kind = self.items[index].kind.clone();
                        let id = self.items[index].id.clone();
                        let reapply = match kind.to_ascii_lowercase().as_str() {
                            "service" => self.reapply_service(index, &id, token),
                            "task" => self.reapply_task(index, &id, token),
                            "driver" => self.reapply_driver(index, &id, token),
                            _ => Err(invalid("ownership journal má neznámý kind")),
                        };
                        match reapply {
                            Ok(()) => {
                                if let Err(error) = self.finish_verified(index, evaluation) {
                                    self.health.last_error = error.to_string();
                                }
                            }
                            Err(error) => {
                                self.health.last_error = error.to_string();
                                if let Err(restore) = self.restore_one(index, token, false) {
                                    self.health.last_error = restore.to_string();
                                }
                            }
                        }
                        mutated = true;
                    }
                    FeedbackVerdict::Rejected | FeedbackVerdict::Unavailable => {
                        let ram_gain = Self::ram_benefit(&self.items[index]);
                        let no_cpu_regression = evaluation.improvement_absolute.is_finite()
                            && evaluation.improvement_absolute >= -0.35;
                        if ram_gain.is_some()
                            && no_cpu_regression
                            && !Self::ram_regression(&self.items[index])
                        {
                            let kind = self.items[index].kind.clone();
                            let id = self.items[index].id.clone();
                            let reapply = match kind.to_ascii_lowercase().as_str() {
                                "service" => self.reapply_service(index, &id, token),
                                "task" => self.reapply_task(index, &id, token),
                                "driver" => self.reapply_driver(index, &id, token),
                                _ => Err(invalid("ownership journal má neznámý kind")),
                            };
                            match reapply {
                                Ok(()) => {
                                    if let Err(error) = self.finish_verified(index, evaluation) {
                                        self.health.last_error = error.to_string();
                                    }
                                }
                                Err(error) => {
                                    self.health.last_error = error.to_string();
                                    if let Err(restore) = self.restore_one(index, token, false) {
                                        self.health.last_error = restore.to_string();
                                    }
                                }
                            }
                            mutated = true;
                            continue;
                        }
                        self.items[index].failed_benefit_trials =
                            self.items[index].failed_benefit_trials.saturating_add(1);
                        if let Err(error) = self.restore_one(index, token, false) {
                            self.health.last_error = error.to_string();
                        }
                        mutated = true;
                    }
                }
            }
        }
        mutated
    }

    fn candidate_count(config: &AiSystemRuntimeConfig) -> usize {
        (if config.services_enabled {
            SERVICE_ALLOWLIST.len()
        } else {
            0
        }) + (if config.scheduled_tasks_enabled {
            TASK_ALLOWLIST.len()
        } else {
            0
        }) + (if config.optional_devices_enabled {
            DRIVER_ALLOWLIST.len()
        } else {
            0
        })
    }

    fn candidate_at(
        config: &AiSystemRuntimeConfig,
        mut index: usize,
    ) -> Option<(&'static str, &'static str)> {
        if config.services_enabled {
            if index < SERVICE_ALLOWLIST.len() {
                return Some(("service", SERVICE_ALLOWLIST[index]));
            }
            index -= SERVICE_ALLOWLIST.len();
        }
        if config.scheduled_tasks_enabled {
            if index < TASK_ALLOWLIST.len() {
                return Some(("task", TASK_ALLOWLIST[index]));
            }
            index -= TASK_ALLOWLIST.len();
        }
        if config.optional_devices_enabled && index < DRIVER_ALLOWLIST.len() {
            Some(("driver", DRIVER_ALLOWLIST[index]))
        } else {
            None
        }
    }

    fn advance_focus(&mut self, index: usize, count: usize) {
        self.cursor = if count == 0 { 0 } else { (index + 1) % count };
        self.focus = None;
    }

    fn block_candidate(&mut self, index: usize, reason: &str) {
        let clipped: String = reason.chars().take(512).collect();
        let repeated_same = self.items[index].blocked_reason == clipped;
        let cooldown_seconds = if is_structural_block_reason(&clipped) {
            STRUCTURAL_BLOCK_COOLDOWN_SECONDS
        } else if repeated_same {
            REPEATED_TRANSIENT_BLOCK_COOLDOWN_SECONDS
        } else {
            TRANSIENT_BLOCK_COOLDOWN_SECONDS
        };
        self.items[index].blocked_reason = clipped;
        self.items[index].observation_since_utc = None;
        self.items[index].cooldown_until_utc =
            Some(DotNetDateTime::utc_now().saturating_add_seconds(cooldown_seconds));
        self.baselines
            .remove(&item_key(&self.items[index].kind, &self.items[index].id));
        self.dirty = true;
    }

    fn observe_optional_features_passive(&mut self) {
        let Some(abi) = self.abi else {
            return;
        };
        let Ok(payload) = read_utf8_snapshot(
            |buffer, capacity| {
                // SAFETY: `buffer` má přidělenou kapacitu `capacity` bajtů.
                unsafe { (abi.service_status_snapshot)(buffer, capacity) }
            },
            512 * 1024,
        ) else {
            return;
        };
        let Ok(states) = parse_service_status_snapshot(&payload) else {
            return;
        };
        let now = DotNetDateTime::utc_now();

        for &candidate in SERVICE_ALLOWLIST {
            if let Some(&state) = states.get(&candidate.to_ascii_lowercase()) {
                self.observe_one_feature_passive(abi, candidate, "AI kandidáti", state, true, now);
            }
        }
        for &(service_name, area) in OPTIONAL_FEATURES {
            if SERVICE_ALLOWLIST
                .iter()
                .any(|item| item.eq_ignore_ascii_case(service_name))
            {
                continue;
            }
            if let Some(&state) = states.get(&service_name.to_ascii_lowercase()) {
                self.observe_one_feature_passive(abi, service_name, area, state, false, now);
            }
        }
    }

    fn observe_one_feature_passive(
        &mut self,
        abi: Abi,
        service_name: &str,
        area: &str,
        state: u32,
        automatically_eligible: bool,
        now: DotNetDateTime,
    ) {
        let index = self.ensure_item("service", service_name);
        if self.items[index].managed {
            return;
        }
        let prev = match (
            self.items[index].feature_first_observed_utc,
            self.items[index].feature_last_observed_utc,
            self.items[index].feature_observed_running,
        ) {
            (Some(first), Some(last), Some(was_running)) => Some((
                first.ticks(),
                last.ticks(),
                self.items[index].feature_observation_samples,
                was_running,
            )),
            _ => None,
        };
        let running = state != 1;
        let mut next_first_ticks = 0_i64;
        let mut next_first_kind = 0_u8;
        let mut next_last_ticks = 0_i64;
        let mut next_last_kind = 0_u8;
        let mut next_samples = 0_i32;
        let mut next_was_running = 0_u8;
        // SAFETY: Všechny výstupní ukazatele směřují na platné místní proměnné.
        let status = unsafe {
            (abi.observation_next)(
                u8::from(prev.is_some()),
                prev.map_or(0, |value| value.0),
                KIND_UTC,
                prev.map_or(0, |value| value.1),
                KIND_UTC,
                prev.map_or(0, |value| value.2),
                u8::from(prev.is_some_and(|value| value.3)),
                now.ticks(),
                KIND_UTC,
                u8::from(running),
                &mut next_first_ticks,
                &mut next_first_kind,
                &mut next_last_ticks,
                &mut next_last_kind,
                &mut next_samples,
                &mut next_was_running,
            )
        };
        if status != 0 || next_first_kind != KIND_UTC || next_last_kind != KIND_UTC {
            return;
        }
        // SAFETY: Čistě číselné argumenty bez ukazatelů.
        let must_refresh = unsafe {
            (abi.probe_must_refresh)(
                0,
                u8::from(prev.is_some()),
                prev.map_or(0, |value| value.0),
                prev.map_or(0, |value| value.1),
                prev.map_or(0, |value| value.2),
                u8::from(prev.is_some_and(|value| value.3)),
                next_first_ticks,
                next_last_ticks,
                next_samples,
                next_was_running,
            )
        };
        if must_refresh != 1 {
            return;
        }
        let (Some(first_utc), Some(last_utc)) = (
            DotNetDateTime::from_ticks(next_first_ticks),
            DotNetDateTime::from_ticks(next_last_ticks),
        ) else {
            return;
        };
        // SAFETY: Čistě číselné argumenty bez ukazatelů.
        let long_stopped = unsafe {
            (abi.has_long_stopped_observation)(
                next_first_ticks,
                next_first_kind,
                next_last_ticks,
                next_last_kind,
                next_samples,
                next_was_running,
                now.ticks(),
            )
        } == 1;

        let item = &mut self.items[index];
        item.feature_first_observed_utc = Some(first_utc);
        item.feature_last_observed_utc = Some(last_utc);
        item.feature_observation_samples = next_samples;
        item.feature_observed_running = Some(next_was_running != 0);
        if !automatically_eligible {
            if item.last_action.is_empty() {
                item.last_action = "none".to_string();
            }
            if item.last_action == "none" && !item.sleeping && item.rollbacks == 0 {
                item.blocked_reason = passive_observation_reason(area, state, long_stopped);
            }
        }
        self.dirty = true;
    }

    fn reset_discovery_focus(&mut self, config: &AiSystemRuntimeConfig) {
        if let Some(candidate_index) = self.focus.take() {
            if let Some((kind, id)) = Self::candidate_at(config, candidate_index) {
                if let Some(item_index) = self.item_index(kind, id) {
                    if self.items[item_index].observation_since_utc.is_some() {
                        self.items[item_index].observation_since_utc = None;
                        self.dirty = true;
                    }
                }
            }
        }
        self.baselines.clear();
    }

    fn discover_one(
        &mut self,
        input: &AiSystemTickInput,
        config: &AiSystemRuntimeConfig,
        token: &CancellationToken,
    ) -> bool {
        let count = Self::candidate_count(config);
        if count == 0 {
            return false;
        }
        let max_probes = count.min(MAX_DISCOVERY_PROBES_PER_TICK);
        let mut candidate_index = self.focus.unwrap_or(self.cursor % count);
        let mut selected: Option<(usize, &'static str, &'static str, usize)> = None;
        for _ in 0..max_probes {
            if candidate_index >= count {
                candidate_index = 0;
            }
            let Some((kind, id)) = Self::candidate_at(config, candidate_index) else {
                self.advance_focus(candidate_index, count);
                candidate_index = (candidate_index + 1) % count;
                continue;
            };
            let item_index = self.ensure_item(kind, id);
            if self.items[item_index].managed
                || self.items[item_index]
                    .cooldown_until_utc
                    .is_some_and(|until| until.ticks() > DotNetDateTime::utc_now().ticks())
            {
                self.advance_focus(candidate_index, count);
                candidate_index = (candidate_index + 1) % count;
                continue;
            }
            let focus_key = item_key(kind, id);
            let skip_probe = self.focus == Some(candidate_index)
                && self
                    .baselines
                    .get(&focus_key)
                    .is_some_and(|baseline| !baseline.is_stale() && !baseline.probe_due());
            if !skip_probe {
                if let Err(error) = match kind {
                    "service" => self.observe_service(id).and_then(|observed| {
                        self.service_candidate_reason(id, &observed)?;
                        Ok(())
                    }),
                    "task" => self.task_runtime(id).and_then(|observed| {
                        self.task_candidate_reason(id, &observed)?;
                        Ok(())
                    }),
                    "driver" => self.observe_driver(id).and_then(|observed| {
                        Self::driver_candidate_reason(&observed)?;
                        Ok(())
                    }),
                    _ => Err(invalid("neznámý kind kandidáta")),
                } {
                    self.block_candidate(item_index, &error.to_string());
                    self.advance_focus(candidate_index, count);
                    candidate_index = (candidate_index + 1) % count;
                    continue;
                }
                if let Some(baseline) = self.baselines.get_mut(&focus_key) {
                    baseline.mark_probed();
                }
            }
            selected = Some((candidate_index, kind, id, item_index));
            break;
        }
        let Some((candidate_index, kind, id, item_index)) = selected else {
            return false;
        };
        let key = item_key(kind, id);
        if self.baselines.get(&key).is_some_and(Baseline::is_stale) {
            self.baselines.remove(&key);
            if self.items[item_index].observation_since_utc.is_some() {
                self.items[item_index].observation_since_utc = None;
                self.dirty = true;
            }
        }
        let (baseline_ready, baseline_load) = {
            let baseline = self
                .baselines
                .entry(key.clone())
                .or_insert_with(Baseline::new);
            if baseline.sample_due() {
                baseline.add(input.cpu_load_percent);
            }
            let ready = baseline.samples >= REQUIRED_SAMPLES
                && baseline.started.elapsed()
                    >= Duration::from_secs(config.observation_seconds as u64);
            (ready, baseline.mean())
        };
        if self.items[item_index].observation_since_utc.is_none() {
            self.items[item_index].observation_since_utc = Some(DotNetDateTime::utc_now());
            self.dirty = true;
        }
        if !self.items[item_index].blocked_reason.is_empty() {
            self.items[item_index].blocked_reason.clear();
            self.dirty = true;
        }
        if !baseline_ready {
            self.focus = Some(candidate_index);
            return false;
        }
        if let Err(error) = self.ensure_lease() {
            self.health.last_error = format!("experiment lease není dostupný: {error}");
            self.focus = Some(candidate_index);
            return false;
        }
        let baseline_ram = input.available_ram_mib;
        let result = match kind {
            "service" => {
                self.start_service_trial(item_index, id, baseline_load, baseline_ram, token)
            }
            "task" => self.start_task_trial(item_index, id, baseline_load, baseline_ram, token),
            "driver" => self.start_driver_trial(item_index, id, baseline_load, baseline_ram, token),
            _ => Err(invalid("neznámý kind kandidáta")),
        };
        match result {
            Ok(()) => {
                self.baselines.remove(&key);
                self.advance_focus(candidate_index, count);
                true
            }
            Err(error) => {
                if !token.is_cancelled() {
                    self.block_candidate(item_index, &error.to_string());
                    self.health.last_error = error.to_string();
                }
                self.advance_focus(candidate_index, count);
                false
            }
        }
    }

    pub fn tick(
        &mut self,
        mut input: AiSystemTickInput,
        token: &CancellationToken,
    ) -> io::Result<()> {
        ensure_active(token)?;
        if self.shutdown {
            return Err(invalid("AI System Resource Manager je ukončený"));
        }
        let config = input
            .config
            .take()
            .unwrap_or_else(ai_system_types::load_config)
            .sanitize();
        self.health.updated_utc = DotNetDateTime::utc_now();
        self.health.enabled = config.enabled;
        self.health.services_enabled = config.services_enabled;
        self.health.scheduled_tasks_enabled = config.scheduled_tasks_enabled;
        self.health.optional_devices_enabled = config.optional_devices_enabled;
        self.health.last_load_percent = round_load_tenth(input.cpu_load_percent);
        self.health.last_game_active = input.game_active;
        self.health.last_real_idle = input.real_idle;
        let window = self.evaluate_safe_window(&input, &config);
        self.health.last_error = unsupported_config_error(&config);
        if let Some(error) = &self.journal_error {
            self.health.last_error = error.clone();
            self.update_health_counts();
            return self.save_health_if_due(false);
        }
        if let Some(error) = &self.abi_error {
            self.health.last_error = error.clone();
            self.update_health_counts();
            return self.save_health_if_due(false);
        }
        if self.write_faulted {
            self.health.last_error =
                "AI mutace jsou blokovány po selhání trvalého ownership zápisu".to_string();
            self.update_health_counts();
            return self.save_health_if_due(false);
        }

        let mut mutated;
        if self.recovery_required || !self.recovery_keys.is_empty() {
            if let Err(error) = self.ensure_lease() {
                self.health.last_error = format!("experiment lease není dostupný: {error}");
                self.update_health_counts();
                return self.save_health_if_due(false);
            }
            self.recover_interrupted(token);
            if self.recovery_required {
                if self.dirty {
                    let _ = self.persist_items();
                }
                self.update_health_counts();
                return self.save_health_if_due(false);
            }
        }
        if !config.enabled {
            if let Err(error) = self.ensure_lease() {
                self.health.last_error = format!("experiment lease není dostupný: {error}");
            } else if let Err(error) = self.restore_all_owned(token) {
                self.health.last_error = error.to_string();
            }
            mutated = true;
        } else {
            mutated =
                self.process_managed(&input, &config, window.allow_managed_continue, token);
            if config.services_enabled
                && !input.game_active
                && self
                    .last_passive_observation
                    .is_none_or(|last| last.elapsed() >= PASSIVE_OBSERVATION_INTERVAL)
            {
                self.last_passive_observation = Some(Instant::now());
                self.observe_optional_features_passive();
            }
            if !config.self_optimization_enabled || input.game_active {
                self.reset_discovery_focus(&config);
            } else if window.allow_new_discovery && !mutated && !self.recovery_required {
                mutated = self.discover_one(&input, &config, token);
            }
        }
        if self.dirty {
            if let Err(error) = self.persist_items() {
                self.write_faulted = true;
                self.health.last_error = error.to_string();
                self.update_health_counts();
                let _ = self.save_health_if_due(true);
                return Err(error);
            }
        }
        self.update_health_counts();
        self.release_lease_if_idle();
        self.save_health_if_due(mutated)?;
        Ok(())
    }

    pub fn shutdown(&mut self) -> io::Result<()> {
        if self.shutdown {
            return Ok(());
        }
        let token = CancellationToken::new();
        let mut result = Ok(());
        if let Some(error) = &self.journal_error {
            result = Err(invalid(format!(
                "shutdown nemůže bezpečně obnovit vlastněné prostředky: deník: {error}"
            )));
        } else if let Some(error) = &self.abi_error {
            result = Err(invalid(format!(
                "shutdown nemůže bezpečně obnovit vlastněné prostředky: ABI: {error}"
            )));
        } else if self.write_faulted {
            result = Err(invalid(
                "shutdown nemůže bezpečně obnovit vlastněné prostředky: trvalý ownership zápis selhal",
            ));
        } else {
            if let Err(error) = self.ensure_lease() {
                result = Err(error);
            } else {
                self.recover_interrupted(&token);
                if self.recovery_required {
                    result = Err(invalid("shutdown čeká na nevyřešenou ownership recovery"));
                } else if let Err(error) = self.restore_all_owned(&token) {
                    result = Err(error);
                }
                if self.dirty {
                    if let Err(error) = self.persist_items() {
                        result = Err(error);
                    }
                }
            }
        }
        self.health.enabled = false;
        self.health.updated_utc = DotNetDateTime::utc_now();
        if let Err(error) = ai_system_types::save_health(&self.health) {
            result = Err(error);
        }
        self.release_lease_if_idle();
        self.shutdown = true;
        result
    }
}

fn parse_service_status_snapshot(payload: &[u8]) -> io::Result<HashMap<String, u32>> {
    let text = std::str::from_utf8(payload)
        .map_err(|error| invalid(format!("Service status snapshot není UTF-8: {error}")))?;
    let mut map = HashMap::new();
    for line in text.lines() {
        if line.is_empty() {
            continue;
        }
        let Some((name, state_text)) = line.split_once('\t') else {
            return Err(invalid("Service status snapshot má poškozený řádek"));
        };
        let state = state_text
            .parse::<u32>()
            .map_err(|_| invalid("Service status snapshot má neplatný stav"))?;
        map.insert(name.to_ascii_lowercase(), state);
    }
    Ok(map)
}

fn passive_observation_reason(area: &str, state: u32, long_stopped: bool) -> String {
    let mut reason = match state {
        1 => format!("Sledování [{area}]: nyní neběží; dlouhodobé využití není ověřené"),
        4 => format!("Sledování [{area}]: služba běží; skutečné využití není ověřené"),
        _ => format!(
            "Sledování [{area}]: služba mění stav / je pozastavená; využití není ověřené"
        ),
    };
    if long_stopped {
        reason.push_str("; 6 h bez běhu při kontrolních vzorcích (mezi nimi neověřeno)");
    }
    reason
}

#[cfg(test)]
mod tests {
    use super::{is_passive_observation, parse_service_registry, AiSystemRuntimeItemState};

    fn passive_row() -> AiSystemRuntimeItemState {
        AiSystemRuntimeItemState {
            kind: "service".to_string(),
            id: "wsecesvc".to_string(),
            blocked_reason: "Sledování [Multimédia]: služba neběží; dlouhodobé vzorky".to_string(),
            last_action: "none".to_string(),
            feature_observation_samples: 45,
            ..AiSystemRuntimeItemState::default()
        }
    }

    // Read-only inventory must not inflate the same health field the managed
    // writer already hides; any real ownership or action signal must keep it.
    #[test]
    fn passive_feature_inventory_is_not_counted_as_a_block() {
        assert!(is_passive_observation(&passive_row()));

        for (name, mutate) in [
            ("no samples", {
                let m: fn(&mut AiSystemRuntimeItemState) = |r| r.feature_observation_samples = 0;
                m
            }),
            ("managed", |r| r.managed = true),
            ("sleeping", |r| r.sleeping = true),
            ("rollback", |r| r.rollbacks = 1),
            ("trial samples", |r| r.verification_samples = 3),
            ("task kind", |r| r.kind = "task".to_string()),
            ("action taken", |r| r.last_action = "stopped".to_string()),
            ("real veto", |r| {
                r.blocked_reason = "ImagePath není přímo v System32".to_string()
            }),
        ] {
            let mut row = passive_row();
            mutate(&mut row);
            assert!(!is_passive_observation(&row), "{name} must stay blocked");
        }
    }

    // The producer emits `name, ImagePath, Type, Start, Enum\Count,
    // Parameters\ServiceDll`; a swapped read silently blocks every candidate.
    #[test]
    fn service_registry_columns_match_the_native_export() {
        let row = parse_service_registry(
            "DPS",
            b"DPS\tC:\\WINDOWS\\system32\\svchost.exe\t16\t3\t-\tC:\\WINDOWS\\system32\\dps.dll\n",
        )
        .expect("service row must parse");
        assert_eq!(row.service_type, Some(16));
        assert_eq!(row.enum_count, None);
        assert_eq!(row.service_dll.as_deref(), Some("C:\\WINDOWS\\system32\\dps.dll"));

        let row = parse_service_registry(
            "nvlddmkm",
            b"nvlddmkm\tSystem32\\drivers\\nvlddmkm.sys\t1\t2\t3\t-\n",
        )
        .expect("driver row must parse");
        assert_eq!(row.enum_count, Some(3));
        assert_eq!(row.service_dll, None);
    }

    // A single leading caret is the whole escape scheme, so a caret elsewhere
    // in a path is ordinary text and must survive unchanged.
    #[test]
    fn service_registry_cells_keep_a_literal_caret_and_sigil() {
        let row = parse_service_registry(
            "weird",
            b"weird\t^-leading.sys\t1\t3\t-\tC:\\Windows\\System32^I\\w.dll\n",
        )
        .expect("escaped row must parse");
        assert_eq!(row.image_path.as_deref(), Some("-leading.sys"));
        assert_eq!(
            row.service_dll.as_deref(),
            Some("C:\\Windows\\System32^I\\w.dll")
        );

        let row = parse_service_registry("blank", b"blank\t~\t1\t3\t0\t-\n")
            .expect("empty image path must parse");
        assert_eq!(row.image_path.as_deref(), Some(""));

        let row = parse_service_registry("high", b"high\tC:\\x.sys\t16\t4294967295\t-\t-\n")
            .expect("unsigned Start must parse");
        assert_eq!(row.start, Some(-1));
    }

    #[test]
    fn default_config_does_not_report_false_last_error() {
        let mut config = super::AiSystemRuntimeConfig {
            cloud_sync_enabled: false,
            ..super::AiSystemRuntimeConfig::default()
        };
        assert!(
            super::unsupported_config_error(&config).is_empty(),
            "optional_devices_enabled=true must not fabricate LastError"
        );
        config.disable_windows_search_indexing = true;
        assert_eq!(
            super::unsupported_config_error(&config),
            super::SEARCH_DISABLED
        );
        config.cloud_sync_enabled = true;
        assert_eq!(
            super::unsupported_config_error(&config),
            super::CLOUD_DISABLED
        );
    }

    #[test]
    fn baseline_marks_long_silence_as_stale() {
        let mut baseline = super::Baseline::new();
        baseline.add(1.5);
        assert!(!baseline.is_stale());
        baseline.last_sample = std::time::Instant::now()
            .checked_sub(std::time::Duration::from_secs(
                (super::MAX_SAMPLE_SILENCE_SECONDS + 1) as u64,
            ))
            .expect("instant subtraction within uptime");
        assert!(baseline.is_stale());
    }

    #[test]
    fn service_status_snapshot_parses_lowercased_states() {
        let map = super::parse_service_status_snapshot(b"Spooler\t4\nWSearch\t1\n")
            .expect("valid snapshot must parse");
        assert_eq!(map.get("spooler"), Some(&4));
        assert_eq!(map.get("wsearch"), Some(&1));
        assert!(super::parse_service_status_snapshot(b"broken-line\n").is_err());
    }

    #[test]
    fn passive_observation_reason_keeps_passive_prefix() {
        let reason = super::passive_observation_reason("Kamery", 1, true);
        assert!(reason.starts_with("Sledování [Kamery]: nyní neběží"));
        assert!(reason.contains("6 h bez běhu"));
        let mut row = passive_row();
        row.blocked_reason = reason;
        assert!(is_passive_observation(&row));
    }

    #[test]
    fn split_executable_accepts_unquoted_svchost_and_rejects_ambiguous_spaces() {
        let (exe, args) = super::split_executable(
            r"C:\WINDOWS\System32\svchost.exe -k LocalServiceNoNetwork -p",
        )
        .expect("unquoted svchost with args must parse");
        assert_eq!(exe, r"C:\WINDOWS\System32\svchost.exe");
        assert_eq!(args.as_deref(), Some("-k LocalServiceNoNetwork -p"));

        assert!(
            super::split_executable(r"C:\Program Files\Untrusted\app.exe -k x").is_none(),
            "ambiguous unquoted path with space in directory must stay rejected"
        );
    }

    #[test]
    fn safe_window_gate_applies_hysteresis_and_post_game_hold() {
        let mut gate = super::SafeWindowGate::default();
        let t0 = std::time::Instant::now();

        // First quiet sample allows managed continuation, but requires 2 samples to open discovery.
        let v1 = gate.evaluate_at(true, true, 12.0, false, true, t0);
        assert!(v1.allow_managed_continue);
        assert!(!v1.allow_new_discovery);

        let v2 = gate.evaluate_at(true, true, 14.0, false, true, t0 + std::time::Duration::from_secs(15));
        assert!(v2.allow_managed_continue);
        assert!(v2.allow_new_discovery);

        // Hysteresis band (18..=24%): blocks new discovery, keeps running trial alive.
        let v3 = gate.evaluate_at(true, true, 21.5, false, true, t0 + std::time::Duration::from_secs(30));
        assert!(v3.allow_managed_continue);
        assert!(!v3.allow_new_discovery);

        // Single spike >24% (<35%) does not immediately flap running trial; second consecutive exits.
        let v4 = gate.evaluate_at(true, true, 28.0, false, true, t0 + std::time::Duration::from_secs(45));
        assert!(v4.allow_managed_continue);
        let v5 = gate.evaluate_at(true, true, 29.0, false, true, t0 + std::time::Duration::from_secs(60));
        assert!(!v5.allow_managed_continue);
        assert!(!v5.allow_new_discovery);

        // Re-arm quiet window, then verify hard spike (>=35%) exits immediately.
        gate.evaluate_at(true, true, 10.0, false, true, t0 + std::time::Duration::from_secs(75));
        let armed = gate.evaluate_at(true, true, 10.0, false, true, t0 + std::time::Duration::from_secs(90));
        assert!(armed.allow_new_discovery);
        let hard = gate.evaluate_at(true, true, 36.0, false, true, t0 + std::time::Duration::from_secs(105));
        assert!(!hard.allow_managed_continue);

        // Game active immediately blocks; post-game hold blocks new discovery for 45s.
        let game = gate.evaluate_at(true, true, 8.0, true, true, t0 + std::time::Duration::from_secs(120));
        assert!(!game.allow_managed_continue);
        assert!(!game.allow_new_discovery);
        gate.evaluate_at(true, true, 8.0, false, true, t0 + std::time::Duration::from_secs(125));
        let post_game_hold = gate.evaluate_at(true, true, 8.0, false, true, t0 + std::time::Duration::from_secs(140));
        assert!(post_game_hold.allow_managed_continue);
        assert!(!post_game_hold.allow_new_discovery);
        let post_game_clear = gate.evaluate_at(true, true, 8.0, false, true, t0 + std::time::Duration::from_secs(175));
        assert!(post_game_clear.allow_new_discovery);
    }

    #[test]
    fn block_reason_distinguishes_structural_from_transient() {
        assert!(super::is_structural_block_reason("task není registrovaný"));
        assert!(super::is_structural_block_reason("ImagePath není přímo v System32"));
        assert!(super::is_structural_block_reason("služba má aktivní nebo neznámé dependenty"));
        assert!(!super::is_structural_block_reason(
            "služba není běžící a nemá měřitelný kandidátský benefit"
        ));
        assert!(!super::is_structural_block_reason("task právě běží"));
    }
}
