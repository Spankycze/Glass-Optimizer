use super::*;

pub(super) fn item_key(kind: &str, id: &str) -> String {
    format!("{}\0{}", kind.to_ascii_lowercase(), id.to_ascii_lowercase())
}

pub(super) fn invalid(message: impl Into<String>) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, message.into())
}

pub(super) fn ensure_active(token: &CancellationToken) -> io::Result<()> {
    if token.is_cancelled() {
        Err(io::Error::new(
            io::ErrorKind::Interrupted,
            "AI operace byla zrušena",
        ))
    } else {
        Ok(())
    }
}

pub(super) fn release_item_state(
    mut state: AiSystemRuntimeItemState,
    externally_needed: bool,
) -> AiSystemRuntimeItemState {
    state.managed = false;
    state.sleeping = false;
    state.pending_mutation.clear();
    state.original_service_start = None;
    state.original_task_enabled = None;
    state.was_running_before = false;
    state.observation_since_utc = None;
    state.baseline_load_percent = None;
    state.baseline_available_ram_mib = None;
    state.verification_started_utc = None;
    state.verification_last_sample_utc = None;
    state.verification_samples = 0;
    state.verification_load_total = 0.0;
    state.performance_verified = false;
    state.verification_phase.clear();
    state.candidate_load_percent = None;
    state.verification_load_min = None;
    state.verification_load_max = None;
    state.candidate_load_min = None;
    state.candidate_load_max = None;
    state.verification_memory_samples = 0;
    state.verification_memory_total_mib = 0.0;
    state.verification_memory_min_mib = None;
    state.verification_memory_max_mib = None;
    state.verification_last_memory_snapshot_utc = None;
    state.candidate_memory_samples = 0;
    state.candidate_available_ram_mib = None;
    state.candidate_memory_min_mib = None;
    state.candidate_memory_max_mib = None;
    state.rollbacks = state.rollbacks.saturating_add(1);
    let cooldown_minutes = if externally_needed {
        360
    } else {
        10_i64.saturating_mul(state.rollbacks as i64)
    };
    state.cooldown_until_utc =
        Some(DotNetDateTime::utc_now().saturating_add_seconds(cooldown_minutes * 60));
    state
}

pub(super) fn passive_observation_reason(area: &str, state: u32, long_stopped: bool) -> String {
    let mut reason = match state {
        1 => format!("Sledování [{area}]: nyní neběží; dlouhodobé využití není ověřené"),
        4 => format!("Sledování [{area}]: služba běží; skutečné využití není ověřené"),
        _ => format!("Sledování [{area}]: služba mění stav / je pozastavená; využití není ověřené"),
    };
    if long_stopped {
        reason.push_str("; 6 h bez běhu při kontrolních vzorcích (mezi nimi neověřeno)");
    }
    reason
}
