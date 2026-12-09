use serde::{Deserialize, Serialize};

use crate::time::DotNetDateTime;

/// Okamžitý, read-only obraz systému používaný bezpečnostními branami RuntimeHostu.
#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all = "PascalCase")]
pub struct AiSystemSmoothnessHealth {
    pub updated_utc: DotNetDateTime,
    pub cpu_load_percent: f64,
    pub used_ram_percent: f64,
    // Managed AiSystemSmoothnessHealth má `FreeRamGiB`; PascalCase z `free_ram_gib`
    // dělá `FreeRamGib`, což druhá strana při case-sensitivním čtení přehlédne.
    #[serde(rename = "FreeRamGiB")]
    pub free_ram_gib: f64,
    pub state: String,
    pub detail: String,
    pub game_active: bool,
    pub disk_busy_percent: Option<f64>,
    pub disk_latency_ms: Option<f64>,
    pub recovery_wait_seconds: i32,
    pub hottest_logical_processor_percent: Option<f64>,
    pub hottest_logical_processor: String,
    pub logical_core_pressure_samples: i32,
}

#[derive(Clone)]
pub(super) struct LogicalCorePeak {
    pub(super) percent: f64,
    pub(super) name: String,
}
