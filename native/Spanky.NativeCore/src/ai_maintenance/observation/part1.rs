use super::*;

pub(in super::super) fn observation_seconds(configured: i32, kind: &[u16]) -> i32 {
    let mut configured = configured;
    if configured <= 0 {
        configured = STANDARD_OBSERVATION;
    }
    if configured != STANDARD_OBSERVATION {
        return configured;
    }
    if is_service(kind) {
        return 120;
    }
    if is_task(kind) {
        return 90;
    }
    configured
}

pub(in super::super) fn candidate_observation_seconds(
    configured: i32,
    kind: &[u16],
    ev: &Ev<'_>,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    let usual = observation_seconds(configured, kind);
    if configured != STANDARD_OBSERVATION
        || !ordinal_eq_units(kind, ev.kind)
        || !has_recent_proven_benefit(ev, now_ticks, now_kind)
    {
        return usual;
    }
    let Some((proof_ticks, _)) = ev.proof else {
        return usual;
    };
    let age = now_ticks - proof_ticks;
    let day = 24 * 3600 * TPS;
    if is_service(kind) {
        return if age > 3 * day {
            105
        } else if age > day {
            90
        } else {
            75
        };
    }
    if is_task(kind) {
        return if age > 3 * day {
            80
        } else if age > day {
            70
        } else {
            60
        };
    }
    usual
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_observation_seconds(configured: i32, kind: *const u16) -> i32 {
    match text(kind) {
        Some(k) => observation_seconds(configured, k),
        None => -1,
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_candidate_observation_seconds(
    configured: i32,
    kind: *const u16,
    evidence: *const AiItemEvidence,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    let k = match text(kind) {
        Some(k) => k,
        None => return -1,
    };
    let ev = match read_ev(evidence) {
        Some(ev) => ev,
        None => return -1,
    };
    candidate_observation_seconds(configured, k, &ev, now_ticks, now_kind)
}

/// Credits at most 60 s of the running quiet epoch and keeps a previous start
/// only when it belongs to that same epoch. 0 success, -1 invalid arguments.
#[cfg(test)]
pub(in super::super) fn candidate_observation_start_ticks(
    now_ticks: i64,
    epoch_ticks: i64,
    previous: Option<i64>,
) -> i64 {
    let baseline = match previous {
        Some(prev) if prev >= epoch_ticks => prev.min(now_ticks),
        _ => epoch_ticks.min(now_ticks),
    };
    baseline.max(add_seconds_ticks(now_ticks, -60.0))
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_candidate_observation_start(
    now_ticks: i64,
    now_kind: u8,
    epoch_ticks: i64,
    epoch_kind: u8,
    prev_present: u8,
    prev_ticks: i64,
    prev_kind: u8,
    configured: i32,
    kind: *const u16,
    evidence: *const AiItemEvidence,
    out_ticks: *mut i64,
    out_kind: *mut u8,
) -> i32 {
    if out_ticks.is_null() || out_kind.is_null() {
        return -1;
    }
    let k = match text(kind) {
        Some(k) => k,
        None => return -1,
    };
    let ev = match read_ev(evidence) {
        Some(ev) => ev,
        None => return -1,
    };
    let emit = |ticks: i64, kind: u8| {
        *out_ticks = ticks;
        *out_kind = kind;
        0
    };
    if now_kind != KIND_UTC || epoch_kind != KIND_UTC || epoch_ticks > now_ticks {
        return emit(now_ticks, now_kind);
    }
    if prev_present != 0
        && prev_kind == KIND_UTC
        && prev_ticks >= epoch_ticks
        && prev_ticks <= now_ticks
    {
        return emit(prev_ticks, prev_kind);
    }
    let required = candidate_observation_seconds(configured, k, &ev, now_ticks, now_kind);
    if configured != STANDARD_OBSERVATION || required <= 30 {
        return emit(now_ticks, now_kind);
    }
    let available = (now_ticks - epoch_ticks) as f64 / TPS as f64;
    let credit = f64::min(
        f64::min(60.0, (required - 30) as f64),
        f64::max(0.0, available),
    );
    emit(add_seconds_ticks(now_ticks, -credit), now_kind)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_discovery_interval_ticks(
    kind: *const u16,
    last_scan_ms: f64,
) -> i64 {
    let k = match text(kind) {
        Some(k) => k,
        None => return -1,
    };
    let service = is_service(k);
    let task = is_task(k);
    if last_scan_ms < 0.0 || last_scan_ms >= 50.0 || !last_scan_ms.is_finite() {
        return if service {
            120 * TPS
        } else if task {
            180 * TPS
        } else {
            300 * TPS
        };
    }
    if last_scan_ms > 0.0 && last_scan_ms <= 5.0 {
        return if service {
            30 * TPS
        } else if task {
            45 * TPS
        } else {
            300 * TPS
        };
    }
    if service {
        60 * TPS
    } else if task {
        90 * TPS
    } else {
        300 * TPS
    }
}

// ---------------------------------------------------------------------------
// Window status (codes mapped to exact display text by the C# facade)
// ---------------------------------------------------------------------------

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_window_status(
    enabled: u8,
    background_workload: u8,
    quiet_cpu_comparable: u8,
    smoothness_allowed: u8,
    decision_allowed: u8,
    pending_aba: u8,
    stable_pressure: u8,
    telemetry_fresh: u8,
    recovery_pending: u8,
    real_idle: u8,
    engine_reason: *const u16,
) -> i32 {
    let reason = match text(engine_reason) {
        Some(r) => r,
        None => return -1,
    };
    if enabled == 0 {
        return 0;
    }
    if recovery_pending != 0 {
        return 1;
    }
    if pending_aba != 0 {
        return 2;
    }
    if telemetry_fresh == 0 {
        return 3;
    }
    if background_workload == 0 {
        return 4;
    }
    if quiet_cpu_comparable == 0 {
        return 5;
    }
    if smoothness_allowed == 0 {
        return 6;
    }
    if real_idle == 0 {
        return 7;
    }
    if decision_allowed == 0 {
        if eq_units_str(reason, "another experiment active") {
            return 8;
        }
        if eq_units_str(reason, "stale decision context")
            || eq_units_str(reason, "invalid decision metadata")
            || eq_units_str(reason, "invalid system telemetry")
        {
            return 9;
        }
        if eq_units_str(reason, "current AI self telemetry unavailable") {
            return 10;
        }
        return 11;
    }
    if stable_pressure == 0 {
        return 12;
    }
    13
}

// ---------------------------------------------------------------------------
// Quiet epoch and observation credit
// ---------------------------------------------------------------------------

pub(super) fn quiet_epoch_inputs_valid(
    ticks: *const i64,
    kinds: *const u8,
    loads: *const f64,
    count: u32,
) -> bool {
    if count > MAX_ITEMS {
        return false;
    }
    count == 0 || (!ticks.is_null() && !kinds.is_null() && !loads.is_null())
}

pub(super) fn quiet_epoch_preconditions_valid(
    prev_present: u8,
    prev_ticks: i64,
    prev_kind: u8,
    earliest: i64,
    earliest_kind: u8,
    count: u32,
    now_ticks: i64,
) -> bool {
    earliest_kind == KIND_UTC
        && prev_present != 0
        && prev_kind == KIND_UTC
        && prev_ticks <= now_ticks
        && earliest <= now_ticks
        && earliest >= prev_ticks
        && (count != 1 || earliest != now_ticks)
}

pub(super) fn quiet_epoch_sample_valid(t: i64, kind: u8, load: f64, now_ticks: i64) -> bool {
    load.is_finite() && (0.0..=MAX_QUIET_LOAD).contains(&load) && kind == KIND_UTC && t <= now_ticks
}

pub(super) fn quiet_epoch_series_valid(ticks: &[i64], kinds: &[u8], loads: &[f64], now_ticks: i64) -> bool {
    let mut preceding = ticks[0];
    for (i, ((&t, &kind), &load)) in ticks.iter().zip(kinds).zip(loads).enumerate() {
        if !quiet_epoch_sample_valid(t, kind, load, now_ticks) {
            return false;
        }
        if i > 0 && !(MIN_SAMPLE_GAP..=MAX_SAMPLE_GAP).contains(&(t - preceding)) {
            return false;
        }
        preceding = t;
    }
    true
}
