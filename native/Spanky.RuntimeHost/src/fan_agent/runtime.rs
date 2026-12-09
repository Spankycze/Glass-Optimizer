use std::io;
use std::sync::{mpsc, Arc, Mutex, MutexGuard};
use std::time::Instant;

use crate::adaptive_power::AdaptivePowerRuntimeService;
use crate::ai_smart::AiSmartRuntimeService;
use crate::ai_system::{AiSystemResourceManagerService, AiSystemTickInput};
use crate::cancel::{CancellationToken, WaitOutcome};
use crate::fan_health::FanAgentHealthPublisher;
use crate::hardware_bridge::HardwareTelemetrySnapshotReader;
use crate::latest_only_lane::LatestOnlyLane;
use crate::logging;
use crate::native::NativeCore;
use crate::paths;
use crate::process;
use crate::scheduler_evidence::AiSchedulerAutoEvidenceService;
use crate::smoothness::AiSystemSmoothnessGuardService;
use crate::startup_registration::StartupRegistration;
use crate::tray::{FanTrayState, TrayCommand, TrayHandle};
use crate::watchdog;

use super::helpers::{
    error_due, initial_ai_decision, loop_delay, read_telemetry, record_cleanup_error,
    rounded_tooltip_rpms,
};
use super::state::{CachedFanProfile, FanLoopState};
use super::{
    ErrorLog, TrayLoopAction, AI_TICK_TIMEOUT, HEARTBEAT_ERROR_INTERVAL, INITIAL_TRAY_RETRY,
    RESTART_ERROR_INTERVAL,
};

pub(super) struct AgentRuntime {
    pub(super) native: Arc<NativeCore>,
    pub(super) ai_only: bool,
    pub(super) adaptive_power: AdaptivePowerRuntimeService,
    pub(super) ai_smart: AiSmartRuntimeService,
    pub(super) ai_system: Arc<Mutex<AiSystemResourceManagerService>>,
    pub(super) ai_maintenance: Option<LatestOnlyLane<AiSystemTickInput>>,
    pub(super) smoothness: AiSystemSmoothnessGuardService,
    pub(super) scheduler_evidence: AiSchedulerAutoEvidenceService,
    pub(super) telemetry_reader: HardwareTelemetrySnapshotReader,
    pub(super) startup_registration: Option<StartupRegistration>,
    pub(super) tray: Option<TrayHandle>,
    pub(super) tray_commands: Option<mpsc::Receiver<TrayCommand>>,
    pub(super) health_publisher: Option<FanAgentHealthPublisher>,
    pub(super) next_tray_retry: Option<Instant>,
    pub(super) last_heartbeat_utc: i64,
    pub(super) heartbeat_error_log: ErrorLog,
    pub(super) restart_error_log: ErrorLog,
    pub(super) tray_error_log: ErrorLog,
}

impl AgentRuntime {
    pub(super) fn new(native: Arc<NativeCore>, ai_only: bool) -> Self {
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

    pub(super) fn run(&mut self, cancellation: &CancellationToken) -> io::Result<bool> {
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

    pub(super) fn shutdown(mut self) -> io::Result<()> {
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
}

fn lock_ai_system(
    service: &Arc<Mutex<AiSystemResourceManagerService>>,
) -> MutexGuard<'_, AiSystemResourceManagerService> {
    service
        .lock()
        .unwrap_or_else(|poisoned| poisoned.into_inner())
}
