//! Produkční parity `AiSmartRuntimeService`: model, stav a rozhodování zůstávají
//! v nativním C ABI, tento modul vlastní jen řízení ticku, texty a atomický JSON.

use std::collections::HashSet;
use std::fmt::Write;
use std::fs::File;
use std::io::{self, Read};
use std::sync::{Arc, Mutex, OnceLock};

use serde::de::{self, MapAccess, Visitor};
use serde::ser::SerializeMap;
use serde::{Deserialize, Deserializer, Serialize, Serializer};
use windows::core::{PCWSTR, PWSTR};
use windows::Win32::Foundation::FILETIME;
use windows::Win32::Globalization::{
    GetLocaleInfoEx, GetNumberFormatEx, LOCALE_INEGNUMBER, LOCALE_SDECIMAL, LOCALE_SNAN,
    LOCALE_SNEGINFINITY, LOCALE_SPOSINFINITY, LOCALE_STHOUSAND, NUMBERFMTW,
};
use windows::Win32::Storage::FileSystem::{FileTimeToLocalFileTime, LocalFileTimeToFileTime};

use crate::atomic_file::write_text_atomic;
use crate::lianli_hid::MAXIMUM_RPM;
use crate::logging;
use crate::native::{
    AiWorkloadClass, NativeCore, SmartBaseline, SmartInput, SmartOutput, SmartState,
};
use crate::paths;
use crate::telemetry::CpuTelemetrySample;
use crate::time::DotNetDateTime;

use baseline::BaselineLabelCache;
use culture::CurrentCultureNumbers;
use datetime::SmartDateTime;
use model::ActionCode;
use model::AiSmartRuntimeModel;

const MAX_MODEL_BYTES: u64 = 1024 * 1024;
const TICKS_AT_UNIX_EPOCH: i64 = 621_355_968_000_000_000;
const TICKS_PER_SECOND: i64 = 10_000_000;
const ACTION_TEXTS: [&str; 11] = [
    "none",
    "HID reconnect/watch",
    "CPU telemetry fallback",
    "fan feedback unavailable",
    "fan target self-heal",
    "thermal anomaly protection",
    "HID telemetry restored",
    "CPU telemetry restored",
    "fan feedback restored",
    "predictive fan preboost",
    "game load preboost",
];

/// Veřejný výsledek jednoho ticku, odpovídající C# recordu.
#[derive(Clone, Debug, PartialEq)]
pub struct AiSmartRuntimeDecision {
    pub enabled: bool,
    pub mode: String,
    pub game_phase: String,
    pub anomaly_score: f64,
    pub confidence: f64,
    pub predicted_temp_10s: f64,
    pub prediction: String,
    pub learned_baseline: String,
    pub last_action: String,
    pub fan_rpm_bias: i32,
    pub prefer_performance: bool,
    pub prefer_idle: bool,
}

/// Synchronní vlastník AI Smart modelu; sdílený `NativeCore` zůstává mimo tick.
pub struct AiSmartRuntimeService {
    native: Arc<NativeCore>,
    model: AiSmartRuntimeModel,
    model_generation: u64,
    global_baseline_generation: Option<u64>,
    global_baseline_cache: Option<SmartBaseline>,
    baseline_label_cache: Option<BaselineLabelCache>,
    last_persist_utc: SmartDateTime,
    last_persist_failure_utc: SmartDateTime,
    last_model_sample_utc: SmartDateTime,
    last_model_sample_workload: AiWorkloadClass,
    model_dirty: bool,
    previous_temp: Option<f64>,
    previous_temp_utc: SmartDateTime,
    smoothed_trend: f64,
    smoothed_anomaly: f64,
    high_anomaly_votes: i32,
    last_anomaly_evidence_utc: SmartDateTime,
    last_confidence_workload: AiWorkloadClass,
    workload_stable_samples: i32,
    last_confidence_sample_utc: SmartDateTime,
    last_action: ActionCode,
    last_action_utc: SmartDateTime,
    last_action_log_utc: SmartDateTime,
    last_logged_action: String,
    numbers: CurrentCultureNumbers,
}

mod baseline;
mod culture;
mod datetime;
mod model;
mod prediction;
mod service;

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn model_clock_key_matches_its_own_deserializer() {
        let model = AiSmartRuntimeModel {
            samples: 4,
            avg_temp_c: 51.0,
            avg_power_w: 42.0,
            avg_load_percent: 13.0,
            avg_rpm: 900.0,
            avg_clock_mhz: 356.0,
            updated_utc: SmartDateTime::MIN_VALUE,
            workloads: None,
        };
        let text = serde_json::to_string(&model).unwrap();
        assert!(
            text.contains(r#""AvgClockMHz":356.0"#),
            "odvozený zápis musí odpovídat klíči, který čte BaselineVisitor: {text}"
        );
        let round: AiSmartRuntimeModel = serde_json::from_str(&text).unwrap();
        assert_eq!(round.avg_clock_mhz, model.avg_clock_mhz);
    }
}
