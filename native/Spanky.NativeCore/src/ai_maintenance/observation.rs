use super::evidence::{is_service, is_task, read_ev, text, AiItemEvidence, Ev};
use super::policy::has_recent_proven_benefit;
use super::*;
use crate::net_semantics::{add_seconds_ticks, eq_units_str, ordinal_eq_units};

pub(super) fn observation_seconds(configured: i32, kind: &[u16]) -> i32 {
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

pub(super) fn candidate_observation_seconds(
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
pub(super) fn candidate_observation_start_ticks(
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

fn quiet_epoch_inputs_valid(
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

fn quiet_epoch_preconditions_valid(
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

fn quiet_epoch_sample_valid(t: i64, kind: u8, load: f64, now_ticks: i64) -> bool {
    load.is_finite() && (0.0..=MAX_QUIET_LOAD).contains(&load) && kind == KIND_UTC && t <= now_ticks
}

fn quiet_epoch_series_valid(ticks: &[i64], kinds: &[u8], loads: &[f64], now_ticks: i64) -> bool {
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

unsafe fn quiet_epoch_now(
    out_ticks: *mut i64,
    out_kind: *mut u8,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    *out_ticks = now_ticks;
    *out_kind = now_kind;
    1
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
    if !quiet_epoch_inputs_valid(ticks, kinds, loads, count) {
        return -1;
    }
    if comparable == 0 || count == 0 || now_kind != KIND_UTC {
        return 0;
    }
    let earliest = *ticks;
    if !quiet_epoch_preconditions_valid(
        prev_present,
        prev_ticks,
        prev_kind,
        earliest,
        *kinds,
        count,
        now_ticks,
    ) {
        return quiet_epoch_now(out_ticks, out_kind, now_ticks, now_kind);
    }
    let n = count as usize;
    let series_ticks = std::slice::from_raw_parts(ticks, n);
    let series_kinds = std::slice::from_raw_parts(kinds, n);
    let series_loads = std::slice::from_raw_parts(loads, n);
    if !quiet_epoch_series_valid(series_ticks, series_kinds, series_loads, now_ticks) {
        return quiet_epoch_now(out_ticks, out_kind, now_ticks, now_kind);
    }
    if now_ticks - series_ticks[n - 1] > MAX_SAMPLE_GAP {
        return quiet_epoch_now(out_ticks, out_kind, now_ticks, now_kind);
    }
    *out_ticks = prev_ticks;
    *out_kind = prev_kind;
    2
}

struct QuietAppendOutputs {
    action: *mut i32,
    present: *mut u8,
    ticks: *mut i64,
    kind: *mut u8,
}

struct QuietAppendRequest {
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
}

fn quiet_append_outputs_valid(out: &QuietAppendOutputs) -> bool {
    let ptrs: [*const (); 4] = [
        out.action as *const (),
        out.present as *const (),
        out.ticks as *const (),
        out.kind as *const (),
    ];
    let aligned = [
        out.action.is_aligned(),
        out.present.is_aligned(),
        out.ticks.is_aligned(),
        out.kind.is_aligned(),
    ];
    ptrs.iter().all(|slot| !slot.is_null()) && aligned.iter().all(|slot| *slot)
}

fn quiet_append_inputs_valid(req: &QuietAppendRequest) -> bool {
    if req.count > 4 {
        return false;
    }
    if req.count == 0 {
        return true;
    }
    let ptrs: [*const (); 3] = [
        req.ticks as *const (),
        req.kinds as *const (),
        req.loads as *const (),
    ];
    let aligned = [
        req.ticks.is_aligned(),
        req.kinds.is_aligned(),
        req.loads.is_aligned(),
    ];
    ptrs.iter().all(|slot| !slot.is_null()) && aligned.iter().all(|slot| *slot)
}

unsafe fn quiet_append_reset(out: &QuietAppendOutputs) {
    out.action.write(-1);
    out.present.write(0);
    out.ticks.write(0);
    out.kind.write(0);
}

unsafe fn quiet_append_decision(req: &QuietAppendRequest) -> i32 {
    let action = crate::ai_decision::spanky_ai_quiet_append_decision(
        req.ticks,
        req.kinds,
        req.loads,
        req.count,
        req.comparable,
        req.now_ticks,
        req.now_kind,
        req.new_load,
    );
    if (0..=3).contains(&action) {
        action
    } else {
        -1
    }
}

fn quiet_append_window(action: i32, count: u32) -> (u32, u32) {
    if action == 3 {
        return (0, 1);
    }
    if count == 4 {
        return (1, 4);
    }
    (0, count + 1)
}

unsafe fn quiet_append_epoch(
    req: &QuietAppendRequest,
    action: i32,
    out_ticks: *mut i64,
    out_kind: *mut u8,
) -> i32 {
    if action == 1 {
        return spanky_ai_next_quiet_epoch_start(
            req.prev_present,
            req.prev_ticks,
            req.prev_kind,
            req.ticks,
            req.kinds,
            req.loads,
            req.count,
            req.comparable,
            req.now_ticks,
            req.now_kind,
            out_ticks,
            out_kind,
        );
    }
    let mut next_ticks = [0i64; 4];
    let mut next_kinds = [0u8; 4];
    let mut next_loads = [0.0f64; 4];
    let (start, next_count) = quiet_append_window(action, req.count);
    if action == 2 {
        for i in start..req.count {
            let target = (i - start) as usize;
            next_ticks[target] = *req.ticks.add(i as usize);
            next_kinds[target] = *req.kinds.add(i as usize);
            next_loads[target] = *req.loads.add(i as usize);
        }
    }
    let last = (next_count - 1) as usize;
    next_ticks[last] = req.now_ticks;
    next_kinds[last] = req.now_kind;
    next_loads[last] = req.new_load;
    spanky_ai_next_quiet_epoch_start(
        req.prev_present,
        req.prev_ticks,
        req.prev_kind,
        next_ticks.as_ptr(),
        next_kinds.as_ptr(),
        next_loads.as_ptr(),
        next_count,
        req.comparable,
        req.now_ticks,
        req.now_kind,
        out_ticks,
        out_kind,
    )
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
    let out = QuietAppendOutputs {
        action: out_action,
        present: out_epoch_present,
        ticks: out_epoch_ticks,
        kind: out_epoch_kind,
    };
    let req = QuietAppendRequest {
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
        new_load,
    };
    if !quiet_append_outputs_valid(&out) || !quiet_append_inputs_valid(&req) {
        return -1;
    }
    quiet_append_reset(&out);
    let action = quiet_append_decision(&req);
    if action < 0 {
        return -1;
    }
    out.action.write(action);
    if action == 0 {
        return 0;
    }
    let epoch = quiet_append_epoch(&req, action, out.ticks, out.kind);
    if epoch < 0 {
        return -1;
    }
    out.present.write(u8::from(epoch != 0));
    0
}
