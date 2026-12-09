use super::json::MAX_JSON_BYTES;
use super::*;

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

pub(super) fn is_absent(error: &io::Error) -> bool {
    matches!(
        error.kind(),
        io::ErrorKind::NotFound | io::ErrorKind::NotADirectory
    )
}

pub(super) fn invalid(message: impl Into<String>) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, message.into())
}
