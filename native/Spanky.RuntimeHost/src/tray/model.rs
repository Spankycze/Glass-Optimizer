use crate::fan_profile::FanProfile;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum TrayCommand {
    ToggleAuto65,
    FixedRpm(i32),
    OpenFans,
    RestartAgent,
    Exit,
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum FanTrayState {
    #[default]
    Ok,
    Warning,
    Error,
}

#[derive(Clone, Debug)]
pub struct TrayUpdate {
    pub profile: FanProfile,
    pub cpu_temp_c: Option<f64>,
    pub rpms: [i32; 4],
    pub active: bool,
    pub state: FanTrayState,
    pub power_mode: String,
    pub game_active: bool,
    pub ai_enabled: bool,
    pub ai_anomaly_score: Option<i32>,
}

impl Default for TrayUpdate {
    fn default() -> Self {
        Self {
            profile: FanProfile::default(),
            cpu_temp_c: None,
            rpms: [-1; 4],
            active: false,
            state: FanTrayState::Ok,
            power_mode: "Balanced".to_owned(),
            game_active: false,
            ai_enabled: false,
            ai_anomaly_score: None,
        }
    }
}
