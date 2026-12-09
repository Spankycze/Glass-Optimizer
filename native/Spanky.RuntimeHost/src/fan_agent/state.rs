use std::fs;
use std::time::{Instant, SystemTime};

use crate::fan_curve::{FanControlMode, AUTO65_MINIMUM_RPM, MAXIMUM_RPM};
use crate::fan_profile::FanProfile;
use crate::lianli_hid;
use crate::paths;
use crate::time::DotNetDateTime;
use crate::tray::FanTrayState;

use super::helpers::load_profile;
use super::*;

#[derive(Clone, Copy, Debug, Default)]
pub(super) struct AiMaintenanceDispatchState {
    last_submit: Option<Instant>,
    last_game_active: bool,
    last_real_idle: bool,
    last_smoothness_allowed: bool,
    last_config_enabled: Option<bool>,
}

impl AiMaintenanceDispatchState {
    pub(super) fn should_submit(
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

    pub(super) fn record(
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

pub(super) struct CachedFanProfile {
    stamp: Option<(Option<SystemTime>, u64)>,
    profile: FanProfile,
}

impl CachedFanProfile {
    pub(super) fn load() -> Self {
        let path = paths::fan_profile_path();
        let stamp = file_stamp(&path);
        let profile = load_profile();
        Self { stamp, profile }
    }

    pub(super) fn current(&mut self) -> FanProfile {
        let path = paths::fan_profile_path();
        let current_stamp = file_stamp(&path);
        if current_stamp.is_some() && current_stamp == self.stamp {
            return self.profile.clone();
        }
        self.profile = load_profile();
        self.stamp = file_stamp(&path);
        self.profile.clone()
    }

    pub(super) fn invalidate(&mut self) {
        self.stamp = None;
    }
}

fn file_stamp(path: &std::path::Path) -> Option<(Option<SystemTime>, u64)> {
    let metadata = fs::metadata(path).ok()?;
    Some((metadata.modified().ok(), metadata.len()))
}

pub(super) struct FanLoopState {
    pub(super) cached_profile: CachedFanProfile,
    pub(super) ai_dispatch: AiMaintenanceDispatchState,
    pub(super) target_mode_rpm: i32,
    pub(super) auto65_base_rpm: i32,
    pub(super) last_applied_rpm: [i32; lianli_hid::PHYSICAL_FAN_CHANNELS],
    pub(super) last_apply: [Option<Instant>; lianli_hid::PHYSICAL_FAN_CHANNELS],
    pub(super) seen_active_channel: [bool; lianli_hid::PHYSICAL_FAN_CHANNELS],
    pub(super) zero_rpm_votes: [u32; lianli_hid::PHYSICAL_FAN_CHANNELS],
    pub(super) rpm_under_target_votes: u32,
    pub(super) smoothed_rpms: [f64; lianli_hid::PHYSICAL_FAN_CHANNELS],
    pub(super) filtered_temp: Option<f64>,
    pub(super) previous_filtered_temp: Option<f64>,
    pub(super) last_hid_success_utc: Option<DotNetDateTime>,
    pub(super) last_hid_error: Option<String>,
    pub(super) hid_was_faulted: bool,
    pub(super) last_control_mode: Option<FanControlMode>,
    pub(super) last_fixed_applied_rpm: Option<i32>,
    pub(super) last_health_publish: Option<Instant>,
    pub(super) last_tooltip_update: Option<Instant>,
    pub(super) last_tooltip_state: Option<FanTrayState>,
    pub(super) hid_error_log: ErrorLog,
    pub(super) fan_error_log: ErrorLog,
    pub(super) power_error_log: ErrorLog,
    pub(super) ai_error_log: ErrorLog,
    pub(super) telemetry_error_log: ErrorLog,
}

impl FanLoopState {
    pub(super) fn new(cached_profile: CachedFanProfile) -> Self {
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
