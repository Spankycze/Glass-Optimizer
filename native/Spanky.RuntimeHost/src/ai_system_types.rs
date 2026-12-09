use std::fs;
use std::io;

use serde::{
    de::{Deserializer, Visitor},
    Deserialize, Serialize, Serializer,
};

use crate::atomic_file;
use crate::paths;
use crate::time::DotNetDateTime;

mod config;
mod json;
mod state;
mod storage;

pub use config::{AiOptionalFeatureUsage, AiSystemRuntimeConfig};
pub(crate) use json::save_json;
pub(crate) use json::{load_json, read_bounded_stable};
pub use state::{AiSystemActionHistoryEntry, AiSystemRuntimeHealth, AiSystemRuntimeItemState};
pub(crate) use storage::MAX_ACTION_HISTORY;
pub use storage::{
    action_history_path, config_path, health_path, item_state_path, load_action_history,
    load_config, load_health, load_items, save_action_history, save_health, save_items,
    save_items_compact,
};

#[cfg(test)]
mod tests {
    use super::*;

    fn parse(items: &str) -> Vec<AiSystemRuntimeItemState> {
        serde_json::from_str(items).expect("journal must load")
    }

    #[test]
    fn usage_accepts_legacy_numbers_and_names() {
        let legacy = r#"[{"Kind":"driver","Id":"Beep","FeatureObservedUsage":2}]"#;
        let current = r#"[{"Kind":"driver","Id":"Beep","FeatureObservedUsage":"InUse"}]"#;
        let omitted = r#"[{"Kind":"driver","Id":"Beep"}]"#;
        assert_eq!(
            parse(legacy)[0].feature_observed_usage,
            AiOptionalFeatureUsage::CandidateForObservation
        );
        assert_eq!(
            parse(current)[0].feature_observed_usage,
            AiOptionalFeatureUsage::InUse
        );
        assert_eq!(
            parse(omitted)[0].feature_observed_usage,
            AiOptionalFeatureUsage::Unknown
        );
        assert!(serde_json::from_str::<Vec<AiSystemRuntimeItemState>>(
            r#"[{"Kind":"driver","Id":"Beep","FeatureObservedUsage":7}]"#
        )
        .is_err());
    }

    #[test]
    fn usage_round_trips_in_the_managed_number_form() {
        let items = parse(r#"[{"Kind":"task","Id":"X","FeatureObservedUsage":1}]"#);
        assert_eq!(
            items[0].feature_observed_usage,
            AiOptionalFeatureUsage::InUse
        );
        let text = serde_json::to_string(&items).unwrap();
        assert!(
            text.contains("\"FeatureObservedUsage\":1"),
            "System.Text.Json čte tuto enum pouze jako číslo: {text}"
        );
        let reloaded = parse(&text);
        assert_eq!(reloaded[0].kind, items[0].kind);
        assert_eq!(
            reloaded[0].feature_observed_usage,
            items[0].feature_observed_usage
        );
    }

    #[test]
    fn ram_fields_keep_the_managed_mib_spelling() {
        let items = parse(
            r#"[{"Kind":"service","Id":"X","BaselineAvailableRamMiB":12.5,
            "VerificationMemoryTotalMiB":32.0,"VerificationMemoryMinMiB":1.5,
            "VerificationMemoryMaxMiB":2.5,"CandidateAvailableRamMiB":11.0,
            "CandidateMemoryMinMiB":1.25,"CandidateMemoryMaxMiB":2.25,
            "LastVerifiedAvailableRamBenefitMiB":3.0}]"#,
        );
        let item = &items[0];
        assert_eq!(item.baseline_available_ram_mib, Some(12.5));
        assert_eq!(item.verification_memory_total_mib, 32.0);
        assert_eq!(item.verification_memory_min_mib, Some(1.5));
        assert_eq!(item.verification_memory_max_mib, Some(2.5));
        assert_eq!(item.candidate_available_ram_mib, Some(11.0));
        assert_eq!(item.candidate_memory_min_mib, Some(1.25));
        assert_eq!(item.candidate_memory_max_mib, Some(2.25));
        assert_eq!(item.last_verified_available_ram_benefit_mib, Some(3.0));
        let text = serde_json::to_string(item).unwrap();
        for key in [
            "BaselineAvailableRamMiB",
            "VerificationMemoryTotalMiB",
            "VerificationMemoryMinMiB",
            "VerificationMemoryMaxMiB",
            "CandidateAvailableRamMiB",
            "CandidateMemoryMinMiB",
            "CandidateMemoryMaxMiB",
            "LastVerifiedAvailableRamBenefitMiB",
        ] {
            assert!(text.contains(key), "chybí {key} v {text}");
            assert!(
                !text.contains(&format!("\"{key}\":null")),
                "{key} se ztratilo: {text}"
            );
        }
        let health: AiSystemRuntimeHealth = serde_json::from_str(
            r#"{"UpdatedUtc":"2026-12-02T10:00:00Z","LatestMeasuredAvailableRamBenefitMiB":7.5}"#,
        )
        .expect("health journal must load");
        assert_eq!(health.latest_measured_available_ram_benefit_mib, Some(7.5));
        assert!(serde_json::to_string(&health)
            .unwrap()
            .contains("\"LatestMeasuredAvailableRamBenefitMiB\":7.5"));
    }
}
