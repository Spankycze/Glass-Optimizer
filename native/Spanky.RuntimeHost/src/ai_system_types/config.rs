use serde::{Deserialize, Serialize};

use super::json::read_bounded_stable;
use super::storage::{config_path, is_absent};

#[derive(Clone, Debug, Deserialize, Eq, PartialEq, Serialize)]
#[serde(default, rename_all = "PascalCase")]
pub struct AiSystemRuntimeConfig {
    pub enabled: bool,
    pub services_enabled: bool,
    pub scheduled_tasks_enabled: bool,
    pub optional_devices_enabled: bool,
    pub cloud_sync_enabled: bool,
    pub self_optimization_enabled: bool,
    pub observation_seconds: i32,
    pub action_cooldown_seconds: i32,
    pub tweaks_enabled: bool,
    pub power_plan_enabled: bool,
    pub security_enabled: bool,
    pub disable_windows_search_indexing: bool,
}

impl Default for AiSystemRuntimeConfig {
    fn default() -> Self {
        Self {
            enabled: true,
            services_enabled: true,
            scheduled_tasks_enabled: true,
            optional_devices_enabled: true,
            cloud_sync_enabled: true,
            self_optimization_enabled: true,
            observation_seconds: 180,
            action_cooldown_seconds: 300,
            tweaks_enabled: true,
            power_plan_enabled: true,
            security_enabled: true,
            disable_windows_search_indexing: false,
        }
    }
}

impl AiSystemRuntimeConfig {
    pub fn sanitize(mut self) -> Self {
        self.tweaks_enabled = false;
        self.security_enabled = false;
        self.observation_seconds = self.observation_seconds.clamp(30, 3600);
        self.action_cooldown_seconds = self.action_cooldown_seconds.clamp(30, 86_400);
        self
    }
}

/// Načte config jako C# facade: absence při prvním startu znamená defaults,
/// ale poškozený, zamčený nebo nečitelný soubor nikdy neobnoví autonomní zápis.
pub fn load_config() -> AiSystemRuntimeConfig {
    let path = config_path();
    let bytes = match read_bounded_stable(&path) {
        Ok(bytes) => bytes,
        Err(error) if is_absent(&error) => return AiSystemRuntimeConfig::default().sanitize(),
        Err(_) => {
            return AiSystemRuntimeConfig {
                enabled: false,
                ..AiSystemRuntimeConfig::default()
            }
            .sanitize()
        }
    };
    serde_json::from_slice::<AiSystemRuntimeConfig>(&bytes)
        .map(AiSystemRuntimeConfig::sanitize)
        .unwrap_or_else(|_| {
            AiSystemRuntimeConfig {
                enabled: false,
                ..AiSystemRuntimeConfig::default()
            }
            .sanitize()
        })
}
