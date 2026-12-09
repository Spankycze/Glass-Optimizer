use super::evidence::{is_service, is_task, read_ev, text, AiItemEvidence, Ev};
use super::policy::has_recent_proven_benefit;
use super::*;
use crate::net_semantics::{add_seconds_ticks, eq_units_str, ordinal_eq_units};

fn observation_seconds(configured: i32, kind: &[u16]) -> i32 {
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

fn candidate_observation_seconds(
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

/// The flags that each close the window on their own, with the status they
/// report; the first closed gate is the answer, in this order.
fn closed_gate_status(
    recovery_pending: u8,
    pending_aba: u8,
    telemetry_fresh: u8,
    background_workload: u8,
    quiet_cpu_comparable: u8,
    smoothness_allowed: u8,
    real_idle: u8,
) -> Option<i32> {
    let gates = [
        (recovery_pending != 0, 1),
        (pending_aba != 0, 2),
        (telemetry_fresh == 0, 3),
        (background_workload == 0, 4),
        (quiet_cpu_comparable == 0, 5),
        (smoothness_allowed == 0, 6),
        (real_idle == 0, 7),
    ];
    gates
        .iter()
        .find(|(closed, _)| *closed)
        .map(|&(_, status)| status)
}

/// The engine reasons that name the status they report; every other reason is
/// the generic refusal.
const DECISION_DENIED_STATUS: [(&str, i32); 5] = [
    ("another experiment active", 8),
    ("stale decision context", 9),
    ("invalid decision metadata", 9),
    ("invalid system telemetry", 9),
    ("current AI self telemetry unavailable", 10),
];

fn decision_denied_status(reason: &[u16]) -> i32 {
    DECISION_DENIED_STATUS
        .iter()
        .find(|(text, _)| eq_units_str(reason, text))
        .map_or(11, |&(_, status)| status)
}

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
    if let Some(status) = closed_gate_status(
        recovery_pending,
        pending_aba,
        telemetry_fresh,
        background_workload,
        quiet_cpu_comparable,
        smoothness_allowed,
        real_idle,
    ) {
        return status;
    }
    if decision_allowed == 0 {
        return decision_denied_status(reason);
    }
    if stable_pressure == 0 {
        return 12;
    }
    13
}

/// 0 = null, 1 = nowUtc, 2 = previousStartUtc, -1 invalid arguments.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_next_quiet_epoch_start(
    prev_present: u8,
    prev_ticks: i64,
    prev_kind: u8,
    ticks: *const i64,
    kinds: *const u8,
    loads: *const f64,
    count: u32,
    comparable: u8,
    now_ticks: i64,
    now_kind: u8,
    out_ticks: *mut i64,
    out_kind: *mut u8,
) -> i32 {
    if out_ticks.is_null() || out_kind.is_null() {
        return -1;
    }
    if count > MAX_ITEMS || (count > 0 && (ticks.is_null() || kinds.is_null() || loads.is_null())) {
        return -1;
    }
    if comparable == 0 || count == 0 || now_kind != KIND_UTC {
        return 0;
    }
    let earliest = *ticks;
    let earliest_kind = *kinds;
    let now = || {
        *out_ticks = now_ticks;
        *out_kind = now_kind;
        1
    };
    if earliest_kind != KIND_UTC
        || (prev_present != 0 && prev_kind != KIND_UTC)
        || prev_present == 0
        || prev_ticks > now_ticks
        || earliest > now_ticks
        || earliest < prev_ticks
        || (count == 1 && earliest == now_ticks)
    {
        return now();
    }
    let n = count as usize;
    let ticks = std::slice::from_raw_parts(ticks, n);
    let kinds = std::slice::from_raw_parts(kinds, n);
    let loads = std::slice::from_raw_parts(loads, n);
    let mut preceding = earliest;
    for i in 0..n {
        let load = loads[i];
        let t = ticks[i];
        let gap_ok = if i == 0 {
            !(t < preceding)
        } else {
            let gap = t - preceding;
            (MIN_SAMPLE_GAP..=MAX_SAMPLE_GAP).contains(&gap)
        };
        if !load.is_finite()
            || !(0.0..=MAX_QUIET_LOAD).contains(&load)
            || kinds[i] != KIND_UTC
            || t > now_ticks
            || !gap_ok
        {
            return now();
        }
        preceding = t;
    }
    if now_ticks - preceding > MAX_SAMPLE_GAP {
        return now();
    }
    *out_ticks = prev_ticks;
    *out_kind = prev_kind;
    2
}

/// Combines the four-slot quiet append and epoch decisions; callers must provide readable arrays and writable, aligned outputs.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_quiet_sample_and_next_epoch(
    prev_present: u8,
    prev_ticks: i64,
    prev_kind: u8,
    ticks: *const i64,
    kinds: *const u8,
    loads: *const f64,
    count: u32,
    comparable: u8,
    now_ticks: i64,
    now_kind: u8,
    new_load: f64,
    out_action: *mut i32,
    out_epoch_present: *mut u8,
    out_epoch_ticks: *mut i64,
    out_epoch_kind: *mut u8,
) -> i32 {
    if out_action.is_null()
        || out_epoch_present.is_null()
        || out_epoch_ticks.is_null()
        || out_epoch_kind.is_null()
        || !out_action.is_aligned()
        || !out_epoch_present.is_aligned()
        || !out_epoch_ticks.is_aligned()
        || !out_epoch_kind.is_aligned()
        || count > 4
        || (count > 0
            && (ticks.is_null()
                || kinds.is_null()
                || loads.is_null()
                || !ticks.is_aligned()
                || !kinds.is_aligned()
                || !loads.is_aligned()))
    {
        return -1;
    }

    // SAFETY: All output pointers were checked for non-null and alignment.
    unsafe {
        out_action.write(-1);
        out_epoch_present.write(0);
        out_epoch_ticks.write(0);
        out_epoch_kind.write(0);
    }

    let action = crate::ai_decision::spanky_ai_quiet_append_decision(
        ticks, kinds, loads, count, comparable, now_ticks, now_kind, new_load,
    );
    if !(0..=3).contains(&action) {
        return -1;
    }
    // SAFETY: The output pointer was checked for non-null and alignment.
    unsafe { out_action.write(action) };
    if action == 0 {
        return 0;
    }

    let epoch = if action == 1 {
        spanky_ai_next_quiet_epoch_start(
            prev_present,
            prev_ticks,
            prev_kind,
            ticks,
            kinds,
            loads,
            count,
            comparable,
            now_ticks,
            now_kind,
            out_epoch_ticks,
            out_epoch_kind,
        )
    } else {
        let mut next_ticks = [0i64; 4];
        let mut next_kinds = [0u8; 4];
        let mut next_loads = [0.0f64; 4];
        let (start, next_count) = if action == 3 {
            (0, 1)
        } else if count == 4 {
            (1, 4)
        } else {
            (0, count + 1)
        };
        if action == 2 {
            // SAFETY: count is at most four and all non-empty input arrays were checked for non-null.
            for i in start..count {
                let target = (i - start) as usize;
                next_ticks[target] = *ticks.add(i as usize);
                next_kinds[target] = *kinds.add(i as usize);
                next_loads[target] = *loads.add(i as usize);
            }
        }
        let last = (next_count - 1) as usize;
        next_ticks[last] = now_ticks;
        next_kinds[last] = now_kind;
        next_loads[last] = new_load;
        spanky_ai_next_quiet_epoch_start(
            prev_present,
            prev_ticks,
            prev_kind,
            next_ticks.as_ptr(),
            next_kinds.as_ptr(),
            next_loads.as_ptr(),
            next_count,
            comparable,
            now_ticks,
            now_kind,
            out_epoch_ticks,
            out_epoch_kind,
        )
    };
    if epoch < 0 {
        return -1;
    }
    // SAFETY: The output pointer was checked for non-null and alignment.
    unsafe { out_epoch_present.write(u8::from(epoch != 0)) };
    0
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
