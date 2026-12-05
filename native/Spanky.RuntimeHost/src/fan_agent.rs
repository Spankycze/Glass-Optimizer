//! Pure-Rust FanAgent/AI-Agent runtime.
//!
//! Fan safety and HID polling stay on the agent thread. Optional AI maintenance
//! runs in one coalescing lane and is always drained before the singleton mutex
//! is released.

use std::fs;
use std::io;
use std::panic::{catch_unwind, AssertUnwindSafe};
use std::sync::{mpsc, Arc, Mutex, MutexGuard};
use std::time::{Duration, Instant, SystemTime};

use crate::adaptive_power::AdaptivePowerRuntimeService;
use crate::ai_smart::{AiSmartRuntimeDecision, AiSmartRuntimeService};
use crate::ai_system::{AiSystemResourceManagerService, AiSystemTickInput};
use crate::cancel::{CancellationToken, WaitOutcome};
use crate::fan_curve::{
    control_mode, rpm_change_is_material, rpm_refresh_is_due, temperature_is_usable,
    FanControlMode, FourPointCurve, AUTO65_MINIMUM_RPM, AUTO65_SELF_HEAL_MARGIN_RPM, MAXIMUM_RPM,
    MINIMUM_SAFE_RPM,
};
use crate::fan_health::{FanAgentHealth, FanAgentHealthPublisher};
use crate::fan_profile::FanProfile;
use crate::hardware_bridge::{self, HardwareTelemetrySnapshotReader};
use crate::latest_only_lane::LatestOnlyLane;
use crate::lianli_hid;
use crate::logging;
use crate::native::NativeCore;
use crate::paths;
use crate::process;
use crate::scheduler_evidence::AiSchedulerAutoEvidenceService;
use crate::smoothness::AiSystemSmoothnessGuardService;
use crate::startup_registration::StartupRegistration;
use crate::sync;
use crate::telemetry::CpuTelemetrySample;
use crate::time::{DotNetDateTime, TICKS_PER_SECOND};
use crate::tray::{self, FanTrayState, TrayCommand, TrayHandle, TrayUpdate};
use crate::watchdog;
use crate::watchdog_runtime;

pub const FAN_AGENT_MUTEX_NAME: &str = r"Local\SpankyhoOptimizer.FanAgent.SingleInstance";
pub const AI_AGENT_MUTEX_NAME: &str = r"Local\SpankyhoOptimizer.AiAgent.SingleInstance";

const TELEMETRY_MAX_AGE_TICKS: i64 = 6 * TICKS_PER_SECOND;
const AI_TICK_TIMEOUT: Duration = Duration::from_secs(60);
const PROFILE_APPLY_ATTEMPTS: usize = 12;
const PROFILE_APPLY_BACKOFF: Duration = Duration::from_millis(2500);
const HEARTBEAT_ERROR_INTERVAL: Duration = Duration::from_secs(30);
const HID_ERROR_INTERVAL: Duration = Duration::from_secs(30);
const FAN_ERROR_INTERVAL: Duration = Duration::from_secs(30);
const POWER_ERROR_INTERVAL: Duration = Duration::from_secs(60);
const AI_ERROR_INTERVAL: Duration = Duration::from_secs(60);
const TELEMETRY_ERROR_INTERVAL: Duration = Duration::from_secs(30);
const RESTART_ERROR_INTERVAL: Duration = Duration::from_secs(60);
const TRAY_RETRY: Duration = Duration::from_secs(10);
const INITIAL_TRAY_RETRY: Duration = Duration::from_secs(5);
const TOOLTIP_INTERVAL: Duration = Duration::from_secs(5);
const HEALTH_INTERVAL: Duration = Duration::from_secs(5);
const AI_MAINTENANCE_GAME_INTERVAL: Duration = Duration::from_secs(30);
const AI_MAINTENANCE_BUSY_INTERVAL: Duration = Duration::from_secs(20);
const AI_MAINTENANCE_QUIET_INTERVAL: Duration = Duration::from_secs(15);
const RESTART_DELAY: Duration = Duration::from_millis(350);
/// Kolikrát za život procesu obnovit smyčku po panicu. Horní mez musí zůstat:
/// deterministická panika by jinak spawnila restartovací bouř procesů.
const AGENT_LOOP_PANIC_RESTARTS: u32 = 3;

type ErrorLog = Option<(String, Instant)>;

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
enum TrayLoopAction {
    Continue,
    Restart,
    Exit,
}

#[derive(Clone, Copy, Debug, Default)]
struct AiMaintenanceDispatchState {
    last_submit: Option<Instant>,
    last_game_active: bool,
    last_real_idle: bool,
    last_smoothness_allowed: bool,
    last_config_enabled: Option<bool>,
}

impl AiMaintenanceDispatchState {
    fn should_submit(
        &self,
        now: Instant,
        game_active: bool,
        real_idle: bool,
        smoothness_allowed: bool,
        config_enabled: Option<bool>,
        load_percent: f64,
    ) -> bool {
        let Some(last) = self.last_submit else {
            return true;
        };
        if self.last_game_active != game_active
            || self.last_real_idle != real_idle
            || self.last_smoothness_allowed != smoothness_allowed
            || self.last_config_enabled != config_enabled
        {
            return true;
        }
        let interval = if game_active {
            AI_MAINTENANCE_GAME_INTERVAL
        } else if !smoothness_allowed || !load_percent.is_finite() || load_percent > 24.0 {
            AI_MAINTENANCE_BUSY_INTERVAL
        } else {
            AI_MAINTENANCE_QUIET_INTERVAL
        };
        now.saturating_duration_since(last) >= interval
    }

    fn record(
        &mut self,
        now: Instant,
        game_active: bool,
        real_idle: bool,
        smoothness_allowed: bool,
        config_enabled: Option<bool>,
    ) {
        self.last_submit = Some(now);
        self.last_game_active = game_active;
        self.last_real_idle = real_idle;
        self.last_smoothness_allowed = smoothness_allowed;
        self.last_config_enabled = config_enabled;
    }
}

struct CachedFanProfile {
    stamp: Option<(Option<SystemTime>, u64)>,
    profile: FanProfile,
}

impl CachedFanProfile {
    fn load() -> Self {
        let path = paths::fan_profile_path();
        let stamp = file_stamp(&path);
        let profile = load_profile();
        Self { stamp, profile }
    }

    fn current(&mut self) -> FanProfile {
        let path = paths::fan_profile_path();
        let current_stamp = file_stamp(&path);
        if current_stamp.is_some() && current_stamp == self.stamp {
            return self.profile.clone();
        }
        self.profile = load_profile();
        self.stamp = file_stamp(&path);
        self.profile.clone()
    }

    fn invalidate(&mut self) {
        self.stamp = None;
    }
}

fn file_stamp(path: &std::path::Path) -> Option<(Option<SystemTime>, u64)> {
    let metadata = fs::metadata(path).ok()?;
    Some((metadata.modified().ok(), metadata.len()))
}

struct FanLoopState {
    cached_profile: CachedFanProfile,
    ai_dispatch: AiMaintenanceDispatchState,
    target_mode_rpm: i32,
    auto65_base_rpm: i32,
    last_applied_rpm: [i32; lianli_hid::PHYSICAL_FAN_CHANNELS],
    last_apply: [Option<Instant>; lianli_hid::PHYSICAL_FAN_CHANNELS],
    seen_active_channel: [bool; lianli_hid::PHYSICAL_FAN_CHANNELS],
    zero_rpm_votes: [u32; lianli_hid::PHYSICAL_FAN_CHANNELS],
    rpm_under_target_votes: u32,
    smoothed_rpms: [f64; lianli_hid::PHYSICAL_FAN_CHANNELS],
    filtered_temp: Option<f64>,
    previous_filtered_temp: Option<f64>,
    last_hid_success_utc: Option<DotNetDateTime>,
    last_hid_error: Option<String>,
    hid_was_faulted: bool,
    last_control_mode: Option<FanControlMode>,
    last_fixed_applied_rpm: Option<i32>,
    last_health_publish: Option<Instant>,
    last_tooltip_update: Option<Instant>,
    last_tooltip_state: Option<FanTrayState>,
    hid_error_log: ErrorLog,
    fan_error_log: ErrorLog,
    power_error_log: ErrorLog,
    ai_error_log: ErrorLog,
    telemetry_error_log: ErrorLog,
}

impl FanLoopState {
    fn new(cached_profile: CachedFanProfile) -> Self {
        let profile = &cached_profile.profile;
        let target_mode_rpm = profile.target_rpm.clamp(700, MAXIMUM_RPM);
        let auto65_base_rpm = profile
            .target_rpm
            .max(AUTO65_MINIMUM_RPM)
            .clamp(AUTO65_MINIMUM_RPM, MAXIMUM_RPM);
        Self {
            cached_profile,
            ai_dispatch: AiMaintenanceDispatchState::default(),
            target_mode_rpm,
            auto65_base_rpm,
            last_applied_rpm: [-1; lianli_hid::PHYSICAL_FAN_CHANNELS],
            last_apply: [None; lianli_hid::PHYSICAL_FAN_CHANNELS],
            seen_active_channel: [false; lianli_hid::PHYSICAL_FAN_CHANNELS],
            zero_rpm_votes: [0; lianli_hid::PHYSICAL_FAN_CHANNELS],
            rpm_under_target_votes: 0,
            smoothed_rpms: [0.0; lianli_hid::PHYSICAL_FAN_CHANNELS],
            filtered_temp: None,
            previous_filtered_temp: None,
            last_hid_success_utc: None,
            last_hid_error: None,
            hid_was_faulted: false,
            last_control_mode: None,
            last_fixed_applied_rpm: None,
            last_health_publish: None,
            last_tooltip_update: None,
            last_tooltip_state: None,
            hid_error_log: None,
            fan_error_log: None,
            power_error_log: None,
            ai_error_log: None,
            telemetry_error_log: None,
        }
    }
}

struct AgentRuntime {
    native: Arc<NativeCore>,
    ai_only: bool,
    adaptive_power: AdaptivePowerRuntimeService,
    ai_smart: AiSmartRuntimeService,
    ai_system: Arc<Mutex<AiSystemResourceManagerService>>,
    ai_maintenance: Option<LatestOnlyLane<AiSystemTickInput>>,
    smoothness: AiSystemSmoothnessGuardService,
    scheduler_evidence: AiSchedulerAutoEvidenceService,
    telemetry_reader: HardwareTelemetrySnapshotReader,
    startup_registration: Option<StartupRegistration>,
    tray: Option<TrayHandle>,
    tray_commands: Option<mpsc::Receiver<TrayCommand>>,
    health_publisher: Option<FanAgentHealthPublisher>,
    next_tray_retry: Option<Instant>,
    last_heartbeat_utc: i64,
    heartbeat_error_log: ErrorLog,
    restart_error_log: ErrorLog,
    tray_error_log: ErrorLog,
}

impl AgentRuntime {
    fn new(native: Arc<NativeCore>, ai_only: bool) -> Self {
        let adaptive_power = AdaptivePowerRuntimeService::new(Arc::clone(&native));
        let ai_smart = AiSmartRuntimeService::new(Arc::clone(&native));
        let ai_system = Arc::new(Mutex::new(AiSystemResourceManagerService::new(Arc::clone(
            &native,
        ))));
        let lane_service = Arc::clone(&ai_system);
        let ai_maintenance = match LatestOnlyLane::new(move |input, lane_cancellation| {
            // The timeout is cooperative. Native calls must observe the token;
            // the lane still guarantees that no second AI writer can start.
            let tick_cancellation = lane_cancellation.child_with_timeout(AI_TICK_TIMEOUT);
            let mut service = lock_ai_system(&lane_service);
            service.tick(input, &tick_cancellation)
        }) {
            Ok(lane) => Some(lane),
            Err(error) => {
                logging::error(
                    "ai-system",
                    "AI maintenance lane could not be started; fan safety continues without it",
                    Some(&error),
                );
                None
            }
        };
        let smoothness = AiSystemSmoothnessGuardService::new(Arc::clone(&native));
        let scheduler_evidence = AiSchedulerAutoEvidenceService::new(Arc::clone(&native));
        let telemetry_reader =
            HardwareTelemetrySnapshotReader::new(paths::hardware_bridge_snapshot_path());

        let mut runtime = Self {
            native,
            ai_only,
            adaptive_power,
            ai_smart,
            ai_system,
            ai_maintenance,
            smoothness,
            scheduler_evidence,
            telemetry_reader,
            startup_registration: None,
            tray: None,
            tray_commands: None,
            health_publisher: None,
            next_tray_retry: None,
            last_heartbeat_utc: 0,
            heartbeat_error_log: None,
            restart_error_log: None,
            tray_error_log: None,
        };
        if !runtime.ai_only {
            runtime.initialize_fan_surface();
        }
        runtime
    }

    fn initialize_fan_surface(&mut self) {
        if let Err(error) = watchdog::mark_agent_version_running(paths::version()) {
            logging::error("lianli", "Fan agent version marker failed", Some(&error));
        }
        self.write_heartbeat(true);

        match StartupRegistration::new(Arc::clone(&self.native)) {
            Ok(registration) => {
                registration.ensure(true);
                self.startup_registration = Some(registration);
            }
            Err(error) => logging::error(
                "lianli",
                "Fan agent startup registration could not be initialized",
                Some(&error),
            ),
        }

        if !self.try_start_tray() {
            self.next_tray_retry = Some(Instant::now() + INITIAL_TRAY_RETRY);
        }

        match FanAgentHealthPublisher::new() {
            Ok(publisher) => self.health_publisher = Some(publisher),
            Err(error) => logging::error(
                "lianli",
                "Fan agent health publisher could not be initialized",
                Some(&error),
            ),
        }
    }

    fn run(&mut self, cancellation: &CancellationToken) -> io::Result<bool> {
        if !self.ai_only {
            self.apply_saved_profile(cancellation);
        }

        let cached_profile = CachedFanProfile::load();
        let mut state = FanLoopState::new(cached_profile);
        let mut ai_decision = initial_ai_decision();
        let mut restart_requested = false;

        while !cancellation.is_cancelled() {
            if !self.ai_only && self.consume_restart_request() {
                logging::info("lianli", "FAN_AGENT_UPDATE_RESTART_ACCEPTED");
                restart_requested = true;
                break;
            }

            if !self.ai_only {
                self.write_heartbeat(false);
                self.ensure_tray(&mut state);
                match self.process_tray_commands(cancellation, &mut state) {
                    TrayLoopAction::Continue => {}
                    TrayLoopAction::Restart => {
                        restart_requested = true;
                        break;
                    }
                    TrayLoopAction::Exit => break,
                }
            }

            let profile = state.cached_profile.current();
            let telemetry = read_telemetry(&self.telemetry_reader, &mut state.telemetry_error_log);
            let mut tray_state = FanTrayState::Ok;
            let live_rpms = if self.ai_only {
                None
            } else {
                self.read_hid_rpms(&mut state, &mut tray_state)
            };

            ai_decision = self.tick_ai_smart(
                &profile,
                &telemetry,
                live_rpms,
                state.target_mode_rpm,
                &ai_decision,
                &mut state.ai_error_log,
            );

            if !self.ai_only {
                self.control_fans(
                    &profile,
                    &telemetry,
                    live_rpms,
                    &ai_decision,
                    &mut state,
                    &mut tray_state,
                );
            }

            self.tick_adaptive_power(
                &profile,
                &telemetry,
                live_rpms,
                &ai_decision,
                cancellation,
                &mut state.power_error_log,
            );
            self.update_ai_guards_and_submit(&mut state);

            let tooltip_rpms = live_rpms
                .map(|_| rounded_tooltip_rpms(state.smoothed_rpms))
                .unwrap_or_default();
            if !self.ai_only {
                self.update_tray(
                    &profile,
                    telemetry.celsius,
                    tooltip_rpms,
                    tray_state,
                    &ai_decision,
                    &mut state,
                );
                self.publish_health(
                    &profile,
                    &telemetry,
                    tooltip_rpms,
                    tray_state,
                    &ai_decision,
                    live_rpms.is_some(),
                    &mut state,
                );
            }

            let delay = loop_delay(
                &profile,
                telemetry.celsius,
                self.ai_only,
                self.adaptive_power.game_active(),
                self.adaptive_power.mode_name(),
            );
            if cancellation.sleep(delay) == WaitOutcome::Cancelled {
                break;
            }
        }

        Ok(restart_requested)
    }

    fn shutdown(mut self) -> io::Result<()> {
        let mut first_error = None;

        // Close and join the AI writer before shutting down its service and
        // releasing the single PDH smoothness owner. Never hold the service
        // mutex while joining the lane.
        if let Some(mut lane) = self.ai_maintenance.take() {
            lane.close(false);
            record_cleanup_error(
                lane.join(),
                "AI maintenance lane drain failed",
                &mut first_error,
            );
        }
        // No PDH sampler may outlive the agent singleton.
        self.smoothness.stop_sampling();
        {
            let mut service = lock_ai_system(&self.ai_system);
            record_cleanup_error(
                service.shutdown(),
                "AI system runtime shutdown failed",
                &mut first_error,
            );
        }

        // complete_pending_on_dispose=true is intentional: the last health
        // snapshot must reach disk before the singleton mutex is released.
        if let Some(mut publisher) = self.health_publisher.take() {
            record_cleanup_error(
                publisher.shutdown(),
                "Fan health publisher drain failed",
                &mut first_error,
            );
        }
        if let Some(mut registration) = self.startup_registration.take() {
            record_cleanup_error(
                registration.shutdown(),
                "Startup registration shutdown failed",
                &mut first_error,
            );
        }
        self.tray_commands.take();
        if let Some(tray) = self.tray.take() {
            record_cleanup_error(
                tray.shutdown(),
                "Fan tray shutdown failed",
                &mut first_error,
            );
        }

        match first_error {
            Some(error) => Err(error),
            None => Ok(()),
        }
    }

    fn write_heartbeat(&mut self, force: bool) {
        let now = Instant::now();
        match watchdog::write_heartbeat(
            &self.native,
            process::current_process_id(),
            self.last_heartbeat_utc,
            force,
        ) {
            Ok(Some(written_utc)) => {
                self.last_heartbeat_utc = written_utc;
                self.heartbeat_error_log = None;
            }
            Ok(None) => {}
            Err(error) => {
                if error_due(
                    &mut self.heartbeat_error_log,
                    &error.to_string(),
                    now,
                    HEARTBEAT_ERROR_INTERVAL,
                ) {
                    logging::error("lianli", "Fan heartbeat write failed", Some(&error));
                }
            }
        }
    }

    fn consume_restart_request(&mut self) -> bool {
        let path = paths::fan_agent_file("fan-agent-restart.request");
        match watchdog::consume_restart_request(&path) {
            Ok(consumed) => consumed,
            Err(error) => {
                if error_due(
                    &mut self.restart_error_log,
                    &error.to_string(),
                    Instant::now(),
                    RESTART_ERROR_INTERVAL,
                ) {
                    logging::error(
                        "lianli",
                        "Fan agent restart request cannot be consumed; keeping current agent running",
                        Some(&error),
                    );
                }
                false
            }
        }
    }

    fn try_start_tray(&mut self) -> bool {
        if self.tray.is_some() {
            return true;
        }
        self.tray_commands = None;
        let (sender, receiver) = mpsc::channel();
        match TrayHandle::start(sender) {
            Ok(handle) => {
                self.tray = Some(handle);
                self.tray_commands = Some(receiver);
                true
            }
            Err(error) => {
                if error_due(
                    &mut self.tray_error_log,
                    &error.to_string(),
                    Instant::now(),
                    TRAY_RETRY,
                ) {
                    logging::error("lianli", "Fan tray icon startup failed", Some(&error));
                }
                false
            }
        }
    }

    fn ensure_tray(&mut self, state: &mut FanLoopState) {
        if self.ai_only || self.tray.is_some() {
            return;
        }
        let now = Instant::now();
        if self.next_tray_retry.is_some_and(|retry| now < retry) {
            return;
        }
        if self.try_start_tray() {
            state.last_tooltip_update = None;
            state.last_tooltip_state = None;
            self.next_tray_retry = None;
            logging::info("lianli", "FAN_TRAY_RECOVERED");
        } else {
            self.next_tray_retry = Some(now + TRAY_RETRY);
        }
    }

    fn drop_tray(&mut self) {
        self.tray_commands = None;
        if let Some(tray) = self.tray.take() {
            if let Err(error) = tray.shutdown() {
                logging::error(
                    "lianli",
                    "Fan tray shutdown after failure failed",
                    Some(&error),
                );
            }
        }
    }

    fn process_tray_commands(
        &mut self,
        cancellation: &CancellationToken,
        state: &mut FanLoopState,
    ) -> TrayLoopAction {
        loop {
            let command = {
                let Some(receiver) = self.tray_commands.as_ref() else {
                    return TrayLoopAction::Continue;
                };
                match receiver.try_recv() {
                    Ok(command) => command,
                    Err(mpsc::TryRecvError::Empty) => return TrayLoopAction::Continue,
                    Err(mpsc::TryRecvError::Disconnected) => {
                        self.drop_tray();
                        self.next_tray_retry = Some(Instant::now() + TRAY_RETRY);
                        return TrayLoopAction::Continue;
                    }
                }
            };

            match command {
                TrayCommand::ToggleAuto65 => {
                    if let Err(error) = self.toggle_auto65(state) {
                        logging::error("lianli", "Fan tray AUTO65 toggle failed", Some(&error));
                    }
                }
                TrayCommand::FixedRpm(rpm) => {
                    if let Err(error) = self.apply_fixed_rpm(rpm, state) {
                        logging::error(
                            "lianli",
                            format!("Fan tray fixed RPM {rpm} failed"),
                            Some(&error),
                        );
                    }
                }
                TrayCommand::OpenFans => {
                    if let Err(error) = tray::open_fans() {
                        logging::error("lianli", "Open Fans from tray failed", Some(&error));
                    }
                }
                TrayCommand::RestartAgent => return TrayLoopAction::Restart,
                TrayCommand::Exit => {
                    cancellation.cancel();
                    return TrayLoopAction::Exit;
                }
            }
        }
    }

    fn toggle_auto65(&mut self, state: &mut FanLoopState) -> io::Result<()> {
        let mut profile = load_profile();
        let enabled = !profile.cpu_temp_target_enabled;
        profile.cpu_temp_target_enabled = enabled;
        profile.cpu_temp_target_c = 65;
        profile.motherboard_pwm = false;
        profile.auto_curve_enabled = false;
        profile.channel_curve_enabled = vec![false; lianli_hid::PHYSICAL_FAN_CHANNELS];
        profile.save(paths::fan_profile_path())?;
        state.cached_profile.invalidate();

        if enabled {
            lianli_hid::set_all_fan_rpm(&self.native, AUTO65_MINIMUM_RPM)?;
            let now = Instant::now();
            state.target_mode_rpm = AUTO65_MINIMUM_RPM;
            state.auto65_base_rpm = AUTO65_MINIMUM_RPM;
            state.last_applied_rpm = [AUTO65_MINIMUM_RPM; lianli_hid::PHYSICAL_FAN_CHANNELS];
            state.last_apply = [Some(now); lianli_hid::PHYSICAL_FAN_CHANNELS];
            state.last_control_mode = Some(FanControlMode::Auto65);
            state.rpm_under_target_votes = 0;
        }
        Ok(())
    }

    fn apply_fixed_rpm(&mut self, rpm: i32, state: &mut FanLoopState) -> io::Result<()> {
        if !matches!(rpm, 700 | 1100 | 1620 | 2100) {
            return Err(io::Error::new(
                io::ErrorKind::InvalidInput,
                "Unsupported fixed fan RPM",
            ));
        }
        let mut profile = load_profile();
        profile.target_rpm = rpm;
        profile.cpu_temp_target_enabled = false;
        profile.auto_curve_enabled = false;
        profile.channel_curve_enabled = vec![false; lianli_hid::PHYSICAL_FAN_CHANNELS];
        profile.motherboard_pwm = false;
        profile.save(paths::fan_profile_path())?;
        state.cached_profile.invalidate();
        lianli_hid::set_all_fan_rpm(&self.native, rpm)?;

        let now = Instant::now();
        state.target_mode_rpm = rpm;
        state.last_applied_rpm = [rpm; lianli_hid::PHYSICAL_FAN_CHANNELS];
        state.last_apply = [Some(now); lianli_hid::PHYSICAL_FAN_CHANNELS];
        state.last_control_mode = Some(FanControlMode::FixedRpm);
        state.last_fixed_applied_rpm = Some(rpm);
        Ok(())
    }

    fn apply_saved_profile(&self, cancellation: &CancellationToken) {
        let profile = load_profile();
        let mut telemetry_error_log = None;

        for attempt in 0..PROFILE_APPLY_ATTEMPTS {
            if cancellation.is_cancelled() {
                return;
            }
            let result = catch_unwind(AssertUnwindSafe(|| {
                self.apply_profile_once(&profile, &mut telemetry_error_log)
            }));
            match result {
                Ok(Ok(true)) => {
                    logging::info("lianli", "FAN_PROFILE_APPLIED");
                    return;
                }
                Ok(Ok(false)) => {
                    if cancellation.sleep(PROFILE_APPLY_BACKOFF) == WaitOutcome::Cancelled {
                        return;
                    }
                }
                Ok(Err(error)) => {
                    logging::error(
                        "lianli",
                        format!("Fan agent apply attempt {} failed", attempt + 1),
                        Some(&error),
                    );
                    if attempt + 1 < PROFILE_APPLY_ATTEMPTS
                        && cancellation.sleep(PROFILE_APPLY_BACKOFF) == WaitOutcome::Cancelled
                    {
                        return;
                    }
                }
                Err(payload) => {
                    logging::panic_report(
                        "lianli",
                        &format!("Fan agent apply attempt {} panicked", attempt + 1),
                        &payload,
                    );
                    if attempt + 1 < PROFILE_APPLY_ATTEMPTS
                        && cancellation.sleep(PROFILE_APPLY_BACKOFF) == WaitOutcome::Cancelled
                    {
                        return;
                    }
                }
            }
        }
    }

    fn apply_profile_once(
        &self,
        profile: &FanProfile,
        telemetry_error_log: &mut ErrorLog,
    ) -> io::Result<bool> {
        if !lianli_hid::detect(&self.native).present {
            return Ok(false);
        }

        let needs_temperature = !profile.motherboard_pwm
            && (profile.cpu_temp_target_enabled
                || profile.auto_curve_enabled
                || profile
                    .channel_curve_enabled
                    .iter()
                    .take(lianli_hid::PHYSICAL_FAN_CHANNELS)
                    .any(|enabled| *enabled));
        let telemetry = if needs_temperature {
            read_telemetry(&self.telemetry_reader, telemetry_error_log)
        } else {
            CpuTelemetrySample::unavailable()
        };
        let temperature = valid_temperature(telemetry.celsius);

        if profile.motherboard_pwm {
            lianli_hid::set_all_motherboard_pwm(&self.native)?;
        } else if profile.cpu_temp_target_enabled {
            let current = profile.target_rpm.clamp(700, MAXIMUM_RPM);
            let rpm = if let Some(temperature) = temperature {
                checked_native_rpm(
                    self.native.fan_target_temperature_rpm(
                        current,
                        temperature,
                        profile.cpu_temp_target_c,
                        0.0,
                    ),
                    AUTO65_MINIMUM_RPM,
                    "target-temperature RPM",
                )?
            } else {
                current
            };
            lianli_hid::set_all_fan_rpm(&self.native, rpm)?;
        } else {
            let any_channel_curve = profile
                .channel_curve_enabled
                .iter()
                .take(lianli_hid::PHYSICAL_FAN_CHANNELS)
                .any(|enabled| *enabled);
            if !profile.auto_curve_enabled && !any_channel_curve {
                lianli_hid::set_all_fan_rpm(&self.native, profile.target_rpm)?;
            } else {
                for channel in 0..lianli_hid::PHYSICAL_FAN_CHANNELS {
                    let channel_curve = profile
                        .channel_curve_enabled
                        .get(channel)
                        .copied()
                        .unwrap_or(false);
                    let rpm = if channel_curve {
                        if let Some(temperature) = temperature {
                            checked_native_rpm(
                                native_curve_rpm(
                                    &self.native,
                                    &channel_curve_points(profile, channel),
                                    temperature,
                                ),
                                MINIMUM_SAFE_RPM,
                                "channel curve RPM",
                            )?
                        } else {
                            profile.target_rpm
                        }
                    } else if profile.auto_curve_enabled {
                        if let Some(temperature) = temperature {
                            checked_native_rpm(
                                native_curve_rpm(
                                    &self.native,
                                    &profile_curve_points(profile),
                                    temperature,
                                ),
                                MINIMUM_SAFE_RPM,
                                "profile curve RPM",
                            )?
                        } else {
                            profile.target_rpm
                        }
                    } else {
                        profile.target_rpm
                    };
                    let calibrated_max = profile
                        .channel_max_rpms
                        .get(channel)
                        .copied()
                        .unwrap_or(MAXIMUM_RPM);
                    lianli_hid::set_fan_rpm(&self.native, channel as i32, rpm, calibrated_max)?;
                }
            }
        }

        if profile.argb_sync {
            lianli_hid::set_argb_sync(&self.native, true)?;
        } else if let Some((red, green, blue)) = try_parse_hex(&profile.hex_color) {
            lianli_hid::set_all_effect(
                &self.native,
                profile.effect_mode,
                profile.effect_speed,
                profile.effect_direction,
                red,
                green,
                blue,
                profile.brightness_percent,
            )?;
        }
        Ok(true)
    }

    fn read_hid_rpms(
        &self,
        state: &mut FanLoopState,
        tray_state: &mut FanTrayState,
    ) -> Option<[i32; lianli_hid::PHYSICAL_FAN_CHANNELS]> {
        match lianli_hid::read_fan_rpms(&self.native) {
            Ok(rpms) => {
                state.last_hid_success_utc = Some(DotNetDateTime::utc_now());
                state.last_hid_error = None;
                if state.hid_was_faulted {
                    state.hid_was_faulted = false;
                    state.hid_error_log = None;
                    logging::info("lianli", "FAN_HID_RECOVERED");
                }
                for channel in 0..lianli_hid::PHYSICAL_FAN_CHANNELS {
                    let rpm = rpms[channel];
                    state.smoothed_rpms[channel] = if state.smoothed_rpms[channel] <= 0.0 {
                        f64::from(rpm)
                    } else {
                        state.smoothed_rpms[channel] * 0.65 + f64::from(rpm) * 0.35
                    };
                    if rpm > 100 {
                        state.seen_active_channel[channel] = true;
                        state.zero_rpm_votes[channel] = 0;
                    } else if state.seen_active_channel[channel] {
                        state.zero_rpm_votes[channel] =
                            state.zero_rpm_votes[channel].saturating_add(1);
                        if state.zero_rpm_votes[channel] >= 3 {
                            *tray_state = FanTrayState::Error;
                        }
                    }
                }
                Some(rpms)
            }
            Err(error) => {
                *tray_state = FanTrayState::Warning;
                state.last_hid_error = Some(clip_text(&error.to_string(), 512));
                state.hid_was_faulted = true;
                if error_due(
                    &mut state.hid_error_log,
                    &error.to_string(),
                    Instant::now(),
                    HID_ERROR_INTERVAL,
                ) {
                    logging::error("lianli", "Fan tray RPM read failed", Some(&error));
                }
                None
            }
        }
    }

    fn tick_ai_smart(
        &mut self,
        profile: &FanProfile,
        telemetry: &CpuTelemetrySample,
        live_rpms: Option<[i32; lianli_hid::PHYSICAL_FAN_CHANNELS]>,
        target_mode_rpm: i32,
        previous: &AiSmartRuntimeDecision,
        error_log: &mut ErrorLog,
    ) -> AiSmartRuntimeDecision {
        let game_active = self.adaptive_power.game_active();
        let real_idle = self.adaptive_power.real_idle();
        let cpu_load_known = self.adaptive_power.cpu_load_known();
        let load_percent = if cpu_load_known {
            self.adaptive_power.load_percent()
        } else {
            f64::NAN
        };
        let workload = self.adaptive_power.workload();
        let adaptive = &self.adaptive_power;
        let ai_smart = &mut self.ai_smart;
        let result = catch_unwind(AssertUnwindSafe(|| {
            ai_smart.tick(
                profile.ai_smart_runtime_enabled,
                telemetry,
                live_rpms,
                target_mode_rpm,
                live_rpms.is_some(),
                game_active,
                real_idle,
                load_percent,
                adaptive.blocker(),
                workload,
            )
        }));
        match result {
            Ok(decision) => decision,
            Err(payload) => {
                let detail = logging::panic_detail_boxed(&payload);
                if error_due(
                    error_log,
                    &format!("AiSmartRuntimeService::tick panicked: {detail}"),
                    Instant::now(),
                    AI_ERROR_INTERVAL,
                ) {
                    logging::error(
                        "ai-system",
                        format!("AI Smart runtime tick panicked: {detail}"),
                        None,
                    );
                }
                previous.clone()
            }
        }
    }

    fn control_fans(
        &mut self,
        profile: &FanProfile,
        telemetry: &CpuTelemetrySample,
        live_rpms: Option<[i32; lianli_hid::PHYSICAL_FAN_CHANNELS]>,
        ai_decision: &AiSmartRuntimeDecision,
        state: &mut FanLoopState,
        tray_state: &mut FanTrayState,
    ) {
        let temperature = valid_temperature(telemetry.celsius);
        let mut temperature_trend = 0.0;
        if let Some(temperature) = temperature {
            state.filtered_temp = Some(match state.filtered_temp {
                Some(previous) => previous * 0.72 + temperature * 0.28,
                None => temperature,
            });
            temperature_trend = state.previous_filtered_temp.map_or(0.0, |previous| {
                state.filtered_temp.unwrap_or(previous) - previous
            });
            state.previous_filtered_temp = state.filtered_temp;
        }

        let mode = control_mode(profile);
        let now = Instant::now();
        if state.last_control_mode != Some(mode) {
            match mode {
                FanControlMode::MotherboardPwm => {
                    match lianli_hid::set_all_motherboard_pwm(&self.native) {
                        Ok(()) => state.last_control_mode = Some(mode),
                        Err(error) => {
                            log_fan_error(
                                "Motherboard PWM apply failed",
                                &error,
                                &mut state.fan_error_log,
                            );
                            *tray_state = FanTrayState::Error;
                            return;
                        }
                    }
                }
                FanControlMode::FixedRpm => {
                    match lianli_hid::set_all_fan_rpm(&self.native, profile.target_rpm) {
                        Ok(()) => {
                            state.last_control_mode = Some(mode);
                            state.last_fixed_applied_rpm = Some(profile.target_rpm);
                            state.target_mode_rpm = profile.target_rpm;
                        }
                        Err(error) => {
                            log_fan_error(
                                "Fixed RPM apply failed",
                                &error,
                                &mut state.fan_error_log,
                            );
                            *tray_state = FanTrayState::Error;
                            return;
                        }
                    }
                }
                FanControlMode::Auto65 | FanControlMode::AutoCurve => {
                    state.last_control_mode = Some(mode);
                    state.last_applied_rpm = [-1; lianli_hid::PHYSICAL_FAN_CHANNELS];
                    state.last_apply = [None; lianli_hid::PHYSICAL_FAN_CHANNELS];
                    state.rpm_under_target_votes = 0;
                }
            }
        }

        if mode == FanControlMode::FixedRpm
            && state.last_fixed_applied_rpm != Some(profile.target_rpm)
        {
            match lianli_hid::set_all_fan_rpm(&self.native, profile.target_rpm) {
                Ok(()) => {
                    state.last_fixed_applied_rpm = Some(profile.target_rpm);
                    state.target_mode_rpm = profile.target_rpm;
                }
                Err(error) => {
                    log_fan_error(
                        "Fixed RPM profile refresh failed",
                        &error,
                        &mut state.fan_error_log,
                    );
                    *tray_state = FanTrayState::Error;
                }
            }
        }

        let Some(filtered_temperature) = state.filtered_temp else {
            if *tray_state != FanTrayState::Error {
                *tray_state = FanTrayState::Warning;
            }
            return;
        };
        let Some(raw_temperature) = temperature else {
            if *tray_state != FanTrayState::Error {
                *tray_state = FanTrayState::Warning;
            }
            return;
        };

        match mode {
            FanControlMode::MotherboardPwm | FanControlMode::FixedRpm => {}
            FanControlMode::Auto65 => self.control_auto65(
                profile,
                raw_temperature,
                filtered_temperature,
                temperature_trend,
                live_rpms,
                ai_decision,
                state,
                tray_state,
                now,
            ),
            FanControlMode::AutoCurve => {
                self.control_curves(profile, filtered_temperature, state, tray_state, now)
            }
        }
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "kontext jednoho regulačního ticku; struktura by jen přesouvala stejná pole"
    )]
    fn control_auto65(
        &self,
        profile: &FanProfile,
        raw_temperature: f64,
        filtered_temperature: f64,
        temperature_trend: f64,
        live_rpms: Option<[i32; lianli_hid::PHYSICAL_FAN_CHANNELS]>,
        ai_decision: &AiSmartRuntimeDecision,
        state: &mut FanLoopState,
        tray_state: &mut FanTrayState,
        now: Instant,
    ) {
        let base_rpm = match checked_native_rpm(
            self.native.fan_target_temperature_rpm(
                state.auto65_base_rpm,
                filtered_temperature,
                profile.cpu_temp_target_c,
                temperature_trend,
            ),
            AUTO65_MINIMUM_RPM,
            "target-temperature RPM",
        ) {
            Ok(rpm) => rpm,
            Err(error) => {
                log_fan_error(
                    "Native target-temperature policy failed",
                    &error,
                    &mut state.fan_error_log,
                );
                *tray_state = FanTrayState::Error;
                return;
            }
        };
        state.auto65_base_rpm = base_rpm;

        let requested_rpm = if profile.ai_smart_runtime_enabled {
            let adjusted = catch_unwind(AssertUnwindSafe(|| {
                self.ai_smart.adjust_auto65_target(base_rpm, ai_decision)
            }));
            match adjusted {
                Ok(rpm) if (AUTO65_MINIMUM_RPM..=MAXIMUM_RPM).contains(&rpm) => rpm,
                Ok(_) => {
                    log_fan_error(
                        "Native AI target adjustment returned invalid RPM",
                        &io::Error::new(
                            io::ErrorKind::InvalidData,
                            "AI target adjustment RPM is outside the safe range",
                        ),
                        &mut state.fan_error_log,
                    );
                    base_rpm
                }
                Err(payload) => {
                    // Deduplikace `log_fan_error` jde za textem chyby, proto musí
                    // důvod paniky sedět v ní – jinak druhá, jiná panika vypadá
                    // jako opakovaná ta první a zmizí.
                    let detail = io::Error::other(format!(
                        "AI target adjustment panicked: {}",
                        logging::panic_detail_boxed(&payload)
                    ));
                    log_fan_error(
                        "Native AI target adjustment panicked",
                        &detail,
                        &mut state.fan_error_log,
                    );
                    base_rpm
                }
            }
        } else {
            base_rpm
        };

        let mut target_rpm = requested_rpm;
        if profile.ai_smart_runtime_enabled {
            let stabilized = self.native.ai_fan_target(
                state.last_applied_rpm[0],
                requested_rpm,
                raw_temperature,
                ai_decision.predicted_temp_10s,
                ai_decision.anomaly_score,
                ai_decision.confidence,
                self.adaptive_power.workload() as i32,
            );
            if (MINIMUM_SAFE_RPM..=MAXIMUM_RPM).contains(&stabilized) {
                target_rpm = stabilized;
            } else {
                log_fan_error(
                    "Native AI fan stabilization returned invalid RPM",
                    &io::Error::new(
                        io::ErrorKind::InvalidData,
                        "AI fan stabilization RPM is outside the safe range",
                    ),
                    &mut state.fan_error_log,
                );
            }
        }
        state.target_mode_rpm = target_rpm;

        let materially_changed = rpm_change_is_material(state.last_applied_rpm[0], target_rpm);
        let stale = state.last_apply[0].is_none_or(|last| rpm_refresh_is_due(last, now));
        if materially_changed || stale {
            match lianli_hid::set_all_fan_rpm(&self.native, target_rpm) {
                Ok(()) => {
                    state.last_applied_rpm = [target_rpm; lianli_hid::PHYSICAL_FAN_CHANNELS];
                    state.last_apply = [Some(now); lianli_hid::PHYSICAL_FAN_CHANNELS];
                    state.fan_error_log = None;
                }
                Err(error) => {
                    log_fan_error(
                        "CPU target temperature fan control failed",
                        &error,
                        &mut state.fan_error_log,
                    );
                    *tray_state = FanTrayState::Error;
                }
            }
        }

        let Some(rpms) = live_rpms else {
            state.rpm_under_target_votes = 0;
            return;
        };
        let average = match self.native.ai_fan_average_active(&rpms) {
            Ok(average) if average.is_finite() && average >= 0.0 => average,
            Ok(_) => {
                log_fan_error(
                    "Native fan readback average is invalid",
                    &io::Error::new(io::ErrorKind::InvalidData, "Invalid native fan average"),
                    &mut state.fan_error_log,
                );
                state.rpm_under_target_votes = 0;
                return;
            }
            Err(error) => {
                log_fan_error(
                    "Native fan readback average failed",
                    &error,
                    &mut state.fan_error_log,
                );
                state.rpm_under_target_votes = 0;
                return;
            }
        };
        if average < f64::from(target_rpm - AUTO65_SELF_HEAL_MARGIN_RPM) {
            state.rpm_under_target_votes = state.rpm_under_target_votes.saturating_add(1);
        } else {
            state.rpm_under_target_votes = 0;
        }
        if state.rpm_under_target_votes >= 3 {
            match lianli_hid::set_all_fan_rpm(&self.native, target_rpm) {
                Ok(()) => {
                    state.rpm_under_target_votes = 0;
                    state.last_apply[0] = Some(now);
                    logging::info(
                        "lianli",
                        format!("AUTO65_RPM_SELF_HEAL target={target_rpm} avg={average:.0}"),
                    );
                }
                Err(error) => {
                    log_fan_error(
                        "AUTO65 RPM self-heal failed",
                        &error,
                        &mut state.fan_error_log,
                    );
                    *tray_state = FanTrayState::Error;
                }
            }
        }
    }

    fn control_curves(
        &self,
        profile: &FanProfile,
        temperature: f64,
        state: &mut FanLoopState,
        tray_state: &mut FanTrayState,
        now: Instant,
    ) {
        for channel in 0..lianli_hid::PHYSICAL_FAN_CHANNELS {
            let channel_enabled = profile
                .channel_curve_enabled
                .get(channel)
                .copied()
                .unwrap_or(false);
            if !profile.auto_curve_enabled && !channel_enabled {
                continue;
            }
            let curve = if channel_enabled {
                channel_curve_points(profile, channel)
            } else {
                profile_curve_points(profile)
            };
            let rpm = match checked_native_rpm(
                native_curve_rpm(&self.native, &curve, temperature),
                MINIMUM_SAFE_RPM,
                "fan curve RPM",
            ) {
                Ok(rpm) => rpm,
                Err(error) => {
                    log_fan_error(
                        &format!("Native fan curve failed channel={}", channel + 1),
                        &error,
                        &mut state.fan_error_log,
                    );
                    *tray_state = FanTrayState::Error;
                    continue;
                }
            };
            let materially_changed = rpm_change_is_material(state.last_applied_rpm[channel], rpm);
            let stale = state.last_apply[channel].is_none_or(|last| rpm_refresh_is_due(last, now));
            if !materially_changed && !stale {
                continue;
            }
            let calibrated_max = profile
                .channel_max_rpms
                .get(channel)
                .copied()
                .unwrap_or(MAXIMUM_RPM);
            match lianli_hid::set_fan_rpm(&self.native, channel as i32, rpm, calibrated_max) {
                Ok(()) => {
                    state.last_applied_rpm[channel] = rpm;
                    state.last_apply[channel] = Some(now);
                    state.fan_error_log = None;
                }
                Err(error) => {
                    log_fan_error(
                        &format!("Fan curve apply failed channel={}", channel + 1),
                        &error,
                        &mut state.fan_error_log,
                    );
                    *tray_state = FanTrayState::Error;
                }
            }
        }
    }

    fn tick_adaptive_power(
        &mut self,
        profile: &FanProfile,
        telemetry: &CpuTelemetrySample,
        live_rpms: Option<[i32; lianli_hid::PHYSICAL_FAN_CHANNELS]>,
        ai_decision: &AiSmartRuntimeDecision,
        cancellation: &CancellationToken,
        error_log: &mut ErrorLog,
    ) {
        let ai_only = self.ai_only;
        let smoothness_allows_experiment = self.smoothness.allows_background_experiment();
        let adaptive = &mut self.adaptive_power;
        let result = catch_unwind(AssertUnwindSafe(|| {
            adaptive.tick(
                telemetry,
                if ai_only { None } else { live_rpms },
                profile.cpu_temp_target_enabled,
                profile.ai_smart_runtime_enabled,
                smoothness_allows_experiment,
                ai_decision,
                cancellation,
            )
        }));
        match result {
            Ok(Ok(())) => {}
            Ok(Err(error)) => {
                if error_due(
                    error_log,
                    &error.to_string(),
                    Instant::now(),
                    POWER_ERROR_INTERVAL,
                ) {
                    logging::error("power", "Adaptive runtime power tick failed", Some(&error));
                }
            }
            Err(payload) => {
                let detail = logging::panic_detail_boxed(&payload);
                if error_due(
                    error_log,
                    &format!("AdaptivePowerRuntimeService::tick panicked: {detail}"),
                    Instant::now(),
                    POWER_ERROR_INTERVAL,
                ) {
                    logging::error(
                        "power",
                        format!("Adaptive runtime power tick panicked: {detail}"),
                        None,
                    );
                }
            }
        }
    }

    fn update_ai_guards_and_submit(&mut self, state: &mut FanLoopState) {
        let cpu_load_known = self.adaptive_power.cpu_load_known();
        let load_percent = if cpu_load_known {
            self.adaptive_power.load_percent()
        } else {
            f64::NAN
        };
        let game_active = self.adaptive_power.game_active();

        if let Err(payload) = catch_unwind(AssertUnwindSafe(|| {
            self.smoothness.sample_if_due(load_percent, game_active)
        })) {
            self.smoothness.stop_sampling();
            log_ai_panic(
                "AI smoothness sampling panicked",
                &payload,
                &mut state.ai_error_log,
            );
        }
        let smoothness_allows_experiment = match catch_unwind(AssertUnwindSafe(|| {
            self.smoothness.allows_background_experiment()
        })) {
            // Bezpečná hodnota zůstává `false`, ale panika musí mít důvod:
            // jinak z ní je trvalé tiché odmítání experimentů bez stopy.
            Ok(allowed) => allowed,
            Err(payload) => {
                log_ai_panic(
                    "AI smoothness experiment gate panicked",
                    &payload,
                    &mut state.ai_error_log,
                );
                false
            }
        };

        let config = self.adaptive_power.current_config();
        let scheduler_enabled = config
            .as_ref()
            .is_some_and(|config| config.enabled && config.self_optimization_enabled);
        let scheduler_queued = catch_unwind(AssertUnwindSafe(|| {
            self.scheduler_evidence
                .queue_if_due(scheduler_enabled, load_percent, game_active)
        }));
        if let Err(payload) = scheduler_queued {
            log_ai_panic(
                "AI scheduler evidence queue panicked",
                &payload,
                &mut state.ai_error_log,
            );
        }
        let scheduler_allows_priority_trial = match catch_unwind(AssertUnwindSafe(|| {
            self.scheduler_evidence.allows_new_priority_trial()
        })) {
            Ok(allowed) => allowed,
            Err(payload) => {
                log_ai_panic(
                    "AI scheduler priority trial gate panicked",
                    &payload,
                    &mut state.ai_error_log,
                );
                false
            }
        };

        let available_ram_mib = self.smoothness.current().and_then(|health| {
            if health.state != "Normal" || health.game_active {
                return None;
            }
            let value = health.free_ram_gib * 1024.0;
            value.is_finite().then_some(value)
        });

        let real_idle = self.adaptive_power.real_idle();
        let config_enabled = config.as_ref().map(|cfg| cfg.enabled);
        let now = Instant::now();
        if state.ai_dispatch.should_submit(
            now,
            game_active,
            real_idle,
            smoothness_allows_experiment,
            config_enabled,
            load_percent,
        ) {
            let input = AiSystemTickInput {
                config,
                cpu_load_percent: load_percent,
                game_active,
                real_idle,
                smoothness_allows_experiment,
                scheduler_allows_priority_trial,
                available_ram_mib,
            };
            if let Some(lane) = self.ai_maintenance.as_ref() {
                if lane.submit(input) {
                    state.ai_dispatch.record(
                        now,
                        game_active,
                        real_idle,
                        smoothness_allows_experiment,
                        config_enabled,
                    );
                }
            }
        }
    }

    fn update_tray(
        &mut self,
        profile: &FanProfile,
        cpu_temp_c: Option<f64>,
        rpms: [i32; lianli_hid::PHYSICAL_FAN_CHANNELS],
        tray_state: FanTrayState,
        ai_decision: &AiSmartRuntimeDecision,
        state: &mut FanLoopState,
    ) {
        let Some(tray_handle) = self.tray.as_ref() else {
            return;
        };
        let now = Instant::now();
        let due = state.last_tooltip_state != Some(tray_state)
            || state
                .last_tooltip_update
                .is_none_or(|last| now.saturating_duration_since(last) >= TOOLTIP_INTERVAL);
        if !due {
            return;
        }
        let game_active = self.adaptive_power.game_active();
        let update = TrayUpdate {
            profile: profile.clone(),
            cpu_temp_c: valid_temperature(cpu_temp_c),
            rpms,
            active: tray_state == FanTrayState::Ok,
            state: tray_state,
            power_mode: self.adaptive_power.mode_name().to_owned(),
            game_active,
            ai_enabled: ai_decision.enabled,
            ai_anomaly_score: ai_decision
                .enabled
                .then(|| (ai_decision.anomaly_score.round_ties_even() as i32).clamp(0, 100)),
        };
        match tray_handle.update(update) {
            Ok(()) => {
                state.last_tooltip_update = Some(now);
                state.last_tooltip_state = Some(tray_state);
            }
            Err(error) => {
                logging::error("lianli", "Fan tray update failed", Some(&error));
                self.drop_tray();
                self.next_tray_retry = Some(Instant::now() + TRAY_RETRY);
                state.last_tooltip_update = None;
                state.last_tooltip_state = None;
            }
        }
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "položky odpovídají polím publikovaného health snapshotu; obal by jen duplikoval totéž"
    )]
    fn publish_health(
        &mut self,
        profile: &FanProfile,
        telemetry: &CpuTelemetrySample,
        rpms: [i32; lianli_hid::PHYSICAL_FAN_CHANNELS],
        _tray_state: FanTrayState,
        ai: &AiSmartRuntimeDecision,
        hid_ok: bool,
        state: &mut FanLoopState,
    ) {
        let Some(publisher) = self.health_publisher.as_ref() else {
            return;
        };
        let now = Instant::now();
        if state
            .last_health_publish
            .is_some_and(|last| now.saturating_duration_since(last) < HEALTH_INTERVAL)
        {
            return;
        }

        let temperature = valid_temperature(telemetry.celsius);
        let load = if self.adaptive_power.cpu_load_known() {
            let load = self.adaptive_power.load_percent();
            if load.is_finite() && (0.0..=100.0).contains(&load) {
                (load * 10.0).round_ties_even() / 10.0
            } else {
                -1.0
            }
        } else {
            -1.0
        };
        let health = FanAgentHealth {
            updated_utc: DotNetDateTime::utc_now(),
            process_id: process::current_process_id() as i32,
            version: paths::version().to_owned(),
            healthy: hid_ok && temperature.is_some(),
            hid_ok,
            last_hid_success_utc: state.last_hid_success_utc,
            last_error: state.last_hid_error.clone(),
            cpu_temp_c: temperature,
            rpms: rpms.to_vec(),
            auto65: profile.cpu_temp_target_enabled && !profile.motherboard_pwm,
            power_mode: self.adaptive_power.mode_name().to_owned(),
            game_active: self.adaptive_power.game_active(),
            real_idle: self.adaptive_power.real_idle(),
            load_percent: load,
            package_power_w: usable_power(telemetry.package_power_w),
            effective_clock_mhz: usable_clock(telemetry.effective_clock_mhz),
            ai_enabled: ai.enabled,
            ai_mode: ai.mode.clone(),
            ai_anomaly_score: finite_or_zero(ai.anomaly_score),
            ai_confidence: finite_or_zero(ai.confidence),
            ai_predicted_temp_10s: finite_or_zero(ai.predicted_temp_10s),
            ai_prediction: ai.prediction.clone(),
            ai_learned_baseline: ai.learned_baseline.clone(),
            ai_last_action: ai.last_action.clone(),
            ai_game_phase: ai.game_phase.clone(),
        };
        if publisher.publish(health) {
            state.last_health_publish = Some(now);
        }
    }
}

pub fn run_agent(
    native: Arc<NativeCore>,
    ai_only: bool,
    cancellation: &CancellationToken,
) -> io::Result<()> {
    if cancellation.is_cancelled() {
        return Ok(());
    }
    if !ai_only && !lianli_hid::detect(&native).present {
        return run_ai_agent(native, cancellation);
    }

    let mutex_name = if ai_only {
        AI_AGENT_MUTEX_NAME
    } else {
        FAN_AGENT_MUTEX_NAME
    };

    // Po panicu uvnitř `runtime.run` zůstane `restart_requested` nepravdivé,
    // takže původní kód vrátil chybu a proces skončil. Agenta tu startuje jen
    // úloha s logon triggerem (`--fan-watchdog` úloha neexistuje a HKCU Run pro
    // něj nezůstává), tedy po pádu celá vrstva mlčela až do dalšího přihlášení –
    // důkaz: status JSON z 3. 10. při běžícím hostu. Paniku bereme jako žádost o
    // restart, ale počtem omezenou, aby deterministická chyba nezpůsobila
    // restartovací bouř procesů.
    let mut panic_restarts = 0u32;
    loop {
        let Some(mutex) = sync::acquire_named_mutex(mutex_name, 0)? else {
            return Ok(());
        };
        if cancellation.is_cancelled() {
            return Ok(());
        }

        let runtime_result = catch_unwind(AssertUnwindSafe(|| {
            AgentRuntime::new(Arc::clone(&native), ai_only)
        }));
        let mut runtime = match runtime_result {
            Ok(runtime) => runtime,
            Err(payload) => {
                let detail = logging::panic_detail_boxed(&payload);
                logging::error(
                    "runtime-host",
                    format!("Fan/AI agent initialization panicked: {detail}"),
                    None,
                );
                let _ = mutex.release();
                return Err(io::Error::other(format!(
                    "Fan/AI agent initialization panicked: {detail}"
                )));
            }
        };

        let run_result = catch_unwind(AssertUnwindSafe(|| runtime.run(cancellation)));
        let mut restart_from_panic = false;
        let (restart_requested, mut first_error) = match run_result {
            Ok(Ok(restart)) => (restart, None),
            Ok(Err(error)) => (false, Some(error)),
            Err(payload) => {
                let detail = logging::panic_detail_boxed(&payload);
                logging::error(
                    "runtime-host",
                    format!("Fan/AI agent loop panicked: {detail}"),
                    None,
                );
                panic_restarts += 1;
                restart_from_panic =
                    panic_restarts <= AGENT_LOOP_PANIC_RESTARTS && !cancellation.is_cancelled();
                (
                    false,
                    Some(io::Error::other(format!(
                        "Fan/AI agent loop panicked: {detail}"
                    ))),
                )
            }
        };

        let cleanup_result = runtime.shutdown();
        if let Err(error) = &cleanup_result {
            logging::error("runtime-host", "Fan/AI agent cleanup failed", Some(error));
            if first_error.is_none() {
                first_error = Some(io::Error::new(error.kind(), error.to_string()));
            }
        }
        let release_result = mutex.release();
        if let Err(error) = &release_result {
            logging::error(
                "runtime-host",
                "Fan/AI singleton mutex release failed",
                Some(error),
            );
            if first_error.is_none() {
                first_error = Some(io::Error::new(error.kind(), error.to_string()));
            }
        }

        // Obnova smyčky má stejnou podmínku jako transparentní restart: nejdřív
        // musí být odpojená pozadí Writers a uvolněný singleton mutex. Zpoždění
        // se záměrně neruší, patří k již schválené transakci.
        if restart_from_panic && cleanup_result.is_ok() && release_result.is_ok() {
            logging::info(
                "runtime-host",
                format!("AGENT_LOOP_RESTARTED panics={panic_restarts}"),
            );
            std::thread::sleep(RESTART_DELAY);
            continue;
        }

        if !ai_only {
            remove_agent_files();
        }

        if restart_requested && !ai_only && cleanup_result.is_ok() && release_result.is_ok() {
            std::thread::sleep(RESTART_DELAY);
            watchdog_runtime::start_agent_if_needed(&native);
        }

        return match first_error {
            Some(error) => Err(error),
            None => Ok(()),
        };
    }
}

pub fn run_ai_agent(native: Arc<NativeCore>, cancellation: &CancellationToken) -> io::Result<()> {
    run_agent(native, true, cancellation)
}

fn lock_ai_system(
    service: &Arc<Mutex<AiSystemResourceManagerService>>,
) -> MutexGuard<'_, AiSystemResourceManagerService> {
    service
        .lock()
        .unwrap_or_else(|poisoned| poisoned.into_inner())
}

fn load_profile() -> FanProfile {
    match FanProfile::load(paths::fan_profile_path()) {
        Ok(profile) => profile,
        Err(error) => {
            logging::error(
                "lianli",
                "Fan profile load failed; using normalized defaults",
                Some(&error),
            );
            FanProfile::default()
        }
    }
}

fn read_telemetry(
    reader: &HardwareTelemetrySnapshotReader,
    error_log: &mut ErrorLog,
) -> CpuTelemetrySample {
    match hardware_bridge::try_read_fresh(reader, TELEMETRY_MAX_AGE_TICKS, false) {
        Ok(Some(snapshot)) => snapshot.to_sample(),
        Ok(None) => CpuTelemetrySample::unavailable(),
        Err(error) => {
            if error_due(
                error_log,
                &error.to_string(),
                Instant::now(),
                TELEMETRY_ERROR_INTERVAL,
            ) {
                logging::error(
                    "hardware",
                    "Read-only telemetry bridge read failed",
                    Some(&error),
                );
            }
            CpuTelemetrySample::unavailable()
        }
    }
}

fn initial_ai_decision() -> AiSmartRuntimeDecision {
    AiSmartRuntimeDecision {
        enabled: false,
        mode: "OFF".to_owned(),
        game_phase: "None".to_owned(),
        anomaly_score: 0.0,
        confidence: 0.0,
        predicted_temp_10s: 0.0,
        prediction: "AI Smart Runtime čeká na první vzorek.".to_owned(),
        learned_baseline: "n=0".to_owned(),
        last_action: "none".to_owned(),
        fan_rpm_bias: 0,
        prefer_performance: false,
        prefer_idle: false,
    }
}

fn profile_curve_points(profile: &FanProfile) -> FourPointCurve {
    FourPointCurve {
        temperatures: [
            profile.curve_temp1,
            profile.curve_temp2,
            profile.curve_temp3,
            profile.curve_temp4,
        ],
        rpms: [
            profile.curve_rpm1,
            profile.curve_rpm2,
            profile.curve_rpm3,
            profile.curve_rpm4,
        ],
        fallback: profile.target_rpm,
    }
}

fn channel_curve_points(profile: &FanProfile, channel: usize) -> FourPointCurve {
    let value = |values: &[i32], fallback: i32| values.get(channel).copied().unwrap_or(fallback);
    FourPointCurve {
        temperatures: [
            profile.curve_temp1,
            profile.curve_temp2,
            profile.curve_temp3,
            profile.curve_temp4,
        ],
        rpms: [
            value(&profile.channel_curve_rpm1, profile.curve_rpm1),
            value(&profile.channel_curve_rpm2, profile.curve_rpm2),
            value(&profile.channel_curve_rpm3, profile.curve_rpm3),
            value(&profile.channel_curve_rpm4, profile.curve_rpm4),
        ],
        fallback: value(&profile.channel_target_rpms, profile.target_rpm),
    }
}

fn native_curve_rpm(native: &NativeCore, curve: &FourPointCurve, temperature: f64) -> i32 {
    native.fan_curve_interpolate(
        temperature,
        [
            curve.temperatures[0],
            curve.rpms[0],
            curve.temperatures[1],
            curve.rpms[1],
            curve.temperatures[2],
            curve.rpms[2],
            curve.temperatures[3],
            curve.rpms[3],
        ],
        curve.fallback,
    )
}

fn checked_native_rpm(rpm: i32, minimum: i32, operation: &str) -> io::Result<i32> {
    if (minimum..=MAXIMUM_RPM).contains(&rpm) {
        Ok(rpm)
    } else {
        Err(io::Error::new(
            io::ErrorKind::InvalidData,
            format!("NativeCore {operation} returned invalid RPM {rpm}"),
        ))
    }
}

fn valid_temperature(value: Option<f64>) -> Option<f64> {
    value.filter(|temperature| temperature.is_finite() && temperature_is_usable(*temperature))
}

fn usable_power(value: Option<f64>) -> Option<f64> {
    value.filter(|watts| watts.is_finite() && (0.0..=1000.0).contains(watts))
}

fn usable_clock(value: Option<f64>) -> Option<f64> {
    value.filter(|mhz| mhz.is_finite() && *mhz > 0.0 && *mhz <= 10_000.0)
}

fn finite_or_zero(value: f64) -> f64 {
    if value.is_finite() {
        value
    } else {
        0.0
    }
}

fn rounded_tooltip_rpms(
    rpms: [f64; lianli_hid::PHYSICAL_FAN_CHANNELS],
) -> [i32; lianli_hid::PHYSICAL_FAN_CHANNELS] {
    let mut rounded = [0; lianli_hid::PHYSICAL_FAN_CHANNELS];
    for channel in 0..lianli_hid::PHYSICAL_FAN_CHANNELS {
        let rpm = rpms[channel];
        if rpm.is_finite() && rpm > 0.0 {
            rounded[channel] = ((rpm / 15.0).round_ties_even() * 15.0).clamp(0.0, 6000.0) as i32;
        }
    }
    rounded
}

fn loop_delay(
    profile: &FanProfile,
    temperature: Option<f64>,
    ai_only: bool,
    game_active: bool,
    power_mode: &str,
) -> Duration {
    let temp = valid_temperature(temperature);
    if temp.is_some_and(|value| value >= 70.0) {
        return Duration::from_secs(1);
    }
    let dynamic_fan_control = !ai_only
        && !profile.motherboard_pwm
        && (profile.cpu_temp_target_enabled
            || profile.auto_curve_enabled
            || profile
                .channel_curve_enabled
                .iter()
                .take(lianli_hid::PHYSICAL_FAN_CHANNELS)
                .any(|enabled| *enabled));
    if dynamic_fan_control {
        if power_mode.eq_ignore_ascii_case("Idle") && temp.is_some_and(|value| value < 58.0) {
            Duration::from_secs(3)
        } else if game_active && temp.is_some_and(|value| value < 65.0) {
            Duration::from_secs(2)
        } else {
            Duration::from_millis(1500)
        }
    } else if game_active {
        Duration::from_secs(3)
    } else if power_mode.eq_ignore_ascii_case("Idle") {
        Duration::from_secs(6)
    } else {
        Duration::from_secs(3)
    }
}

fn try_parse_hex(value: &str) -> Option<(u8, u8, u8)> {
    let text = value.trim().trim_start_matches('#');
    if text.len() != 6 || !text.is_ascii() {
        return None;
    }
    let byte = |text: &str| {
        if text.len() == 2 && text.bytes().all(|value| value.is_ascii_hexdigit()) {
            u8::from_str_radix(text, 16).ok()
        } else {
            None
        }
    };
    Some((
        byte(text.get(0..2)?)?,
        byte(text.get(2..4)?)?,
        byte(text.get(4..6)?)?,
    ))
}

fn clip_text(value: &str, maximum_chars: usize) -> String {
    value.chars().take(maximum_chars).collect()
}

fn error_due(log: &mut ErrorLog, message: &str, now: Instant, interval: Duration) -> bool {
    let due = log.as_ref().is_none_or(|(previous, last)| {
        previous != message || now.saturating_duration_since(*last) >= interval
    });
    if due {
        *log = Some((message.to_owned(), now));
    }
    due
}

fn log_fan_error(message: &str, error: &io::Error, error_log: &mut ErrorLog) {
    if error_due(
        error_log,
        &error.to_string(),
        Instant::now(),
        FAN_ERROR_INTERVAL,
    ) {
        logging::error("lianli", message, Some(error));
    }
}

fn log_ai_panic(
    message: &str,
    payload: &Box<dyn std::any::Any + Send>,
    error_log: &mut ErrorLog,
) {
    let line = format!("{message}: {}", logging::panic_detail_boxed(payload));
    if error_due(error_log, &line, Instant::now(), AI_ERROR_INTERVAL) {
        logging::error("ai-system", line, None);
    }
}

fn record_cleanup_error(
    result: io::Result<()>,
    message: &str,
    first_error: &mut Option<io::Error>,
) {
    if let Err(error) = result {
        logging::error("runtime-host", message, Some(&error));
        if first_error.is_none() {
            *first_error = Some(error);
        }
    }
}

fn remove_agent_files() {
    for name in ["fan-agent-heartbeat.txt", "fan-agent-health.json"] {
        let path = paths::fan_agent_file(name);
        match fs::remove_file(&path) {
            Ok(()) => {}
            Err(error) if error.kind() == io::ErrorKind::NotFound => {}
            Err(error) => logging::error(
                "lianli",
                format!("Fan agent cleanup could not remove {}", path.display()),
                Some(&error),
            ),
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn ai_maintenance_dispatch_is_immediate_on_transitions_and_adaptive_when_steady() {
        let mut dispatch = AiMaintenanceDispatchState::default();
        let t0 = Instant::now();

        assert!(dispatch.should_submit(t0, false, false, true, Some(true), 12.0));
        dispatch.record(t0, false, false, true, Some(true));

        // Steady quiet state waits for AI_MAINTENANCE_QUIET_INTERVAL (15s).
        assert!(!dispatch.should_submit(
            t0 + Duration::from_secs(5),
            false,
            false,
            true,
            Some(true),
            12.0,
        ));
        assert!(dispatch.should_submit(
            t0 + AI_MAINTENANCE_QUIET_INTERVAL,
            false,
            false,
            true,
            Some(true),
            12.0,
        ));

        // Game start triggers immediate dispatch regardless of elapsed time.
        assert!(dispatch.should_submit(
            t0 + Duration::from_secs(1),
            true,
            false,
            true,
            Some(true),
            40.0,
        ));
        dispatch.record(t0 + Duration::from_secs(1), true, false, true, Some(true));

        // Steady game state uses 30s interval.
        assert!(!dispatch.should_submit(
            t0 + Duration::from_secs(20),
            true,
            false,
            true,
            Some(true),
            40.0,
        ));
        assert!(dispatch.should_submit(
            t0 + Duration::from_secs(1) + AI_MAINTENANCE_GAME_INTERVAL,
            true,
            false,
            true,
            Some(true),
            40.0,
        ));
    }

    #[test]
    fn loop_delay_adapts_to_idle_and_game_while_preserving_thermal_safety() {
        let profile = FanProfile {
            cpu_temp_target_enabled: true,
            motherboard_pwm: false,
            ..FanProfile::default()
        };

        // Thermal safety >= 70C always stays 1s.
        assert_eq!(
            loop_delay(&profile, Some(72.0), false, false, "Idle"),
            Duration::from_secs(1)
        );
        // Cool idle relaxes dynamic fan polling from 1.5s to 3s.
        assert_eq!(
            loop_delay(&profile, Some(45.0), false, false, "Idle"),
            Duration::from_secs(3)
        );
        // Cool game relaxes dynamic fan polling from 1.5s to 2s.
        assert_eq!(
            loop_delay(&profile, Some(60.0), false, true, "Performance"),
            Duration::from_secs(2)
        );
        // Warm active workload stays responsive at 1.5s.
        assert_eq!(
            loop_delay(&profile, Some(66.0), false, true, "Performance"),
            Duration::from_millis(1500)
        );
        // AI-only mode relaxes idle to 6s and game to 3s.
        assert_eq!(
            loop_delay(&profile, Some(45.0), true, false, "Idle"),
            Duration::from_secs(6)
        );
        assert_eq!(
            loop_delay(&profile, Some(60.0), true, true, "Performance"),
            Duration::from_secs(3)
        );
    }
}
