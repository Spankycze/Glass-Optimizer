use serde::Serialize;
use std::io;

use crate::atomic_file;
use crate::latest_only_lane::LatestOnlyLane;
use crate::paths;
use crate::time::DotNetDateTime;

#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "PascalCase")]
pub struct FanAgentHealth {
    pub updated_utc: DotNetDateTime,
    pub process_id: i32,
    pub version: String,
    pub healthy: bool,
    pub hid_ok: bool,
    pub last_hid_success_utc: Option<DotNetDateTime>,
    pub last_error: Option<String>,
    pub cpu_temp_c: Option<f64>,
    pub rpms: Vec<i32>,
    pub auto65: bool,
    pub power_mode: String,
    pub game_active: bool,
    pub real_idle: bool,
    pub load_percent: f64,
    pub package_power_w: Option<f64>,
    // Managed FanAgentHealth píše `EffectiveClockMHz` a System.Text.Json
    // porovnává jména case-sensitively.
    #[serde(rename = "EffectiveClockMHz")]
    pub effective_clock_mhz: Option<f64>,
    pub ai_enabled: bool,
    pub ai_mode: String,
    pub ai_anomaly_score: f64,
    pub ai_confidence: f64,
    pub ai_predicted_temp_10s: f64,
    pub ai_prediction: String,
    pub ai_learned_baseline: String,
    pub ai_last_action: String,
    pub ai_game_phase: String,
}

pub struct FanAgentHealthPublisher {
    lane: LatestOnlyLane<FanAgentHealth>,
}

impl FanAgentHealthPublisher {
    pub fn new() -> io::Result<Self> {
        let path = paths::fan_agent_file("fan-agent-health.json");
        let write_path = path.clone();
        let lane = LatestOnlyLane::new(move |health, _| {
            let json = serde_json::to_vec(&health)
                .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))?;
            atomic_file::write_bytes_atomic(&write_path, &json)
        })?;
        Ok(Self { lane })
    }

    pub fn publish(&self, health: FanAgentHealth) -> bool {
        self.lane.submit(health)
    }

    pub fn shutdown(&mut self) -> io::Result<()> {
        self.lane.close(true);
        self.lane.join()
    }
}

impl Drop for FanAgentHealthPublisher {
    fn drop(&mut self) {
        self.lane.close(true);
        if let Err(error) = self.lane.join() {
            crate::logging::error(
                "lianli",
                "Fan health status final write failed",
                Some(&error),
            );
        }
    }
}
