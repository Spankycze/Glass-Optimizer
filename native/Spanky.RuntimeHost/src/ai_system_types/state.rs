use serde::{
    de::{Deserializer, Visitor},
    Deserialize, Serialize, Serializer,
};

use crate::time::DotNetDateTime;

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

#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(default, rename_all = "PascalCase")]
pub struct AiSystemRuntimeItemState {
    pub kind: String,
    pub id: String,
    pub managed: bool,
    pub sleeping: bool,
    pub blocked_reason: String,
    pub observation_since_utc: Option<DotNetDateTime>,
    pub cooldown_until_utc: Option<DotNetDateTime>,
    pub original_service_start: Option<i32>,
    pub original_task_enabled: Option<bool>,
    pub was_running_before: bool,
    pub rollbacks: i32,
    pub last_action: String,
    pub last_changed_utc: Option<DotNetDateTime>,
    pub baseline_load_percent: Option<f64>,
    pub verification_started_utc: Option<DotNetDateTime>,
    pub verification_last_sample_utc: Option<DotNetDateTime>,
    pub verification_samples: i32,
    pub verification_load_total: f64,
    pub performance_verified: bool,
    pub verification_phase: String,
    pub candidate_load_percent: Option<f64>,
    pub verification_load_min: Option<f64>,
    pub verification_load_max: Option<f64>,
    pub candidate_load_min: Option<f64>,
    pub candidate_load_max: Option<f64>,
    pub failed_benefit_trials: i32,
    pub original_task_next_run_utc: Option<DotNetDateTime>,
    pub pending_mutation: String,
    pub last_verified_benefit_absolute: f64,
    pub last_benefit_verified_utc: Option<DotNetDateTime>,
    pub last_verified_benefit_percent: f64,
    #[serde(rename = "BaselineAvailableRamMiB")]
    pub baseline_available_ram_mib: Option<f64>,
    pub verification_memory_samples: i32,
    // PascalCase would spell these `…Mib`; the durable journal was created by
    // the managed writer, which spells the unit `MiB`, and System.Text.Json
    // matches property names case-sensitively.
    #[serde(rename = "VerificationMemoryTotalMiB")]
    pub verification_memory_total_mib: f64,
    #[serde(rename = "VerificationMemoryMinMiB")]
    pub verification_memory_min_mib: Option<f64>,
    #[serde(rename = "VerificationMemoryMaxMiB")]
    pub verification_memory_max_mib: Option<f64>,
    pub verification_last_memory_snapshot_utc: Option<DotNetDateTime>,
    pub candidate_memory_samples: i32,
    #[serde(rename = "CandidateAvailableRamMiB")]
    pub candidate_available_ram_mib: Option<f64>,
    #[serde(rename = "CandidateMemoryMinMiB")]
    pub candidate_memory_min_mib: Option<f64>,
    #[serde(rename = "CandidateMemoryMaxMiB")]
    pub candidate_memory_max_mib: Option<f64>,
    #[serde(rename = "LastVerifiedAvailableRamBenefitMiB")]
    pub last_verified_available_ram_benefit_mib: Option<f64>,
    pub feature_first_observed_utc: Option<DotNetDateTime>,
    pub feature_last_observed_utc: Option<DotNetDateTime>,
    pub feature_observation_samples: i32,
    pub feature_observed_running: Option<bool>,
    pub feature_observed_usage: AiOptionalFeatureUsage,
    pub feature_last_confirmed_use_utc: Option<DotNetDateTime>,
    pub feature_last_usage_probe_utc: Option<DotNetDateTime>,
    pub driver_observation_last_utc: Option<DotNetDateTime>,
}

impl Default for AiSystemRuntimeItemState {
    fn default() -> Self {
        Self {
            kind: String::new(),
            id: String::new(),
            managed: false,
            sleeping: false,
            blocked_reason: String::new(),
            observation_since_utc: None,
            cooldown_until_utc: None,
            original_service_start: None,
            original_task_enabled: None,
            was_running_before: false,
            rollbacks: 0,
            last_action: String::new(),
            last_changed_utc: None,
            baseline_load_percent: None,
            verification_started_utc: None,
            verification_last_sample_utc: None,
            verification_samples: 0,
            verification_load_total: 0.0,
            performance_verified: false,
            verification_phase: String::new(),
            candidate_load_percent: None,
            verification_load_min: None,
            verification_load_max: None,
            candidate_load_min: None,
            candidate_load_max: None,
            failed_benefit_trials: 0,
            original_task_next_run_utc: None,
            pending_mutation: String::new(),
            last_verified_benefit_absolute: 0.0,
            last_benefit_verified_utc: None,
            last_verified_benefit_percent: 0.0,
            baseline_available_ram_mib: None,
            verification_memory_samples: 0,
            verification_memory_total_mib: 0.0,
            verification_memory_min_mib: None,
            verification_memory_max_mib: None,
            verification_last_memory_snapshot_utc: None,
            candidate_memory_samples: 0,
            candidate_available_ram_mib: None,
            candidate_memory_min_mib: None,
            candidate_memory_max_mib: None,
            last_verified_available_ram_benefit_mib: None,
            feature_first_observed_utc: None,
            feature_last_observed_utc: None,
            feature_observation_samples: 0,
            feature_observed_running: None,
            feature_observed_usage: AiOptionalFeatureUsage::Unknown,
            feature_last_confirmed_use_utc: None,
            feature_last_usage_probe_utc: None,
            driver_observation_last_utc: None,
        }
    }
}

#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(default, rename_all = "PascalCase")]
pub struct AiSystemActionHistoryEntry {
    pub timestamp_utc: DotNetDateTime,
    pub kind: String,
    pub id: String,
    pub action: String,
    pub reason: String,
}

impl Default for AiSystemActionHistoryEntry {
    fn default() -> Self {
        Self {
            timestamp_utc: DotNetDateTime::MIN_VALUE,
            kind: String::new(),
            id: String::new(),
            action: String::new(),
            reason: String::new(),
        }
    }
}

#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(default, rename_all = "PascalCase")]
pub struct AiSystemRuntimeHealth {
    pub updated_utc: DotNetDateTime,
    pub enabled: bool,
    pub services_enabled: bool,
    pub scheduled_tasks_enabled: bool,
    pub optional_devices_enabled: bool,
    pub managed: i32,
    pub sleeping: i32,
    pub blocked: i32,
    pub restored: i32,
    pub service_managed: i32,
    pub task_managed: i32,
    pub device_managed: i32,
    pub last_action: String,
    pub last_error: String,
    pub last_load_percent: f64,
    pub last_game_active: bool,
    pub last_real_idle: bool,
    pub active_verified_optimizations: i32,
    pub recent_verified_wins: i32,
    pub latest_measured_cpu_benefit_pp: f64,
    pub latest_measured_benefit_percent: f64,
    pub latest_verified_target: String,
    pub latest_verified_at_utc: Option<DotNetDateTime>,
    #[serde(rename = "LatestMeasuredAvailableRamBenefitMiB")]
    pub latest_measured_available_ram_benefit_mib: Option<f64>,
}

impl Default for AiSystemRuntimeHealth {
    fn default() -> Self {
        Self {
            updated_utc: DotNetDateTime::MIN_VALUE,
            enabled: true,
            services_enabled: true,
            scheduled_tasks_enabled: true,
            optional_devices_enabled: true,
            managed: 0,
            sleeping: 0,
            blocked: 0,
            restored: 0,
            service_managed: 0,
            task_managed: 0,
            device_managed: 0,
            last_action: String::new(),
            last_error: String::new(),
            last_load_percent: 0.0,
            last_game_active: false,
            last_real_idle: false,
            active_verified_optimizations: 0,
            recent_verified_wins: 0,
            latest_measured_cpu_benefit_pp: 0.0,
            latest_measured_benefit_percent: 0.0,
            latest_verified_target: String::new(),
            latest_verified_at_utc: None,
            latest_measured_available_ram_benefit_mib: None,
        }
    }
}
