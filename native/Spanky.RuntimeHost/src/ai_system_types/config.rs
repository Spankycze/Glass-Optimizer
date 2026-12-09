use super::*;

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

#[derive(Clone, Copy, Debug, Default, Eq, PartialEq)]
pub enum AiOptionalFeatureUsage {
    #[default]
    Unknown,
    InUse,
    CandidateForObservation,
}

// Managed System.Text.Json has no string-enum converter here, so it writes the
// raw number. Writing a name would make the managed reader reject the whole
// journal on its next load and stop every AI-owned restore.
impl Serialize for AiOptionalFeatureUsage {
    fn serialize<S>(&self, serializer: S) -> Result<S::Ok, S::Error>
    where
        S: Serializer,
    {
        serializer.serialize_u32(match self {
            AiOptionalFeatureUsage::Unknown => 0,
            AiOptionalFeatureUsage::InUse => 1,
            AiOptionalFeatureUsage::CandidateForObservation => 2,
        })
    }
}

// Builds that wrote this journal before the Rust port stored the managed enum's
// number, so reading only the names would reject the whole journal. A rejected
// journal sets the shutdown fault, and that fault stops the host from restoring
// anything the engine owns.
impl<'de> Deserialize<'de> for AiOptionalFeatureUsage {
    fn deserialize<D>(deserializer: D) -> Result<Self, D::Error>
    where
        D: Deserializer<'de>,
    {
        struct UsageVisitor;

        impl Visitor<'_> for UsageVisitor {
            type Value = AiOptionalFeatureUsage;

            fn expecting(&self, formatter: &mut std::fmt::Formatter) -> std::fmt::Result {
                formatter.write_str("a usage name or the number it used to be stored as")
            }

            fn visit_u64<E>(self, value: u64) -> Result<Self::Value, E>
            where
                E: serde::de::Error,
            {
                match value {
                    0 => Ok(AiOptionalFeatureUsage::Unknown),
                    1 => Ok(AiOptionalFeatureUsage::InUse),
                    2 => Ok(AiOptionalFeatureUsage::CandidateForObservation),
                    other => Err(E::invalid_value(
                        serde::de::Unexpected::Unsigned(other),
                        &self,
                    )),
                }
            }

            fn visit_str<E>(self, value: &str) -> Result<Self::Value, E>
            where
                E: serde::de::Error,
            {
                match value {
                    "Unknown" => Ok(AiOptionalFeatureUsage::Unknown),
                    "InUse" => Ok(AiOptionalFeatureUsage::InUse),
                    "CandidateForObservation" => {
                        Ok(AiOptionalFeatureUsage::CandidateForObservation)
                    }
                    other => Err(E::unknown_variant(
                        other,
                        &["Unknown", "InUse", "CandidateForObservation"],
                    )),
                }
            }
        }

        deserializer.deserialize_any(UsageVisitor)
    }
}
