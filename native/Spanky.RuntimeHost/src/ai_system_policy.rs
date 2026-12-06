//! Čisté doménové politiky, brány tichého okna a validace cest pro `ai_system`.

use std::io;
use std::path::Path;
use std::time::{Duration, Instant};

use crate::ai_system_types::{
    AiSystemRuntimeConfig, AiSystemRuntimeHealth, AiSystemRuntimeItemState,
};
use crate::time::DotNetDateTime;

pub(crate) const CLOUD_DISABLED: &str =
    "Google Drive cloud sync je v Rust RuntimeHost explicitně vypnutá (fail-closed)";
pub(crate) const SEARCH_DISABLED: &str =
    "Windows Search automatizace není v Rust RuntimeHost podporována (fail-closed)";
pub(crate) const MAX_QUIET_LOAD: f64 = 18.0;
pub(crate) const QUIET_LOAD_EXIT_MAX: f64 = 24.0;
pub(crate) const QUIET_LOAD_HARD_EXIT: f64 = 35.0;
pub(crate) const QUIET_ENTER_VOTES: u8 = 2;
pub(crate) const HIGH_LOAD_EXIT_VOTES: u8 = 2;
pub(crate) const POST_GAME_QUIET_HOLD: Duration = Duration::from_secs(45);
pub(crate) const MIN_BASELINE_SAMPLE_GAP: Duration = Duration::from_secs(10);
pub(crate) const DISCOVERY_RECHECK_INTERVAL: Duration = Duration::from_secs(15);
pub(crate) const MAX_SAMPLE_SILENCE_SECONDS: i64 = 5 * 60;

pub(crate) const JOURNAL_CONFLICT_CHANGED: &str =
    "AI ownership journal byl změněn jiným procesem; zápis byl odmítnut";
pub(crate) const JOURNAL_CONFLICT_CREATED: &str =
    "AI ownership journal vznikl mezi startem a prvním zápisem; zápis byl odmítnut";

pub(crate) fn is_journal_conflict(error: &io::Error) -> bool {
    error.kind() == io::ErrorKind::InvalidData
        && matches!(
            error.to_string().as_str(),
            JOURNAL_CONFLICT_CHANGED | JOURNAL_CONFLICT_CREATED
        )
}

// Both processes publish the same `Blocked` health field from the same journal,
// so the host must hide read-only optional-feature inventory exactly like the
// managed `AiOptionalFeatureSummaryPolicy.CountsAsBlocked` rule (backed by
// `spanky_ai_counts_as_blocked`) does; otherwise the panel reports every
// inventory row as a veto and contradicts its own list.
pub(crate) fn is_passive_observation(item: &AiSystemRuntimeItemState) -> bool {
    item.feature_observation_samples > 0
        && !item.managed
        && !item.sleeping
        && item.rollbacks == 0
        && item.verification_samples == 0
        && item.kind == "service"
        && item.last_action == "none"
        && item.blocked_reason.starts_with("Sledování [")
}

#[derive(Clone, Copy, Debug)]
pub(crate) struct Baseline {
    pub(crate) started: Instant,
    pub(crate) last_sample: Instant,
    pub(crate) last_probe: Instant,
    pub(crate) samples: i32,
    pub(crate) total: f64,
    pub(crate) minimum: f64,
    pub(crate) maximum: f64,
}

impl Baseline {
    pub(crate) fn new() -> Self {
        let now = Instant::now();
        Self {
            started: now,
            last_sample: now,
            last_probe: now,
            samples: 0,
            total: 0.0,
            minimum: f64::INFINITY,
            maximum: f64::NEG_INFINITY,
        }
    }

    pub(crate) fn is_stale(&self) -> bool {
        self.last_sample.elapsed() > Duration::from_secs(MAX_SAMPLE_SILENCE_SECONDS as u64)
    }

    pub(crate) fn sample_due(&self) -> bool {
        self.samples == 0 || self.last_sample.elapsed() >= MIN_BASELINE_SAMPLE_GAP
    }

    pub(crate) fn probe_due(&self) -> bool {
        self.last_probe.elapsed() >= DISCOVERY_RECHECK_INTERVAL
    }

    pub(crate) fn mark_probed(&mut self) {
        self.last_probe = Instant::now();
    }

    pub(crate) fn add(&mut self, load: f64) {
        self.last_sample = Instant::now();
        self.samples = self.samples.saturating_add(1);
        self.total += load;
        self.minimum = self.minimum.min(load);
        self.maximum = self.maximum.max(load);
    }

    pub(crate) fn mean(&self) -> f64 {
        self.total / self.samples as f64
    }
}

/// Hysterézní brána tichého okna: zabraňuje flappingu/thrashingu kolem 18 % CPU
/// i okamžitému spouštění nových experimentů při krátkém alt-tabu ze hry.
#[derive(Clone, Copy, Debug, Default)]
pub(crate) struct SafeWindowGate {
    quiet_active: bool,
    quiet_enter_votes: u8,
    high_load_exit_votes: u8,
    was_game_active: bool,
    last_game_ended_at: Option<Instant>,
}

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub(crate) struct SafeWindowVerdict {
    pub(crate) allow_managed_continue: bool,
    pub(crate) allow_new_discovery: bool,
}

impl SafeWindowGate {
    pub(crate) fn evaluate_at(
        &mut self,
        enabled: bool,
        self_optimization_enabled: bool,
        cpu_load_percent: f64,
        game_active: bool,
        smoothness_allows_experiment: bool,
        now: Instant,
    ) -> SafeWindowVerdict {
        if game_active {
            self.was_game_active = true;
            self.quiet_active = false;
            self.quiet_enter_votes = 0;
            self.high_load_exit_votes = 0;
            return SafeWindowVerdict {
                allow_managed_continue: false,
                allow_new_discovery: false,
            };
        }
        if self.was_game_active {
            self.was_game_active = false;
            self.last_game_ended_at = Some(now);
        }

        if !enabled
            || !self_optimization_enabled
            || !smoothness_allows_experiment
            || !cpu_load_percent.is_finite()
            || !(0.0..=100.0).contains(&cpu_load_percent)
        {
            self.quiet_active = false;
            self.quiet_enter_votes = 0;
            self.high_load_exit_votes = 0;
            return SafeWindowVerdict {
                allow_managed_continue: false,
                allow_new_discovery: false,
            };
        }

        let in_post_game_hold = self
            .last_game_ended_at
            .is_some_and(|ended| now.saturating_duration_since(ended) < POST_GAME_QUIET_HOLD);

        if cpu_load_percent <= MAX_QUIET_LOAD {
            self.high_load_exit_votes = 0;
            self.quiet_enter_votes = self
                .quiet_enter_votes
                .saturating_add(1)
                .min(QUIET_ENTER_VOTES);
            if self.quiet_enter_votes >= QUIET_ENTER_VOTES {
                self.quiet_active = true;
            }
            return SafeWindowVerdict {
                allow_managed_continue: true,
                allow_new_discovery: self.quiet_active && !in_post_game_hold,
            };
        }

        if cpu_load_percent >= QUIET_LOAD_HARD_EXIT {
            self.quiet_active = false;
            self.quiet_enter_votes = 0;
            self.high_load_exit_votes = HIGH_LOAD_EXIT_VOTES;
            return SafeWindowVerdict {
                allow_managed_continue: false,
                allow_new_discovery: false,
            };
        }

        if cpu_load_percent > QUIET_LOAD_EXIT_MAX {
            self.quiet_enter_votes = 0;
            self.high_load_exit_votes = self
                .high_load_exit_votes
                .saturating_add(1)
                .min(HIGH_LOAD_EXIT_VOTES);
            if self.high_load_exit_votes >= HIGH_LOAD_EXIT_VOTES {
                self.quiet_active = false;
            }
            return SafeWindowVerdict {
                allow_managed_continue: self.quiet_active,
                allow_new_discovery: false,
            };
        }

        // Hysterézní pásmo (MAX_QUIET_LOAD..=QUIET_LOAD_EXIT_MAX):
        // nové discovery se nespouští, ale rozběhnutý experiment neflappuje.
        self.quiet_enter_votes = 0;
        self.high_load_exit_votes = 0;
        SafeWindowVerdict {
            allow_managed_continue: self.quiet_active,
            allow_new_discovery: false,
        }
    }
}

#[derive(Clone, Debug, Eq, PartialEq)]
pub(crate) struct AiSystemHealthFingerprint {
    enabled: bool,
    services_enabled: bool,
    scheduled_tasks_enabled: bool,
    optional_devices_enabled: bool,
    managed: i32,
    sleeping: i32,
    blocked: i32,
    restored: i32,
    service_managed: i32,
    task_managed: i32,
    device_managed: i32,
    active_verified_optimizations: i32,
    recent_verified_wins: i32,
    last_action: String,
    last_error: String,
    last_game_active: bool,
    last_real_idle: bool,
    latest_verified_target: String,
    latest_verified_at_ticks: Option<i64>,
}

impl AiSystemHealthFingerprint {
    pub(crate) fn from_health(health: &AiSystemRuntimeHealth) -> Self {
        Self {
            enabled: health.enabled,
            services_enabled: health.services_enabled,
            scheduled_tasks_enabled: health.scheduled_tasks_enabled,
            optional_devices_enabled: health.optional_devices_enabled,
            managed: health.managed,
            sleeping: health.sleeping,
            blocked: health.blocked,
            restored: health.restored,
            service_managed: health.service_managed,
            task_managed: health.task_managed,
            device_managed: health.device_managed,
            active_verified_optimizations: health.active_verified_optimizations,
            recent_verified_wins: health.recent_verified_wins,
            last_action: health.last_action.clone(),
            last_error: health.last_error.clone(),
            last_game_active: health.last_game_active,
            last_real_idle: health.last_real_idle,
            latest_verified_target: health.latest_verified_target.clone(),
            latest_verified_at_ticks: health.latest_verified_at_utc.map(DotNetDateTime::ticks),
        }
    }
}

pub(crate) fn round_load_tenth(value: f64) -> f64 {
    if !value.is_finite() {
        return 0.0;
    }
    ((value.clamp(0.0, 100.0) * 10.0).round_ties_even()) / 10.0
}

pub(crate) fn is_structural_block_reason(reason: &str) -> bool {
    let lower = reason.to_ascii_lowercase();
    [
        "denylist",
        "není registrovaný",
        "neexistuje",
        "cannot find the file",
        "cannot find the path",
        "system cannot find",
        "nemá podporovaný",
        "nemá kernel driver",
        "imagepath není přímo",
        "servicedll není přímo",
        "nepodporovaný image host",
        "nepodporovaný start",
        "nepředvídatelný nebo neznámý trigger",
        "nemá právě jednu triggers",
        "nemá povolený předvídatelný trigger",
        "nepodporuje bezpečné zastavení",
        "dependenty",
        "připojené zařízení",
        "kořen xml není task",
        "task není povolený",
        "služba není v automatic/demand stavu",
        "native snapshot nemá verdikt",
        "os error 2",
        "os error 3",
        "os error 1060",
    ]
    .iter()
    .any(|pattern| lower.contains(pattern))
}

pub(crate) fn unsupported_config_error(config: &AiSystemRuntimeConfig) -> String {
    if config.cloud_sync_enabled {
        CLOUD_DISABLED.to_string()
    } else if config.disable_windows_search_indexing {
        SEARCH_DISABLED.to_string()
    } else {
        String::new()
    }
}

pub(crate) fn normalize_system_image_path(executable: &str, windows_dir: &Path) -> String {
    let lower = executable.to_ascii_lowercase();
    if let Some(rest) = lower.strip_prefix(r"\systemroot\") {
        let suffix = &executable[executable.len() - rest.len()..];
        return windows_dir.join(suffix).to_string_lossy().into_owned();
    }
    if let Some(rest) = lower.strip_prefix(r"system32\") {
        let suffix = &executable[executable.len() - rest.len()..];
        return windows_dir
            .join("System32")
            .join(suffix)
            .to_string_lossy()
            .into_owned();
    }
    executable.to_string()
}

pub(crate) fn service_start_allows_restore(
    observed_start: i32,
    original: i32,
    expected_candidate: i32,
) -> bool {
    observed_start == expected_candidate || observed_start == original
}
