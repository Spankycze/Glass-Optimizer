use std::fs;
use std::io;

use serde::{
    de::{Deserializer, Visitor},
    Deserialize, Serialize, Serializer,
};

use crate::atomic_file;
use crate::paths;
use crate::time::DotNetDateTime;

const MAX_JSON_BYTES: u64 = 4 * 1024 * 1024;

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

pub fn config_path() -> std::path::PathBuf {
    paths::program_data_root().join("ai-system-runtime.json")
}

pub fn health_path() -> std::path::PathBuf {
    paths::program_data_root().join("ai-system-runtime-health.json")
}

pub fn item_state_path() -> std::path::PathBuf {
    paths::program_data_root().join("ai-system-runtime-items.json")
}

pub fn action_history_path() -> std::path::PathBuf {
    paths::program_data_root().join("ai-system-actions.json")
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

pub fn load_items() -> io::Result<Vec<AiSystemRuntimeItemState>> {
    let rows: Vec<AiSystemRuntimeItemState> = match load_json(&item_state_path()) {
        Err(error) if is_absent(&error) => Vec::new(),
        Err(error) => return Err(error),
        Ok(rows) => rows,
    };
    // C# LoadItems přeskočí řádky „device" a do `_items` je nikdy nedostane.
    // Host je musí nechat venku stejně, jinak by z nich počítal vlastnictví a
    // přepis by je ztratil bez povědomí.
    Ok(rows
        .into_iter()
        .filter(|item| !item.kind.eq_ignore_ascii_case("device"))
        .collect())
}

pub fn save_items(items: &[AiSystemRuntimeItemState]) -> io::Result<()> {
    let _ = save_items_compact(items)?;
    Ok(())
}

pub fn save_items_compact(items: &[AiSystemRuntimeItemState]) -> io::Result<Vec<u8>> {
    validate_items(items)?;
    let path = item_state_path();
    let json = serde_json::to_vec(items)
        .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))?;
    if json.len() as u64 > MAX_JSON_BYTES {
        return Err(invalid("AI runtime JSON exceeds the size limit"));
    }
    atomic_file::write_bytes_atomic(&path, &json)?;
    let readback = fs::read(&path)?;
    if readback != json {
        return Err(invalid(
            "AI runtime JSON read-back differs from the durable write",
        ));
    }
    Ok(json)
}

pub fn load_health() -> io::Result<AiSystemRuntimeHealth> {
    match load_json(&health_path()) {
        Err(error) if is_absent(&error) => Ok(AiSystemRuntimeHealth::default()),
        result => result,
    }
}

pub fn save_health(health: &AiSystemRuntimeHealth) -> io::Result<()> {
    if !health.last_load_percent.is_finite()
        || !health.latest_measured_cpu_benefit_pp.is_finite()
        || !health.latest_measured_benefit_percent.is_finite()
        || health
            .latest_measured_available_ram_benefit_mib
            .is_some_and(|v| !v.is_finite())
    {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            "AI runtime health contains invalid telemetry",
        ));
    }
    // Health snapshot není ownership WAL journal: kompaktní atomický zápis bez
    // pretty-printu a bez zbytečného read-backu z disku (stejně jako C# WriteHealth).
    let json = serde_json::to_vec(health)
        .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))?;
    if json.len() as u64 > MAX_JSON_BYTES {
        return Err(invalid("AI runtime JSON exceeds the size limit"));
    }
    atomic_file::write_bytes_atomic(&health_path(), &json)
}

pub fn load_action_history() -> io::Result<Vec<AiSystemActionHistoryEntry>> {
    match load_json(&action_history_path()) {
        Err(error) if is_absent(&error) => Ok(Vec::new()),
        result => result,
    }
}

pub fn save_action_history(entries: &[AiSystemActionHistoryEntry]) -> io::Result<()> {
    if entries.len() > MAX_ACTION_HISTORY {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            "AI action history exceeds the bounded limit",
        ));
    }
    save_json(&action_history_path(), entries)
}

pub(crate) const MAX_ACTION_HISTORY: usize = 256;
const MAX_ITEMS: usize = 4096;

/// Validuje ownership journal před jakýmkoli čtením rozhodnutí nebo zápisem.
/// Neznámý/redundantní záznam zůstane zachován, ale nikdy nevydá oprávnění k mutaci.
pub(crate) fn validate_items(items: &[AiSystemRuntimeItemState]) -> io::Result<()> {
    if items.len() > MAX_ITEMS {
        return Err(invalid("AI ownership journal exceeds the item limit"));
    }
    let mut keys = std::collections::HashSet::with_capacity(items.len());
    for item in items {
        let kind = item.kind.to_ascii_lowercase();
        if !matches!(kind.as_str(), "service" | "task" | "driver")
            || item.id.is_empty()
            || item.id.len() > 1024
            || item.id.contains(['\0', '\r', '\n'])
            || !keys.insert(format!("{kind}\0{}", item.id.to_ascii_lowercase()))
        {
            return Err(invalid(
                "AI ownership journal contains an invalid or duplicate item",
            ));
        }
        if item.sleeping && !item.managed {
            return Err(invalid(
                "AI ownership journal has sleeping state without ownership",
            ));
        }
        if !item.pending_mutation.is_empty() && !item.managed {
            // C# tuto podobu schválně ponechává pro manuální recovery; servis ji
            // načte, ale globálně zablokuje nové i obnovovací mutace.
        }
        if item.managed {
            let original_known = match kind.as_str() {
                "service" | "driver" => item.original_service_start.is_some(),
                "task" => item.original_task_enabled.is_some(),
                _ => false,
            };
            if !original_known {
                return Err(invalid(
                    "AI ownership journal has managed state without original state",
                ));
            }
        }
        if !item.verification_phase.is_empty()
            && !item.verification_phase.eq_ignore_ascii_case("CandidateB")
            && !item.verification_phase.eq_ignore_ascii_case("ReferenceA")
        {
            return Err(invalid(
                "AI ownership journal contains an unknown trial phase",
            ));
        }
        for value in [
            item.baseline_load_percent,
            item.candidate_load_percent,
            item.verification_load_min,
            item.verification_load_max,
            item.candidate_load_min,
            item.candidate_load_max,
            Some(item.last_verified_benefit_absolute),
            Some(item.last_verified_benefit_percent),
            item.baseline_available_ram_mib,
            item.candidate_available_ram_mib,
            item.last_verified_available_ram_benefit_mib,
        ]
        .into_iter()
        .flatten()
        {
            if !value.is_finite() {
                return Err(invalid("AI ownership journal contains non-finite evidence"));
            }
        }
        if item.verification_samples < 0
            || item.verification_memory_samples < 0
            || item.candidate_memory_samples < 0
            || item.feature_observation_samples < 0
            || item.rollbacks < 0
            || item.failed_benefit_trials < 0
        {
            return Err(invalid("AI ownership journal contains a negative counter"));
        }
    }
    Ok(())
}

pub(crate) fn load_json<T: for<'de> Deserialize<'de>>(path: &std::path::Path) -> io::Result<T> {
    let bytes = read_bounded_stable(path)?;
    let decoded = decode_json_text(&bytes)?;
    serde_json::from_str(&decoded)
        .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))
}

/// C# persistence reader přijímá UTF-8/UTF-16/UTF-32 s BOM. RuntimeHost tuto
/// kompatibilitu potřebuje i pro historii akcí vzniklou v dřívějším procesu.
fn decode_json_text(bytes: &[u8]) -> io::Result<String> {
    if bytes.starts_with(&[0xEF, 0xBB, 0xBF]) {
        return String::from_utf8(bytes[3..].to_vec())
            .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error));
    }
    if bytes.starts_with(&[0xFF, 0xFE, 0x00, 0x00]) {
        return decode_utf32(bytes, true);
    }
    if bytes.starts_with(&[0x00, 0x00, 0xFE, 0xFF]) {
        return decode_utf32(bytes, false);
    }
    if bytes.starts_with(&[0xFF, 0xFE]) {
        return decode_utf16(bytes, true);
    }
    if bytes.starts_with(&[0xFE, 0xFF]) {
        return decode_utf16(bytes, false);
    }
    String::from_utf8(bytes.to_vec())
        .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))
}

fn decode_utf16(bytes: &[u8], little_endian: bool) -> io::Result<String> {
    let payload = &bytes[2..];
    if !payload.len().is_multiple_of(2) {
        return Err(invalid("AI runtime UTF-16 JSON has an odd byte length"));
    }
    let units = payload
        .as_chunks::<2>()
        .0
        .iter()
        .map(|pair| {
            if little_endian {
                u16::from_le_bytes([pair[0], pair[1]])
            } else {
                u16::from_be_bytes([pair[0], pair[1]])
            }
        })
        .collect::<Vec<_>>();
    String::from_utf16(&units).map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))
}

fn decode_utf32(bytes: &[u8], little_endian: bool) -> io::Result<String> {
    let payload = &bytes[4..];
    if !payload.len().is_multiple_of(4) {
        return Err(invalid("AI runtime UTF-32 JSON has an invalid byte length"));
    }
    let mut text = String::with_capacity(payload.len() / 4);
    for chunk in payload.as_chunks::<4>().0 {
        let value = if little_endian {
            u32::from_le_bytes([chunk[0], chunk[1], chunk[2], chunk[3]])
        } else {
            u32::from_be_bytes([chunk[0], chunk[1], chunk[2], chunk[3]])
        };
        let character = char::from_u32(value)
            .ok_or_else(|| invalid("AI runtime UTF-32 JSON contains an invalid scalar"))?;
        text.push(character);
    }
    Ok(text)
}

pub(crate) fn read_bounded_stable(path: &std::path::Path) -> io::Result<Vec<u8>> {
    let metadata = fs::metadata(path)?;
    if metadata.len() > MAX_JSON_BYTES {
        return Err(invalid("AI runtime JSON exceeds the size limit"));
    }
    let first = fs::read(path)?;
    if first.len() as u64 > MAX_JSON_BYTES {
        return Err(invalid("AI runtime JSON exceeds the size limit"));
    }
    // Druhé čtení je pro ownership journal závazné: atomický replace může
    // dokončit mezi metadata a prvním read a nesmíme rozhodnout z mezistavu.
    let second = fs::read(path)?;
    if first != second {
        return Err(invalid("AI runtime JSON changed during read"));
    }
    Ok(first)
}

pub(crate) fn save_json<T: Serialize + ?Sized>(
    path: &std::path::Path,
    value: &T,
) -> io::Result<()> {
    let json = serde_json::to_vec_pretty(value)
        .map_err(|error| io::Error::new(io::ErrorKind::InvalidData, error))?;
    if json.len() as u64 > MAX_JSON_BYTES {
        return Err(invalid("AI runtime JSON exceeds the size limit"));
    }
    atomic_file::write_bytes_atomic(path, &json)?;
    let readback = fs::read(path)?;
    if readback != json {
        return Err(invalid(
            "AI runtime JSON read-back differs from the durable write",
        ));
    }
    Ok(())
}

fn is_absent(error: &io::Error) -> bool {
    matches!(
        error.kind(),
        io::ErrorKind::NotFound | io::ErrorKind::NotADirectory
    )
}

fn invalid(message: impl Into<String>) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, message.into())
}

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
