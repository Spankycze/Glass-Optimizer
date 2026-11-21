//! AI maintenance/opportunity policy core (NativeCore-only, fail-closed).
//!
//! Pure decision logic ported 1:1 from the managed maintenance policy layer.
//! Journal/dictionary data access stays in the C# facade; every ranking,
//! admission, cooldown and classification decision lives here. DateTime
//! values cross the ABI as (ticks, kind); kind 255 means a null nullable.
//! Reason/status strings are stable codes mapped back to text by C#.

use crate::net_semantics::{
    add_seconds_ticks, cs_trim, is_cs_whitespace_str, is_letter_or_digit, ordinal_contains,
    ordinal_eq, ordinal_starts_with, read_utf16_capped, round_digits,
};

const TPS: i64 = 10_000_000;
const MAX_ITEMS: u32 = 4096;
const MAX_TEXT_UNITS: usize = 4096;
const KIND_NULL: u8 = 255;
const KIND_UTC: u8 = 1;

const MAX_QUIET_LOAD: f64 = 5.0;
const MIN_SAMPLE_GAP: i64 = 20 * TPS;
const MAX_SAMPLE_GAP: i64 = 300 * TPS;
const PROVEN_LIFETIME: i64 = 7 * 24 * 3600 * TPS;
const RECENT_USE_WINDOW: i64 = 24 * 3600 * TPS;
const MIN_PROVEN_BENEFIT: f64 = 0.20;
const STANDARD_OBSERVATION: i32 = 180;
const REQUIRED_PHASE_SAMPLES: i32 = 3;
const MAX_PHASE_SPREAD: f64 = 64.0;
const MAX_BASELINE_DRIFT: f64 = 128.0;
const MIN_OBSERVED_DIFF: f64 = 128.0;
const MIN_CONFIRMED_REGRESSION: f64 = 256.0;
const MAX_HISTORICAL_RAM: f64 = 16_777_216.0;
const OBS_SAMPLE_INTERVAL: i64 = 10 * 60 * TPS;
const OBS_MAX_GAP: i64 = 30 * 60 * TPS;
const OBS_LONG_WINDOW: i64 = 6 * 3600 * TPS;
const PROBE_MIN_INTERVAL: i64 = 2 * 60 * TPS;

const USAGE_UNKNOWN: i32 = 0;
const USAGE_IN_USE: i32 = 1;
const USAGE_CANDIDATE: i32 = 2;

// AiRuntimeBlockedSummaryPolicy.Category
const CAT_NONE: i32 = 0;
const CAT_UNAVAILABLE: i32 = 1;
const CAT_UNREADABLE: i32 = 2;
const CAT_PROTECTED: i32 = 3;
const CAT_OTHER: i32 = 4;

/// Per-item journal evidence. Field order/layout must match the C#
/// AiItemEvidence struct exactly (repr(C) / LayoutKind.Sequential).
#[repr(C)]
pub struct AiItemEvidence {
    pub kind: *const u16,
    pub id: *const u16,
    pub blocked_reason: *const u16,
    pub last_action: *const u16,
    pub pending_mutation: *const u16,
    pub benefit_abs: f64,
    pub benefit_percent: f64,
    pub ram_mib: f64,
    pub proof_ticks: i64,
    pub cooldown_ticks: i64,
    pub feat_use_ticks: i64,
    pub feat_obs_ticks: i64,
    pub proof_kind: u8,
    pub cooldown_kind: u8,
    pub feat_use_kind: u8,
    pub feat_obs_kind: u8,
    pub managed: u8,
    pub sleeping: u8,
    pub performance_verified: u8,
    pub present: u8,
    pub feature_usage: i32,
    pub rollbacks: i32,
    pub failed_trials: i32,
    pub verification_samples: i32,
    pub feature_observation_samples: i32,
}

struct Ev {
    kind: String,
    id: String,
    blocked: String,
    last_action: String,
    pending: String,
    benefit_abs: f64,
    benefit_percent: f64,
    ram: Option<f64>,
    proof: Option<(i64, u8)>,
    cooldown: Option<(i64, u8)>,
    feat_use: Option<(i64, u8)>,
    feat_obs: Option<(i64, u8)>,
    managed: bool,
    sleeping: bool,
    perf_verified: bool,
    usage: i32,
    rollbacks: i32,
    failed: i32,
    verif_samples: i32,
    feat_samples: i32,
}

/// Null text pointers mean an absent/empty journal string (null-safe managed
/// comparisons treat null as whitespace/empty). Over-long buffers fail closed.
unsafe fn text(ptr: *const u16) -> Option<String> {
    if ptr.is_null() {
        return Some(String::new());
    }
    read_utf16_capped(ptr, MAX_TEXT_UNITS)
}

fn nullable_dt(ticks: i64, kind: u8) -> Option<(i64, u8)> {
    if kind == KIND_NULL {
        None
    } else {
        Some((ticks, kind))
    }
}

unsafe fn read_ev(ptr: *const AiItemEvidence) -> Option<Ev> {
    if ptr.is_null() {
        return None;
    }
    let e = &*ptr;
    Some(Ev {
        kind: text(e.kind)?,
        id: text(e.id)?,
        blocked: text(e.blocked_reason)?,
        last_action: text(e.last_action)?,
        pending: text(e.pending_mutation)?,
        benefit_abs: e.benefit_abs,
        benefit_percent: e.benefit_percent,
        ram: if e.ram_mib.is_nan() {
            None
        } else {
            Some(e.ram_mib)
        },
        proof: nullable_dt(e.proof_ticks, e.proof_kind),
        cooldown: nullable_dt(e.cooldown_ticks, e.cooldown_kind),
        feat_use: nullable_dt(e.feat_use_ticks, e.feat_use_kind),
        feat_obs: nullable_dt(e.feat_obs_ticks, e.feat_obs_kind),
        managed: e.managed != 0,
        sleeping: e.sleeping != 0,
        perf_verified: e.performance_verified != 0,
        usage: e.feature_usage,
        rollbacks: e.rollbacks,
        failed: e.failed_trials,
        verif_samples: e.verification_samples,
        feat_samples: e.feature_observation_samples,
    })
}

fn is_service(kind: &str) -> bool {
    ordinal_eq(kind, "service")
}

fn is_task(kind: &str) -> bool {
    ordinal_eq(kind, "task")
}

fn exact_prefix(s: &str, prefix: &str) -> bool {
    let mut ip = prefix.encode_utf16();
    let mut is = s.encode_utf16();
    loop {
        match ip.next() {
            None => return true,
            Some(p) => match is.next() {
                Some(c) if c == p => {}
                _ => return false,
            },
        }
    }
}

fn valid_cpu_load(v: f64) -> bool {
    v.is_finite() && (0.0..=100.0).contains(&v)
}

fn smoothness_fresh(
    updated_ticks: i64,
    updated_kind: u8,
    now_ticks: i64,
    now_kind: u8,
    limit: i64,
) -> bool {
    updated_kind == KIND_UTC
        && now_kind == KIND_UTC
        && updated_ticks != 0
        && limit >= 0
        && now_ticks >= updated_ticks
        && now_ticks - updated_ticks <= limit
}

// ---------------------------------------------------------------------------
// Shared proof predicates
// ---------------------------------------------------------------------------

fn credible_cpu_proof(abs: f64, percent: f64) -> bool {
    abs.is_finite()
        && abs > 0.0
        && abs <= MAX_QUIET_LOAD
        && percent.is_finite()
        && (0.0..=100.0).contains(&percent)
}

fn credible_ram(ram: Option<f64>) -> bool {
    match ram {
        Some(v) => v.is_finite() && (MIN_OBSERVED_DIFF..=MAX_HISTORICAL_RAM).contains(&v),
        None => false,
    }
}

fn has_recent_demand(ev: &Ev, now_ticks: i64, now_kind: u8) -> bool {
    if now_kind != KIND_UTC {
        return true;
    }
    if let Some((used, kind)) = ev.feat_use {
        if kind != KIND_UTC || used > now_ticks || now_ticks - used <= RECENT_USE_WINDOW {
            return true;
        }
    }
    if ev.usage != USAGE_IN_USE {
        return false;
    }
    match ev.feat_obs {
        None => true,
        Some((observed, kind)) => {
            kind != KIND_UTC || observed > now_ticks || now_ticks - observed <= RECENT_USE_WINDOW
        }
    }
}

fn has_recent_proven_benefit(ev: &Ev, now_ticks: i64, now_kind: u8) -> bool {
    if !(is_service(&ev.kind) || is_task(&ev.kind)) || ev.managed || ev.sleeping {
        return false;
    }
    if now_kind != KIND_UTC {
        return false;
    }
    let proof_ok = matches!(
        ev.proof,
        Some((ticks, KIND_UTC)) if ticks <= now_ticks && now_ticks - ticks <= PROVEN_LIFETIME
    );
    if !proof_ok {
        return false;
    }
    if !(0..2).contains(&ev.rollbacks) || ev.failed != 0 || is_cs_whitespace_str(&ev.id) {
        return false;
    }
    if !credible_cpu_proof(ev.benefit_abs, ev.benefit_percent)
        || ev.benefit_abs < MIN_PROVEN_BENEFIT
    {
        return false;
    }
    if classify_blocked(&ev.blocked) != CAT_NONE {
        return false;
    }
    if let Some((until, kind)) = ev.cooldown {
        if kind != KIND_UTC || until > now_ticks {
            return false;
        }
    }
    !is_service(&ev.kind) || !has_recent_demand(ev, now_ticks, now_kind)
}

// ---------------------------------------------------------------------------
// Blocked-reason classification
// ---------------------------------------------------------------------------

fn requires_manual_recovery(reason: &str) -> bool {
    !is_cs_whitespace_str(reason)
        && (ordinal_contains(reason, "ruční obnova nutná")
            || ordinal_contains(reason, "manual recovery required"))
}

fn classify_blocked(reason: &str) -> i32 {
    if is_cs_whitespace_str(reason) {
        return CAT_NONE;
    }
    let t = cs_trim(reason);
    if ordinal_eq(t, "not installed") {
        return CAT_UNAVAILABLE;
    }
    if ordinal_eq(t, "not installed/unreadable")
        || ordinal_eq(t, "task status unreadable")
        || ordinal_eq(t, "service status unreadable")
    {
        return CAT_UNREADABLE;
    }
    let prefix = "AI learned protection";
    let t_units: Vec<u16> = t.encode_utf16().collect();
    let learned = ordinal_starts_with(t, prefix)
        && (t_units.len() == prefix.len() || !is_letter_or_digit(t_units[prefix.len()]));
    let active_task_prefix = "task is active or scheduled:";
    let active_task = ordinal_starts_with(t, active_task_prefix) && {
        let rest = String::from_utf16_lossy(&t_units[active_task_prefix.len()..]);
        !is_cs_whitespace_str(&rest)
    };
    if requires_manual_recovery(reason)
        || ordinal_eq(t, "critical denylist")
        || learned
        || ordinal_contains(t, "opakovaně obnoveno systémem")
        || ordinal_eq(t, "running dependent service")
        || ordinal_eq(t, "service nelze bezpečně zastavit")
        || ordinal_eq(t, "confirmed recent device use; service trial deferred")
        || active_task
    {
        return CAT_PROTECTED;
    }
    CAT_OTHER
}

fn is_passive_observation(ev: &Ev) -> bool {
    ev.feat_samples > 0
        && !ev.managed
        && !ev.sleeping
        && ev.rollbacks == 0
        && ev.verif_samples == 0
        && is_service(&ev.kind)
        && ordinal_eq(&ev.last_action, "none")
        && exact_prefix(&ev.blocked, "Sledování [")
}

fn counts_as_blocked(ev: &Ev) -> bool {
    if is_cs_whitespace_str(&ev.blocked) {
        return false;
    }
    if is_passive_observation(ev) {
        return false;
    }
    let cat = classify_blocked(&ev.blocked);
    cat == CAT_PROTECTED || cat == CAT_OTHER || ev.managed || ev.sleeping
}

// ---------------------------------------------------------------------------
// Observation durations and discovery cadence
// ---------------------------------------------------------------------------

fn observation_seconds(configured: i32, kind: &str) -> i32 {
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
    kind: &str,
    ev: &Ev,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    let usual = observation_seconds(configured, kind);
    if configured != STANDARD_OBSERVATION
        || !ordinal_eq(kind, &ev.kind)
        || !has_recent_proven_benefit(ev, now_ticks, now_kind)
    {
        return usual;
    }
    let proof_ticks = ev.proof.expect("proven benefit establishes a UTC proof").0;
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
        Some(k) => observation_seconds(configured, &k),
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
    candidate_observation_seconds(configured, &k, &ev, now_ticks, now_kind)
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
    let service = is_service(&k);
    let task = is_task(&k);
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
        if reason == "another experiment active" {
            return 8;
        }
        if reason == "stale decision context"
            || reason == "invalid decision metadata"
            || reason == "invalid system telemetry"
        {
            return 9;
        }
        if reason == "current AI self telemetry unavailable" {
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
    let required = candidate_observation_seconds(configured, &k, &ev, now_ticks, now_kind);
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

// ---------------------------------------------------------------------------
// Proven-benefit export and candidate ordering
// ---------------------------------------------------------------------------

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_has_recent_proven_benefit(
    evidence: *const AiItemEvidence,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    match read_ev(evidence) {
        Some(ev) => i32::from(has_recent_proven_benefit(&ev, now_ticks, now_kind)),
        None => -1,
    }
}

fn index_at(cursor: i32, offset: i32, count: i32) -> i32 {
    if count <= 0 {
        return 0;
    }
    let mut start = cursor % count;
    if start < 0 {
        start += count;
    }
    let mut delta = offset % count;
    if delta < 0 {
        delta += count;
    }
    let room = count - start;
    if delta < room {
        start + delta
    } else {
        delta - room
    }
}

fn fill_rotation(order: &mut [i32], cursor: i32) {
    let count = order.len() as i32;
    let mut index = index_at(cursor, 0, count);
    for slot in order.iter_mut() {
        *slot = index;
        index += 1;
        if index == count {
            index = 0;
        }
    }
}

fn rank_unproven_after_failed_trials(
    order: &mut [i32],
    first_unproven: usize,
    ids: &[String],
    evs: &[Option<Ev>],
    kind: &str,
) {
    let count = order.len();
    if count - first_unproven < 2 {
        return;
    }
    let mut failures = vec![0u8; count];
    for offset in first_unproven..count {
        let idx = order[offset] as usize;
        let id = &ids[idx];
        if !is_cs_whitespace_str(id) {
            if let Some(ev) = &evs[idx] {
                if !ev.managed
                    && !ev.sleeping
                    && ordinal_eq(&ev.kind, kind)
                    && ordinal_eq(&ev.id, id)
                {
                    failures[offset] = ev.failed.clamp(0, 3) as u8;
                }
            }
        }
    }
    for i in (first_unproven + 1)..count {
        let current = order[i];
        let f = failures[i];
        let mut j = i;
        while j > first_unproven && failures[j - 1] > f {
            order[j] = order[j - 1];
            failures[j] = failures[j - 1];
            j -= 1;
        }
        order[j] = current;
        failures[j] = f;
    }
}

/// Writes the rotated/ranked candidate order. 0 success, -1 invalid arguments.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_ordered_indices(
    kind: *const u16,
    ids: *const *const u16,
    count: u32,
    rotation_cursor: i32,
    evidence: *const AiItemEvidence,
    now_ticks: i64,
    now_kind: u8,
    out_order: *mut i32,
) -> i32 {
    if count > MAX_ITEMS
        || out_order.is_null()
        || (count > 0 && (ids.is_null() || evidence.is_null()))
    {
        return -1;
    }
    let k = match text(kind) {
        Some(k) => k,
        None => return -1,
    };
    let n = count as usize;
    if n == 0 {
        return 0;
    }
    let out = std::slice::from_raw_parts_mut(out_order, n);
    if n == 1 {
        out[0] = 0;
        return 0;
    }
    let id_ptrs = std::slice::from_raw_parts(ids, n);
    let ev_ptrs = std::slice::from_raw_parts(evidence, n);
    let mut id_strings = Vec::with_capacity(n);
    for &p in id_ptrs {
        match text(p) {
            Some(s) => id_strings.push(s),
            None => return -1,
        }
    }
    let mut evs: Vec<Option<Ev>> = Vec::with_capacity(n);
    for p in ev_ptrs {
        if p.present == 0 {
            evs.push(None);
        } else {
            match read_ev(p) {
                Some(ev) => evs.push(Some(ev)),
                None => return -1,
            }
        }
    }
    let mut order = vec![0i32; n];
    fill_rotation(&mut order, rotation_cursor);
    let service_kind = is_service(&k);
    if (!service_kind && !is_task(&k)) || now_kind != KIND_UTC {
        out.copy_from_slice(&order);
        return 0;
    }
    let mut approved = vec![false; n];
    let mut first_approved: i32 = -1;
    let mut approved_count = 0u32;
    let mut strongest_cpu = 0.0f64;
    let mut has_failed = false;
    for i in 0..n {
        let id = &id_strings[i];
        if is_cs_whitespace_str(id) {
            continue;
        }
        let ev = match &evs[i] {
            Some(ev) => ev,
            None => continue,
        };
        if !ordinal_eq(&ev.kind, &k) || !ordinal_eq(&ev.id, id) {
            continue;
        }
        if !ev.managed && !ev.sleeping && ev.failed > 0 {
            has_failed = true;
        }
        if !has_recent_proven_benefit(ev, now_ticks, now_kind) {
            continue;
        }
        approved[i] = true;
        approved_count += 1;
        if first_approved < 0 {
            first_approved = i as i32;
        }
        strongest_cpu = f64::max(strongest_cpu, ev.benefit_abs);
    }
    let mut finish = |order: &mut [i32], first_unproven: usize| {
        if has_failed {
            rank_unproven_after_failed_trials(order, first_unproven, &id_strings, &evs, &k);
        }
        out.copy_from_slice(order);
        0
    };
    if first_approved < 0 {
        return finish(&mut order, 0);
    }
    if approved_count == 1 {
        let origin = order[0];
        let single_offset = if first_approved >= origin {
            (first_approved - origin) as usize
        } else {
            n - (origin - first_approved) as usize
        };
        if single_offset > 0 {
            order.swap(0, single_offset);
        }
        return finish(&mut order, 1);
    }
    let mut preferred_offset: i32 = -1;
    let mut best_benefit = 0.0f64;
    let mut best_ram = 0.0f64;
    let mut best_rollbacks = i32::MAX;
    let mut best_age = i64::MAX;
    for (offset, &index) in order.iter().enumerate() {
        let index = index as usize;
        if !approved[index] {
            continue;
        }
        let ev = evs[index].as_ref().expect("approved candidate");
        let cpu = ev.benefit_abs;
        if cpu < strongest_cpu - 0.05 {
            continue;
        }
        let ram = if credible_ram(ev.ram) {
            ev.ram.unwrap_or(0.0)
        } else {
            0.0
        };
        let age = now_ticks - ev.proof.expect("proven benefit establishes a UTC proof").0;
        let more_useful = preferred_offset < 0
            || ev.rollbacks < best_rollbacks
            || (ev.rollbacks == best_rollbacks
                && (age < best_age
                    || (age == best_age
                        && (ram > best_ram || (ram == best_ram && cpu > best_benefit)))));
        if more_useful {
            best_benefit = cpu;
            best_ram = ram;
            best_rollbacks = ev.rollbacks;
            best_age = age;
            preferred_offset = offset as i32;
        }
    }
    if preferred_offset > 0 {
        order.swap(0, preferred_offset as usize);
    }
    finish(&mut order, 1)
}

// ---------------------------------------------------------------------------
// Candidate rotation / failure learning
// ---------------------------------------------------------------------------

#[no_mangle]
pub extern "C" fn spanky_ai_index_at(cursor: i32, offset: i32, count: i32) -> i32 {
    index_at(cursor, offset, count)
}

#[no_mangle]
pub extern "C" fn spanky_ai_next_cursor(cursor: i32, count: i32) -> i32 {
    if count <= 0 {
        return 0;
    }
    let mut normalized = cursor % count;
    if normalized < 0 {
        normalized += count;
    }
    if normalized == count - 1 {
        0
    } else {
        normalized + 1
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_next_failure_count(current: i32) -> i32 {
    if current >= 3 {
        3
    } else {
        current.max(0) + 1
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_retry_cooldown_ticks(failure_count: i32) -> i64 {
    match failure_count {
        ..=1 => 12 * 3600 * TPS,
        2 => 2 * 24 * 3600 * TPS,
        _ => 7 * 24 * 3600 * TPS,
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_rollbacks_after_restore(previous: i32, externally_needed: u8) -> i32 {
    if externally_needed != 0 {
        if previous == i32::MAX {
            i32::MAX
        } else {
            previous.max(0) + 1
        }
    } else {
        previous.max(0)
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_restore_cooldown_ticks(
    rollback_count: i32,
    externally_needed: u8,
) -> i64 {
    if externally_needed == 0 {
        10 * 60 * TPS
    } else if rollback_count >= 2 {
        6 * 3600 * TPS
    } else {
        30 * 60 * TPS
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_should_defer_for_cooldown(
    evidence: *const AiItemEvidence,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    let ev = match read_ev(evidence) {
        Some(ev) => ev,
        None => return -1,
    };
    let defer = !ev.managed
        && is_cs_whitespace_str(&ev.pending)
        && now_kind == KIND_UTC
        && matches!(ev.cooldown, Some((until, KIND_UTC)) if until > now_ticks);
    i32::from(defer)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_is_measured_no_benefit(
    ready: u8,
    accepted: u8,
    reason: *const u16,
) -> i32 {
    let r = match text(reason) {
        Some(r) => r,
        None => return -1,
    };
    let no_benefit = ready != 0
        && accepted == 0
        && (exact_prefix(&r, "No repeatable background-load benefit")
            || exact_prefix(&r, "Candidate did not beat restored reference"));
    i32::from(no_benefit)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_after_restore_evidence(
    externally_needed: u8,
    abs: f64,
    percent: f64,
    ram_present: u8,
    ram: f64,
    proof_present: u8,
    proof_ticks: i64,
    proof_kind: u8,
    out_abs: *mut f64,
    out_percent: *mut f64,
    out_ram_present: *mut u8,
    out_ram: *mut f64,
    out_proof_present: *mut u8,
    out_proof_ticks: *mut i64,
    out_proof_kind: *mut u8,
) -> i32 {
    if out_abs.is_null()
        || out_percent.is_null()
        || out_ram_present.is_null()
        || out_ram.is_null()
        || out_proof_present.is_null()
        || out_proof_ticks.is_null()
        || out_proof_kind.is_null()
    {
        return -1;
    }
    if externally_needed != 0 {
        *out_abs = 0.0;
        *out_percent = 0.0;
        *out_ram_present = 0;
        *out_ram = 0.0;
        *out_proof_present = 0;
        *out_proof_ticks = 0;
        *out_proof_kind = KIND_NULL;
    } else {
        *out_abs = abs;
        *out_percent = percent;
        *out_ram_present = ram_present;
        *out_ram = ram;
        *out_proof_present = proof_present;
        *out_proof_ticks = proof_ticks;
        *out_proof_kind = proof_kind;
    }
    0
}

// ---------------------------------------------------------------------------
// Blocked summary exports
// ---------------------------------------------------------------------------

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_blocked_classify(reason: *const u16) -> i32 {
    match text(reason) {
        Some(r) => classify_blocked(&r),
        None => -1,
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_requires_manual_recovery(reason: *const u16) -> i32 {
    match text(reason) {
        Some(r) => i32::from(requires_manual_recovery(&r)),
        None => -1,
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_is_passive_observation(evidence: *const AiItemEvidence) -> i32 {
    match read_ev(evidence) {
        Some(ev) => i32::from(is_passive_observation(&ev)),
        None => -1,
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_counts_as_blocked(evidence: *const AiItemEvidence) -> i32 {
    match read_ev(evidence) {
        Some(ev) => i32::from(counts_as_blocked(&ev)),
        None => -1,
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_blocked_count(
    evidence: *const AiItemEvidence,
    count: u32,
    out_protected: *mut i32,
    out_unavailable: *mut i32,
    out_other: *mut i32,
    out_observed: *mut i32,
    out_recently_used: *mut i32,
    out_candidates: *mut i32,
    out_unreadable: *mut i32,
) -> i32 {
    if count > MAX_ITEMS
        || (count > 0 && evidence.is_null())
        || out_protected.is_null()
        || out_unavailable.is_null()
        || out_other.is_null()
        || out_observed.is_null()
        || out_recently_used.is_null()
        || out_candidates.is_null()
        || out_unreadable.is_null()
    {
        return -1;
    }
    let mut protected = 0i32;
    let mut unavailable = 0i32;
    let mut other = 0i32;
    let mut observed = 0i32;
    let mut recently_used = 0i32;
    let mut candidates = 0i32;
    let mut unreadable = 0i32;
    for p in std::slice::from_raw_parts(evidence, count as usize) {
        let ev = match read_ev(p) {
            Some(ev) => ev,
            None => return -1,
        };
        if is_passive_observation(&ev) {
            observed += 1;
            if ev.usage == USAGE_IN_USE {
                recently_used += 1;
            } else if ev.usage == USAGE_CANDIDATE {
                candidates += 1;
            }
            continue;
        }
        match classify_blocked(&ev.blocked) {
            CAT_PROTECTED => protected += 1,
            CAT_UNAVAILABLE => unavailable += 1,
            CAT_UNREADABLE => unreadable += 1,
            CAT_OTHER => other += 1,
            _ => {}
        }
    }
    *out_protected = protected;
    *out_unavailable = unavailable;
    *out_other = other;
    *out_observed = observed;
    *out_recently_used = recently_used;
    *out_candidates = candidates;
    *out_unreadable = unreadable;
    0
}

// ---------------------------------------------------------------------------
// Optional feature demand / usage / observation
// ---------------------------------------------------------------------------

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_has_recent_demand(
    evidence: *const AiItemEvidence,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    match read_ev(evidence) {
        Some(ev) => i32::from(has_recent_demand(&ev, now_ticks, now_kind)),
        None => -1,
    }
}

/// 0 success (out_present 0/1), -1 invalid arguments.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_last_confirmed_use(
    prior_present: u8,
    prior_ticks: i64,
    prior_kind: u8,
    current_usage: i32,
    now_ticks: i64,
    now_kind: u8,
    out_present: *mut u8,
    out_ticks: *mut i64,
    out_kind: *mut u8,
) -> i32 {
    if out_present.is_null()
        || out_ticks.is_null()
        || out_kind.is_null()
        || !(0..=2).contains(&current_usage)
    {
        return -1;
    }
    let emit = |present: bool, ticks: i64, kind: u8| {
        *out_present = u8::from(present);
        *out_ticks = ticks;
        *out_kind = kind;
        0
    };
    if now_kind != KIND_UTC {
        return emit(prior_present != 0, prior_ticks, prior_kind);
    }
    if current_usage == USAGE_IN_USE {
        return emit(true, now_ticks, now_kind);
    }
    if prior_present == 0 {
        return emit(false, 0, KIND_NULL);
    }
    if prior_kind != KIND_UTC || prior_ticks > now_ticks {
        return emit(true, prior_ticks, prior_kind);
    }
    if now_ticks - prior_ticks <= RECENT_USE_WINDOW {
        emit(true, prior_ticks, prior_kind)
    } else {
        emit(false, 0, KIND_NULL)
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_effective_usage(
    current_usage: i32,
    last_present: u8,
    last_ticks: i64,
    last_kind: u8,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    let mut present = 0u8;
    let mut ticks = 0i64;
    let mut kind = KIND_NULL;
    if spanky_ai_last_confirmed_use(
        last_present,
        last_ticks,
        last_kind,
        current_usage,
        now_ticks,
        now_kind,
        &mut present,
        &mut ticks,
        &mut kind,
    ) != 0
    {
        return -1;
    }
    if present != 0 {
        USAGE_IN_USE
    } else {
        current_usage
    }
}

#[no_mangle]
pub extern "C" fn spanky_ai_feature_usage_classify(
    installed: u8,
    usage_signal_known: u8,
    currently_in_use: u8,
    has_pending_work: u8,
    background_dependency_present: u8,
) -> i32 {
    if installed == 0 || usage_signal_known == 0 {
        return USAGE_UNKNOWN;
    }
    if currently_in_use != 0 || has_pending_work != 0 || background_dependency_present != 0 {
        return USAGE_IN_USE;
    }
    USAGE_CANDIDATE
}

#[allow(clippy::too_many_arguments)]
fn observation_activated(
    prev_present: u8,
    first_ticks: i64,
    first_kind: u8,
    last_ticks: i64,
    last_kind: u8,
    samples: i32,
    was_running: u8,
    running: u8,
    now_ticks: i64,
    now_kind: u8,
) -> bool {
    running != 0
        && now_kind == KIND_UTC
        && prev_present != 0
        && was_running == 0
        && samples >= 1
        && first_kind == KIND_UTC
        && last_kind == KIND_UTC
        && first_ticks <= last_ticks
        && last_ticks <= now_ticks
        && now_ticks - last_ticks <= OBS_MAX_GAP
}

#[no_mangle]
pub extern "C" fn spanky_ai_observation_was_recently_activated(
    prev_present: u8,
    first_ticks: i64,
    first_kind: u8,
    last_ticks: i64,
    last_kind: u8,
    samples: i32,
    was_running: u8,
    running: u8,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    i32::from(observation_activated(
        prev_present,
        first_ticks,
        first_kind,
        last_ticks,
        last_kind,
        samples,
        was_running,
        running,
        now_ticks,
        now_kind,
    ))
}

#[no_mangle]
pub extern "C" fn spanky_ai_observation_was_recently_started(
    prev_present: u8,
    first_ticks: i64,
    first_kind: u8,
    last_ticks: i64,
    last_kind: u8,
    samples: i32,
    was_running: u8,
    live_status: i32,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    // ServiceControllerStatus.Running = 4, StartPending = 2.
    let live = live_status == 4 || live_status == 2;
    i32::from(
        live && observation_activated(
            prev_present,
            first_ticks,
            first_kind,
            last_ticks,
            last_kind,
            samples,
            was_running,
            1,
            now_ticks,
            now_kind,
        ),
    )
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_observation_next(
    prev_present: u8,
    first_ticks: i64,
    first_kind: u8,
    last_ticks: i64,
    last_kind: u8,
    samples: i32,
    was_running: u8,
    now_ticks: i64,
    now_kind: u8,
    running: u8,
    out_first_ticks: *mut i64,
    out_first_kind: *mut u8,
    out_last_ticks: *mut i64,
    out_last_kind: *mut u8,
    out_samples: *mut i32,
    out_was_running: *mut u8,
) -> i32 {
    if out_first_ticks.is_null()
        || out_first_kind.is_null()
        || out_last_ticks.is_null()
        || out_last_kind.is_null()
        || out_samples.is_null()
        || out_was_running.is_null()
    {
        return -1;
    }
    let valid_prev = prev_present != 0
        && first_kind == KIND_UTC
        && last_kind == KIND_UTC
        && samples >= 1
        && first_ticks <= last_ticks
        && last_ticks <= now_ticks
        && now_ticks - last_ticks <= OBS_MAX_GAP
        && (was_running != 0) == (running != 0);
    if now_kind != KIND_UTC || !valid_prev {
        *out_first_ticks = now_ticks;
        *out_first_kind = now_kind;
        *out_last_ticks = now_ticks;
        *out_last_kind = now_kind;
        *out_samples = 1;
        *out_was_running = running;
        return 0;
    }
    if now_ticks - last_ticks < OBS_SAMPLE_INTERVAL {
        *out_first_ticks = first_ticks;
        *out_first_kind = first_kind;
        *out_last_ticks = last_ticks;
        *out_last_kind = last_kind;
        *out_samples = samples;
        *out_was_running = was_running;
        return 0;
    }
    *out_first_ticks = first_ticks;
    *out_first_kind = first_kind;
    *out_last_ticks = now_ticks;
    *out_last_kind = now_kind;
    *out_samples = samples.wrapping_add(1).min(1_000_000);
    *out_was_running = running;
    0
}

#[no_mangle]
pub extern "C" fn spanky_ai_has_long_stopped_observation(
    first_ticks: i64,
    first_kind: u8,
    last_ticks: i64,
    last_kind: u8,
    samples: i32,
    was_running: u8,
    now_ticks: i64,
) -> i32 {
    let long = was_running == 0
        && samples >= 6
        && first_kind == KIND_UTC
        && last_kind == KIND_UTC
        && first_ticks <= last_ticks
        && last_ticks <= now_ticks
        && now_ticks - last_ticks <= OBS_MAX_GAP
        && last_ticks - first_ticks >= OBS_LONG_WINDOW;
    i32::from(long)
}

#[no_mangle]
pub extern "C" fn spanky_ai_probe_due(
    last_present: u8,
    last_ticks: i64,
    last_kind: u8,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    if now_kind != KIND_UTC {
        return 0;
    }
    if last_present == 0 || last_kind != KIND_UTC || last_ticks > now_ticks {
        return 1;
    }
    i32::from(now_ticks - last_ticks >= PROBE_MIN_INTERVAL)
}

#[no_mangle]
pub extern "C" fn spanky_ai_probe_must_refresh(
    device_probe_due: u8,
    prev_present: u8,
    prev_first_ticks: i64,
    prev_last_ticks: i64,
    prev_samples: i32,
    prev_was_running: u8,
    next_first_ticks: i64,
    next_last_ticks: i64,
    next_samples: i32,
    next_was_running: u8,
) -> i32 {
    if device_probe_due != 0 {
        return 1;
    }
    if prev_present == 0 {
        return 1;
    }
    // Record-struct equality compares DateTime ticks only (Kind is ignored).
    let different = prev_first_ticks != next_first_ticks
        || prev_last_ticks != next_last_ticks
        || prev_samples != next_samples
        || (prev_was_running != 0) != (next_was_running != 0);
    i32::from(different)
}

// ---------------------------------------------------------------------------
// Passive physical-memory A/B/A evidence
// ---------------------------------------------------------------------------

#[no_mangle]
pub extern "C" fn spanky_ai_credible_ram_benefit(present: u8, value: f64) -> i32 {
    i32::from(present != 0 && credible_ram(Some(value)))
}

fn sample_mean_consistent(mean: f64, count: i32, minimum: f64, maximum: f64) -> bool {
    count >= 2
        && mean.is_finite()
        && minimum.is_finite()
        && maximum.is_finite()
        && minimum > 0.0
        && maximum >= minimum
        && mean >= (maximum + (count as f64 - 1.0) * minimum) / count as f64 - 0.000001
        && mean <= (minimum + (count as f64 - 1.0) * maximum) / count as f64 + 0.000001
}

#[no_mangle]
pub extern "C" fn spanky_ai_sample_mean_consistent(
    mean: f64,
    count: i32,
    minimum: f64,
    maximum: f64,
) -> i32 {
    i32::from(sample_mean_consistent(mean, count, minimum, maximum))
}

fn ram_value_valid(v: f64) -> bool {
    v.is_finite() && v > 0.0 && v <= MAX_HISTORICAL_RAM
}

fn ram_range_valid(min_present: u8, min: f64, max_present: u8, max: f64) -> bool {
    min_present != 0
        && max_present != 0
        && ram_value_valid(min)
        && ram_value_valid(max)
        && min <= max
}

struct RamPhase {
    count: i32,
    total: f64,
    min_present: u8,
    min: f64,
    max_present: u8,
    max: f64,
}

fn ram_gates(
    baseline_present: u8,
    baseline: f64,
    candidate: &RamPhase,
    reference: &RamPhase,
) -> Result<(f64, f64), ()> {
    if baseline_present == 0
        || !ram_value_valid(baseline)
        || candidate.count != REQUIRED_PHASE_SAMPLES
        || reference.count != REQUIRED_PHASE_SAMPLES
        || !ram_value_valid(candidate.total)
        || !ram_value_valid(reference.total)
        || !ram_range_valid(
            candidate.min_present,
            candidate.min,
            candidate.max_present,
            candidate.max,
        )
        || !ram_range_valid(
            reference.min_present,
            reference.min,
            reference.max_present,
            reference.max,
        )
    {
        return Err(());
    }
    let cand = candidate.total / candidate.count as f64;
    let refr = reference.total / reference.count as f64;
    Ok((cand, refr))
}

/// 0 success; out_reason maps to the fixed managed reason strings.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_passive_ram_evaluate(
    baseline_present: u8,
    baseline: f64,
    cand_count: i32,
    cand_total: f64,
    cand_min_present: u8,
    cand_min: f64,
    cand_max_present: u8,
    cand_max: f64,
    ref_count: i32,
    ref_total: f64,
    ref_min_present: u8,
    ref_min: f64,
    ref_max_present: u8,
    ref_max: f64,
    out_confirmed: *mut u8,
    out_benefit: *mut f64,
    out_reason: *mut i32,
) -> i32 {
    if out_confirmed.is_null() || out_benefit.is_null() || out_reason.is_null() {
        return -1;
    }
    let candidate = RamPhase {
        count: cand_count,
        total: cand_total,
        min_present: cand_min_present,
        min: cand_min,
        max_present: cand_max_present,
        max: cand_max,
    };
    let reference = RamPhase {
        count: ref_count,
        total: ref_total,
        min_present: ref_min_present,
        min: ref_min,
        max_present: ref_max_present,
        max: ref_max,
    };
    let emit = |confirmed: bool, benefit: f64, reason: i32| {
        *out_confirmed = u8::from(confirmed);
        *out_benefit = benefit;
        *out_reason = reason;
        0
    };
    let (cand, refr) = match ram_gates(baseline_present, baseline, &candidate, &reference) {
        Ok(v) => v,
        Err(()) => return emit(false, 0.0, 0),
    };
    if !ram_value_valid(cand)
        || !ram_value_valid(refr)
        || !sample_mean_consistent(cand, cand_count, cand_min, cand_max)
        || !sample_mean_consistent(refr, ref_count, ref_min, ref_max)
    {
        return emit(false, 0.0, 1);
    }
    if cand_max - cand_min > MAX_PHASE_SPREAD || ref_max - ref_min > MAX_PHASE_SPREAD {
        return emit(false, 0.0, 2);
    }
    if (refr - baseline).abs() > MAX_BASELINE_DRIFT {
        return emit(false, 0.0, 3);
    }
    let observed = cand - refr;
    if observed < MIN_OBSERVED_DIFF {
        return emit(false, 0.0, 4);
    }
    emit(true, round_digits(observed, 1), 5)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_passive_ram_regression(
    baseline_present: u8,
    baseline: f64,
    cand_count: i32,
    cand_total: f64,
    cand_min_present: u8,
    cand_min: f64,
    cand_max_present: u8,
    cand_max: f64,
    ref_count: i32,
    ref_total: f64,
    ref_min_present: u8,
    ref_min: f64,
    ref_max_present: u8,
    ref_max: f64,
    out_confirmed: *mut u8,
    out_lost: *mut f64,
    out_reason: *mut i32,
) -> i32 {
    if out_confirmed.is_null() || out_lost.is_null() || out_reason.is_null() {
        return -1;
    }
    let candidate = RamPhase {
        count: cand_count,
        total: cand_total,
        min_present: cand_min_present,
        min: cand_min,
        max_present: cand_max_present,
        max: cand_max,
    };
    let reference = RamPhase {
        count: ref_count,
        total: ref_total,
        min_present: ref_min_present,
        min: ref_min,
        max_present: ref_max_present,
        max: ref_max,
    };
    let emit = |confirmed: bool, lost: f64, reason: i32| {
        *out_confirmed = u8::from(confirmed);
        *out_lost = lost;
        *out_reason = reason;
        0
    };
    let (cand, refr) = match ram_gates(baseline_present, baseline, &candidate, &reference) {
        Ok(v) => v,
        Err(()) => return emit(false, 0.0, 0),
    };
    if !ram_value_valid(cand)
        || !ram_value_valid(refr)
        || !sample_mean_consistent(cand, cand_count, cand_min, cand_max)
        || !sample_mean_consistent(refr, ref_count, ref_min, ref_max)
        || cand_max - cand_min > MAX_PHASE_SPREAD
        || ref_max - ref_min > MAX_PHASE_SPREAD
        || (refr - baseline).abs() > MAX_BASELINE_DRIFT
    {
        return emit(false, 0.0, 1);
    }
    let lost = refr - cand;
    if lost < MIN_CONFIRMED_REGRESSION {
        return emit(false, 0.0, 2);
    }
    emit(true, round_digits(lost, 1), 3)
}

#[no_mangle]
pub extern "C" fn spanky_ai_ram_outweighs_cpu(
    ready: u8,
    accepted: u8,
    regression_confirmed: u8,
) -> i32 {
    i32::from(ready != 0 && accepted != 0 && regression_confirmed != 0)
}

// ---------------------------------------------------------------------------
// Smoothness danger gate and fresh passive RAM availability
// ---------------------------------------------------------------------------

#[allow(clippy::too_many_arguments)]
fn dangerous_after_applying(
    present: u8,
    updated_ticks: i64,
    updated_kind: u8,
    cpu: f64,
    used_ram: f64,
    free_ram: f64,
    state: &str,
    disk_busy_present: u8,
    disk_busy: f64,
    disk_latency_present: u8,
    disk_latency: f64,
    core_samples: i32,
    peak_present: u8,
    peak: f64,
    now_ticks: i64,
    now_kind: u8,
) -> bool {
    if present == 0 {
        return true;
    }
    if !smoothness_fresh(updated_ticks, updated_kind, now_ticks, now_kind, 90 * TPS) {
        return true;
    }
    if state != "Normal" && state != "Gaming" {
        return true;
    }
    if !cpu.is_finite() || !(0.0..75.0).contains(&cpu) {
        return true;
    }
    if !used_ram.is_finite() || !(0.0..=100.0).contains(&used_ram) {
        return true;
    }
    if !free_ram.is_finite() || free_ram < 1.5 {
        return true;
    }
    if used_ram >= 92.0 && free_ram < 4.0 {
        return true;
    }
    if invalid_disk_evidence(
        disk_busy_present,
        disk_busy,
        disk_latency_present,
        disk_latency,
    ) {
        return true;
    }
    if invalid_core_evidence(core_samples, peak_present, peak) {
        return true;
    }
    if core_samples >= 3 {
        return true;
    }
    disk_busy_present != 0
        && (95.0..=100.0).contains(&disk_busy)
        && disk_latency_present != 0
        && disk_latency >= 50.0
}

fn invalid_disk_evidence(
    disk_busy_present: u8,
    disk_busy: f64,
    disk_latency_present: u8,
    disk_latency: f64,
) -> bool {
    (disk_busy_present != 0 && (!disk_busy.is_finite() || !(0.0..=100.0).contains(&disk_busy)))
        || (disk_latency_present != 0 && (!disk_latency.is_finite() || disk_latency < 0.0))
}

fn invalid_core_evidence(core_samples: i32, peak_present: u8, peak: f64) -> bool {
    !(0..=3).contains(&core_samples)
        || (peak_present != 0 && (!peak.is_finite() || !(0.0..=100.0).contains(&peak)))
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_dangerous_after_applying(
    present: u8,
    updated_ticks: i64,
    updated_kind: u8,
    cpu: f64,
    used_ram: f64,
    free_ram: f64,
    state: *const u16,
    disk_busy_present: u8,
    disk_busy: f64,
    disk_latency_present: u8,
    disk_latency: f64,
    core_samples: i32,
    peak_present: u8,
    peak: f64,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    let s = match text(state) {
        Some(s) => s,
        None => return -1,
    };
    i32::from(dangerous_after_applying(
        present,
        updated_ticks,
        updated_kind,
        cpu,
        used_ram,
        free_ram,
        &s,
        disk_busy_present,
        disk_busy,
        disk_latency_present,
        disk_latency,
        core_samples,
        peak_present,
        peak,
        now_ticks,
        now_kind,
    ))
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_new_trial_pressure_reason(
    present: u8,
    updated_ticks: i64,
    updated_kind: u8,
    cpu: f64,
    used_ram: f64,
    free_ram: f64,
    state: *const u16,
    state_len: u32,
    disk_busy_present: u8,
    disk_busy: f64,
    disk_latency_present: u8,
    disk_latency: f64,
    core_samples: i32,
    peak_present: u8,
    peak: f64,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    if state_len as usize > MAX_TEXT_UNITS
        || (state_len != 0 && (state.is_null() || !state.is_aligned()))
    {
        return -1;
    }
    let s = if state_len == 0 {
        &[][..]
    } else {
        std::slice::from_raw_parts(state, state_len as usize)
    };
    if present == 0
        || !smoothness_fresh(updated_ticks, updated_kind, now_ticks, now_kind, 90 * TPS)
        || s.iter().copied().eq("Unknown".encode_utf16())
    {
        return 0;
    }
    if !free_ram.is_finite()
        || !used_ram.is_finite()
        || free_ram < 1.5
        || (used_ram >= 92.0 && free_ram < 4.0)
    {
        return 1;
    }
    if !cpu.is_finite() || cpu < 0.0 || cpu >= 75.0 {
        return 2;
    }
    if s.iter().copied().eq("Single-core pressure".encode_utf16()) {
        return 3;
    }
    if invalid_disk_evidence(
        disk_busy_present,
        disk_busy,
        disk_latency_present,
        disk_latency,
    ) || invalid_core_evidence(core_samples, peak_present, peak)
    {
        return 0;
    }
    if core_samples >= 3 {
        return 3;
    }
    if disk_busy_present != 0
        && (95.0..=100.0).contains(&disk_busy)
        && disk_latency_present != 0
        && disk_latency >= 50.0
    {
        return 4;
    }
    5
}

/// 0 = null, 1 = available MiB written, -1 invalid arguments.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_fresh_available_mib(
    present: u8,
    updated_ticks: i64,
    updated_kind: u8,
    cpu: f64,
    used_ram: f64,
    free_ram: f64,
    state: *const u16,
    game_active: u8,
    disk_busy_present: u8,
    disk_busy: f64,
    disk_latency_present: u8,
    disk_latency: f64,
    core_samples: i32,
    peak_present: u8,
    peak: f64,
    prev_present: u8,
    prev_ticks: i64,
    prev_kind: u8,
    phase_present: u8,
    phase_ticks: i64,
    phase_kind: u8,
    now_ticks: i64,
    now_kind: u8,
    out_mib: *mut f64,
) -> i32 {
    if out_mib.is_null() {
        return -1;
    }
    let s = match text(state) {
        Some(s) => s,
        None => return -1,
    };
    let null = || 0;
    if present == 0 || s != "Normal" || game_active != 0 {
        return null();
    }
    if dangerous_after_applying(
        present,
        updated_ticks,
        updated_kind,
        cpu,
        used_ram,
        free_ram,
        &s,
        disk_busy_present,
        disk_busy,
        disk_latency_present,
        disk_latency,
        core_samples,
        peak_present,
        peak,
        now_ticks,
        now_kind,
    ) {
        return null();
    }
    if now_kind != KIND_UTC || updated_kind != KIND_UTC {
        return null();
    }
    if prev_present != 0 && prev_kind != KIND_UTC {
        return null();
    }
    if phase_present != 0 && phase_kind != KIND_UTC {
        return null();
    }
    if !free_ram.is_finite() || free_ram <= 0.0 || free_ram > 16384.0 {
        return null();
    }
    if !smoothness_fresh(updated_ticks, updated_kind, now_ticks, now_kind, 45 * TPS) {
        return null();
    }
    if prev_present != 0 && (prev_ticks > now_ticks || updated_ticks - prev_ticks < 15 * TPS) {
        return null();
    }
    if updated_ticks > now_ticks {
        return null();
    }
    if phase_present != 0 && (phase_ticks > now_ticks || updated_ticks <= phase_ticks) {
        return null();
    }
    *out_mib = free_ram * 1024.0;
    1
}

// ---------------------------------------------------------------------------
// Measured A/B/A health summary
// ---------------------------------------------------------------------------

#[no_mangle]
pub extern "C" fn spanky_ai_credible_cpu_proof(abs: f64, percent: f64) -> i32 {
    i32::from(credible_cpu_proof(abs, percent))
}

/// Journal walk for AiMeasuredOptimizationPolicy.Evaluate/EvaluateHealth.
/// 0 success, -1 invalid arguments. Target text is written as UTF-16 without
/// NUL; out_target_reuse=1 means the previous display string is still exact.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_measured_evaluate(
    evidence: *const AiItemEvidence,
    count: u32,
    now_ticks: i64,
    now_kind: u8,
    include_counts: u8,
    previous_target: *const u16,
    out_active: *mut i32,
    out_recent: *mut i32,
    out_pp: *mut f64,
    out_percent: *mut f64,
    out_target_reuse: *mut u8,
    out_target: *mut u16,
    target_cap: u32,
    out_target_len: *mut u32,
    out_date_present: *mut u8,
    out_date_ticks: *mut i64,
    out_date_kind: *mut u8,
    out_ram_present: *mut u8,
    out_ram: *mut f64,
    out_managed: *mut i32,
    out_sleeping: *mut i32,
    out_blocked: *mut i32,
    out_managed_services: *mut i32,
    out_managed_tasks: *mut i32,
    out_managed_drivers: *mut i32,
) -> i32 {
    if count > MAX_ITEMS
        || (count > 0 && evidence.is_null())
        || out_active.is_null()
        || out_recent.is_null()
        || out_pp.is_null()
        || out_percent.is_null()
        || out_target_reuse.is_null()
        || out_target_len.is_null()
        || out_date_present.is_null()
        || out_date_ticks.is_null()
        || out_date_kind.is_null()
        || out_ram_present.is_null()
        || out_ram.is_null()
        || out_managed.is_null()
        || out_sleeping.is_null()
        || out_blocked.is_null()
        || out_managed_services.is_null()
        || out_managed_tasks.is_null()
        || out_managed_drivers.is_null()
    {
        return -1;
    }
    let previous = match text(previous_target) {
        Some(p) => p,
        None => return -1,
    };
    let emit_target = |kind: Option<&str>, id: Option<&str>| -> i32 {
        match (kind, id) {
            (Some(k), Some(i)) => {
                let target = format!("{k} {i}");
                if !previous.is_empty() && previous == target {
                    *out_target_reuse = 1;
                    *out_target_len = 0;
                    return 0;
                }
                let units: Vec<u16> = target.encode_utf16().collect();
                if units.len() > target_cap as usize || out_target.is_null() {
                    return -1;
                }
                std::ptr::copy_nonoverlapping(units.as_ptr(), out_target, units.len());
                *out_target_reuse = 0;
                *out_target_len = units.len() as u32;
                0
            }
            _ => {
                *out_target_reuse = 0;
                *out_target_len = 0;
                0
            }
        }
    };
    if now_kind != KIND_UTC {
        *out_active = 0;
        *out_recent = 0;
        *out_pp = 0.0;
        *out_percent = 0.0;
        *out_date_present = 0;
        *out_date_ticks = 0;
        *out_date_kind = KIND_NULL;
        *out_ram_present = 0;
        *out_ram = 0.0;
        *out_managed = 0;
        *out_sleeping = 0;
        *out_blocked = 0;
        *out_managed_services = 0;
        *out_managed_tasks = 0;
        *out_managed_drivers = 0;
        return emit_target(None, None);
    }
    let oldest = if now_ticks >= 7 * 24 * 3600 * TPS {
        now_ticks - 7 * 24 * 3600 * TPS
    } else {
        0
    };
    let mut managed = 0i32;
    let mut sleeping = 0i32;
    let mut blocked = 0i32;
    let mut managed_services = 0i32;
    let mut managed_tasks = 0i32;
    let mut managed_drivers = 0i32;
    let mut active = 0i32;
    let mut recent = 0i32;
    let mut latest: Option<(i64, u8)> = None;
    let mut latest_abs = 0.0f64;
    let mut latest_percent = 0.0f64;
    let mut latest_ram: Option<f64> = None;
    let mut latest_kind: Option<&str> = None;
    let mut latest_id: Option<String> = None;
    for p in std::slice::from_raw_parts(evidence, count as usize) {
        let ev = match read_ev(p) {
            Some(ev) => ev,
            None => return -1,
        };
        let service = is_service(&ev.kind);
        let task = is_task(&ev.kind);
        if include_counts != 0 {
            if ev.managed {
                managed += 1;
                if service {
                    managed_services += 1;
                } else if task {
                    managed_tasks += 1;
                } else if ordinal_eq(&ev.kind, "driver") {
                    managed_drivers += 1;
                }
            }
            if ev.sleeping {
                sleeping += 1;
            }
            if counts_as_blocked(&ev) {
                blocked += 1;
            }
        }
        if (!service && !task) || is_cs_whitespace_str(&ev.id) {
            continue;
        }
        let active_candidate = ev.managed && ev.sleeping && ev.perf_verified;
        let recent_candidate =
            matches!(ev.proof, Some((ticks, KIND_UTC)) if ticks <= now_ticks && ticks >= oldest);
        if (!active_candidate && !recent_candidate)
            || !credible_cpu_proof(ev.benefit_abs, ev.benefit_percent)
        {
            continue;
        }
        if active_candidate {
            active += 1;
        }
        if !recent_candidate {
            continue;
        }
        let proof = ev.proof.expect("recent candidate has a proof");
        recent += 1;
        if latest.is_none_or(|(t, _)| proof.0 > t) {
            latest = Some(proof);
            latest_abs = ev.benefit_abs;
            latest_percent = ev.benefit_percent;
            latest_kind = Some(if service { "service" } else { "task" });
            latest_id = Some(ev.id.clone());
            latest_ram = if credible_ram(ev.ram) {
                Some(round_digits(ev.ram.unwrap_or(0.0), 1))
            } else {
                None
            };
        }
    }
    *out_active = active;
    *out_recent = recent;
    *out_pp = round_digits(latest_abs, 3);
    *out_percent = round_digits(latest_percent, 1);
    match latest {
        Some((ticks, kind)) => {
            *out_date_present = 1;
            *out_date_ticks = ticks;
            *out_date_kind = kind;
        }
        None => {
            *out_date_present = 0;
            *out_date_ticks = 0;
            *out_date_kind = KIND_NULL;
        }
    }
    match latest_ram {
        Some(v) => {
            *out_ram_present = 1;
            *out_ram = v;
        }
        None => {
            *out_ram_present = 0;
            *out_ram = 0.0;
        }
    }
    *out_managed = managed;
    *out_sleeping = sleeping;
    *out_blocked = blocked;
    *out_managed_services = managed_services;
    *out_managed_tasks = managed_tasks;
    *out_managed_drivers = managed_drivers;
    emit_target(latest_kind, latest_id.as_deref())
}

// ---------------------------------------------------------------------------
// Shared workload resolution
// ---------------------------------------------------------------------------

fn parse_workload_enum(s: &str) -> Option<i32> {
    if s.is_empty() {
        return None;
    }
    let mut result = 0i32;
    for part in s.split(',') {
        let p = cs_trim(part);
        if p.is_empty() {
            return None;
        }
        let named = if ordinal_eq(p, "Unknown") {
            Some(0)
        } else if ordinal_eq(p, "Idle") {
            Some(1)
        } else if ordinal_eq(p, "Background") {
            Some(2)
        } else if ordinal_eq(p, "Interactive") {
            Some(3)
        } else if ordinal_eq(p, "Game") {
            Some(4)
        } else {
            None
        };
        let value = match named {
            Some(v) => v,
            None => {
                let bytes = p.as_bytes();
                let (neg, digits) = match bytes.first() {
                    Some(b'+') => (false, &bytes[1..]),
                    Some(b'-') => (true, &bytes[1..]),
                    _ => (false, bytes),
                };
                if digits.is_empty() || !digits.iter().all(|b| b.is_ascii_digit()) {
                    return None;
                }
                let mut acc: i64 = 0;
                for &b in digits {
                    acc = acc * 10 + (b - b'0') as i64;
                    if acc > 2_147_483_648 {
                        return None;
                    }
                }
                let signed = if neg { -acc } else { acc };
                if signed < i32::MIN as i64 || signed > i32::MAX as i64 {
                    return None;
                }
                signed as i32
            }
        };
        result |= value;
    }
    Some(result)
}

/// Writes the resolved workload ordinal (any parsed enum value, including
/// undefined combinations). 0 success, -1 invalid arguments.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_workload_resolve(
    status_present: u8,
    updated_ticks: i64,
    updated_kind: u8,
    game_active: u8,
    workload: *const u16,
    status_real_idle: u8,
    foreground_pid: i32,
    foreground_hwnd: i64,
    foreground_process: *const u16,
    top_cpu_percent: f64,
    cpu_observed_ticks: i64,
    cpu_observed_kind: u8,
    real_idle: u8,
    load_percent: f64,
    now_ticks: i64,
    now_kind: u8,
    out_workload: *mut i32,
) -> i32 {
    if out_workload.is_null() {
        return -1;
    }
    let wl = match text(workload) {
        Some(w) => w,
        None => return -1,
    };
    let fg = match text(foreground_process) {
        Some(f) => f,
        None => return -1,
    };
    let fresh = status_present != 0
        && updated_ticks != 0
        && updated_kind == KIND_UTC
        && now_kind == KIND_UTC
        && updated_ticks <= now_ticks + 5 * TPS
        && now_ticks >= updated_ticks
        && now_ticks - updated_ticks <= 20 * TPS;
    let fallback = if real_idle != 0 && load_percent.is_finite() && load_percent <= 3.0 {
        1
    } else {
        0
    };
    if fresh {
        if game_active != 0 {
            *out_workload = 4;
            return 0;
        }
        if let Some(parsed) = parse_workload_enum(&wl) {
            if parsed != 0 {
                *out_workload = parsed;
                return 0;
            }
        }
        if real_idle == 0
            && valid_cpu_load(load_percent)
            && status_real_idle == 0
            && foreground_pid > 0
            && foreground_hwnd != 0
            && !is_cs_whitespace_str(&fg)
            && valid_cpu_load(top_cpu_percent)
            && smoothness_fresh(
                cpu_observed_ticks,
                cpu_observed_kind,
                now_ticks,
                now_kind,
                15 * TPS,
            )
        {
            *out_workload = 3;
            return 0;
        }
    }
    *out_workload = fallback;
    0
}

const FEEDBACK_MIN_PERCENT: f64 = 10.0;
const FEEDBACK_MIN_ABSOLUTE: f64 = 0.15;
const FEEDBACK_MIN_SPREAD: f64 = 0.25;
const FEEDBACK_RELATIVE_SPREAD: f64 = 0.45;
const FEEDBACK_EPSILON: f64 = 0.000000001;

#[repr(i32)]
#[derive(Clone, Copy)]
enum FeedbackReason {
    BaselineNotMeasurable = 1,
    CandidateCountInvalid = 2,
    CandidateTotalInvalid = 3,
    CandidatePartialRangeInconsistent = 4,
    CollectingCandidate = 5,
    CandidateCountInconsistent = 6,
    CandidateInvalidNoisy = 7,
    CandidateNoisy = 8,
    CandidateImproved = 9,
    CandidateNoBenefit = 10,
    AbaInputsNotMeasurable = 11,
    ReferenceCountInvalid = 12,
    ReferenceTotalInvalid = 13,
    ReferencePartialRangeInconsistent = 14,
    CollectingReference = 15,
    ReferenceCountInconsistent = 16,
    ReferenceInvalidNoisy = 17,
    ReferenceNoisy = 18,
    ReferenceDidNotRecover = 19,
    AbaConfirmed = 20,
    ReferenceNotBeaten = 21,
}

#[repr(C)]
pub struct AiFeedbackResult {
    ready: i32,
    accepted: i32,
    reason: FeedbackReason,
    range_reason: i32,
    improvement_percent: f64,
    improvement_absolute: f64,
    candidate: f64,
    reference: f64,
    median_improvement: f64,
    spread: f64,
    allowed: f64,
}

fn feedback_verdict(reason: FeedbackReason) -> AiFeedbackResult {
    AiFeedbackResult {
        ready: i32::from(!matches!(
            reason,
            FeedbackReason::CollectingCandidate | FeedbackReason::CollectingReference
        )),
        accepted: 0,
        reason,
        range_reason: 0,
        improvement_percent: 0.0,
        improvement_absolute: 0.0,
        candidate: 0.0,
        reference: 0.0,
        median_improvement: 0.0,
        spread: 0.0,
        allowed: 0.0,
    }
}

fn feedback_impossible_partial_range(
    count: i32,
    total: f64,
    minimum: Option<f64>,
    maximum: Option<f64>,
) -> bool {
    if count == 0 {
        return minimum.is_some() || maximum.is_some();
    }
    if let Some(known_min) = minimum {
        if !known_min.is_finite()
            || known_min < 0.0
            || known_min > MAX_QUIET_LOAD
            || (count == 1 && (total - known_min).abs() > FEEDBACK_EPSILON)
            || (count == 2
                && (total < 2.0 * known_min - FEEDBACK_EPSILON
                    || total > known_min + MAX_QUIET_LOAD + FEEDBACK_EPSILON))
        {
            return true;
        }
    }
    if let Some(known_max) = maximum {
        if !known_max.is_finite()
            || known_max < 0.0
            || known_max > MAX_QUIET_LOAD
            || (count == 1 && (total - known_max).abs() > FEEDBACK_EPSILON)
            || (count == 2
                && (total > 2.0 * known_max + FEEDBACK_EPSILON
                    || total < known_max - FEEDBACK_EPSILON))
        {
            return true;
        }
    }
    let (Some(min), Some(max)) = (minimum, maximum) else {
        return false;
    };
    if !min.is_finite() || !max.is_finite() || min < 0.0 || max < min || max > MAX_QUIET_LOAD {
        return true;
    }
    if count == 1 {
        return (total - min).abs() > FEEDBACK_EPSILON || (total - max).abs() > FEEDBACK_EPSILON;
    }
    (total - (min + max)).abs() > FEEDBACK_EPSILON
}

fn feedback_stable_window(
    mean: f64,
    sample_count: i32,
    minimum: Option<f64>,
    maximum: Option<f64>,
) -> Result<(), (i32, f64, f64)> {
    let (Some(min), Some(max)) = (minimum, maximum) else {
        return Err((1, 0.0, 0.0));
    };
    if !mean.is_finite()
        || !min.is_finite()
        || !max.is_finite()
        || min < 0.0
        || max < min
        || max > MAX_QUIET_LOAD
        || mean < min - FEEDBACK_EPSILON
        || mean > max + FEEDBACK_EPSILON
    {
        return Err((2, 0.0, 0.0));
    }
    if sample_count < REQUIRED_PHASE_SAMPLES
        || mean < (max + (sample_count as f64 - 1.0) * min) / sample_count as f64 - FEEDBACK_EPSILON
        || mean > (min + (sample_count as f64 - 1.0) * max) / sample_count as f64 + FEEDBACK_EPSILON
    {
        return Err((3, 0.0, 0.0));
    }
    let spread = max - min;
    let allowed = FEEDBACK_MIN_SPREAD.max(mean * FEEDBACK_RELATIVE_SPREAD);
    if spread <= allowed {
        return Ok(());
    }
    Err((4, spread, allowed))
}

fn feedback_noisy(reason: FeedbackReason, range: (i32, f64, f64)) -> AiFeedbackResult {
    let mut result = feedback_verdict(reason);
    result.range_reason = range.0;
    result.spread = range.1;
    result.allowed = range.2;
    result
}

fn feedback_compare_candidate(baseline: f64, candidate: f64) -> AiFeedbackResult {
    let absolute = baseline - candidate;
    let percent = absolute / baseline * 100.0;
    let accepted = absolute >= FEEDBACK_MIN_ABSOLUTE && percent >= FEEDBACK_MIN_PERCENT;
    let mut result = feedback_verdict(if accepted {
        FeedbackReason::CandidateImproved
    } else {
        FeedbackReason::CandidateNoBenefit
    });
    result.accepted = i32::from(accepted);
    result.improvement_percent = percent;
    result.improvement_absolute = absolute;
    result.candidate = candidate;
    result
}

fn feedback_evaluate(
    baseline: f64,
    candidate_samples: i32,
    candidate_total: f64,
    candidate_min: Option<f64>,
    candidate_max: Option<f64>,
) -> AiFeedbackResult {
    if !baseline.is_finite() || baseline < 0.75 || baseline > MAX_QUIET_LOAD {
        return feedback_verdict(FeedbackReason::BaselineNotMeasurable);
    }
    if candidate_samples < 0 {
        return feedback_verdict(FeedbackReason::CandidateCountInvalid);
    }
    if !candidate_total.is_finite()
        || candidate_total < 0.0
        || (candidate_samples == 0 && candidate_total != 0.0)
        || (candidate_samples > 0
            && candidate_samples < REQUIRED_PHASE_SAMPLES
            && candidate_total > candidate_samples as f64 * MAX_QUIET_LOAD)
    {
        return feedback_verdict(FeedbackReason::CandidateTotalInvalid);
    }
    if candidate_samples < REQUIRED_PHASE_SAMPLES {
        if feedback_impossible_partial_range(
            candidate_samples,
            candidate_total,
            candidate_min,
            candidate_max,
        ) {
            return feedback_verdict(FeedbackReason::CandidatePartialRangeInconsistent);
        }
        return feedback_verdict(FeedbackReason::CollectingCandidate);
    }
    if candidate_samples != REQUIRED_PHASE_SAMPLES {
        return feedback_verdict(FeedbackReason::CandidateCountInconsistent);
    }
    let candidate = candidate_total / candidate_samples as f64;
    if !candidate.is_finite() || candidate < 0.0 || candidate > MAX_QUIET_LOAD {
        return feedback_verdict(FeedbackReason::CandidateInvalidNoisy);
    }
    if let Err(range) =
        feedback_stable_window(candidate, candidate_samples, candidate_min, candidate_max)
    {
        return feedback_noisy(FeedbackReason::CandidateNoisy, range);
    }
    feedback_compare_candidate(baseline, candidate)
}

#[allow(clippy::too_many_arguments)]
fn feedback_evaluate_aba(
    baseline: f64,
    candidate: f64,
    reference_samples: i32,
    reference_total: f64,
    candidate_min: Option<f64>,
    candidate_max: Option<f64>,
    reference_min: Option<f64>,
    reference_max: Option<f64>,
) -> AiFeedbackResult {
    if !baseline.is_finite()
        || baseline < 0.75
        || baseline > MAX_QUIET_LOAD
        || !candidate.is_finite()
        || candidate < 0.0
        || candidate > MAX_QUIET_LOAD
    {
        return feedback_verdict(FeedbackReason::AbaInputsNotMeasurable);
    }
    if reference_samples < 0 {
        return feedback_verdict(FeedbackReason::ReferenceCountInvalid);
    }
    if !reference_total.is_finite()
        || reference_total < 0.0
        || (reference_samples == 0 && reference_total != 0.0)
        || (reference_samples > 0
            && reference_samples < REQUIRED_PHASE_SAMPLES
            && reference_total > reference_samples as f64 * MAX_QUIET_LOAD)
    {
        return feedback_verdict(FeedbackReason::ReferenceTotalInvalid);
    }
    if reference_samples < REQUIRED_PHASE_SAMPLES {
        if let Err(range) = feedback_stable_window(
            candidate,
            REQUIRED_PHASE_SAMPLES,
            candidate_min,
            candidate_max,
        ) {
            return feedback_noisy(FeedbackReason::CandidateNoisy, range);
        }
        if feedback_impossible_partial_range(
            reference_samples,
            reference_total,
            reference_min,
            reference_max,
        ) {
            return feedback_verdict(FeedbackReason::ReferencePartialRangeInconsistent);
        }
        return feedback_verdict(FeedbackReason::CollectingReference);
    }
    if reference_samples != REQUIRED_PHASE_SAMPLES {
        return feedback_verdict(FeedbackReason::ReferenceCountInconsistent);
    }
    let reference = reference_total / reference_samples as f64;
    if !reference.is_finite() || reference < 0.0 || reference > MAX_QUIET_LOAD {
        return feedback_verdict(FeedbackReason::ReferenceInvalidNoisy);
    }
    if let Err(range) = feedback_stable_window(
        candidate,
        REQUIRED_PHASE_SAMPLES,
        candidate_min,
        candidate_max,
    ) {
        return feedback_noisy(FeedbackReason::CandidateNoisy, range);
    }
    if let Err(range) =
        feedback_stable_window(reference, reference_samples, reference_min, reference_max)
    {
        return feedback_noisy(FeedbackReason::ReferenceNoisy, range);
    }
    let recovery_tolerance = 0.20_f64.max(baseline * 0.18);
    if (reference - baseline).abs() > recovery_tolerance {
        let mut result = feedback_verdict(FeedbackReason::ReferenceDidNotRecover);
        result.reference = reference;
        return result;
    }
    let vs_baseline = feedback_compare_candidate(baseline, candidate);
    if vs_baseline.accepted == 0 {
        return vs_baseline;
    }
    let candidate_median = 3.0 * candidate
        - candidate_min.expect("stable candidate minimum")
        - candidate_max.expect("stable candidate maximum");
    let reference_median = reference_total
        - reference_min.expect("stable reference minimum")
        - reference_max.expect("stable reference maximum");
    let median_improvement = reference_median - candidate_median;
    let repeatable_median_gain = reference_median > 0.0
        && median_improvement >= FEEDBACK_MIN_ABSOLUTE
        && median_improvement / reference_median * 100.0 >= FEEDBACK_MIN_PERCENT;
    let absolute_vs_reference = reference - candidate;
    let percent_vs_reference = if reference > 0.0 {
        absolute_vs_reference / reference * 100.0
    } else {
        0.0
    };
    let accepted = reference_samples == REQUIRED_PHASE_SAMPLES
        && absolute_vs_reference >= FEEDBACK_MIN_ABSOLUTE
        && percent_vs_reference >= FEEDBACK_MIN_PERCENT
        && repeatable_median_gain;
    let mut result = feedback_verdict(if accepted {
        FeedbackReason::AbaConfirmed
    } else {
        FeedbackReason::ReferenceNotBeaten
    });
    result.accepted = i32::from(accepted);
    result.improvement_percent = percent_vs_reference;
    result.improvement_absolute = absolute_vs_reference;
    result.candidate = candidate;
    result.reference = reference;
    result.median_improvement = median_improvement;
    result
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_feedback_evaluate(
    baseline: f64,
    candidate_samples: i32,
    candidate_total: f64,
    candidate_min_present: u8,
    candidate_min: f64,
    candidate_max_present: u8,
    candidate_max: f64,
    out_result: *mut AiFeedbackResult,
) -> i32 {
    if out_result.is_null() {
        return -1;
    }
    out_result.write(feedback_evaluate(
        baseline,
        candidate_samples,
        candidate_total,
        (candidate_min_present != 0).then_some(candidate_min),
        (candidate_max_present != 0).then_some(candidate_max),
    ));
    0
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_feedback_evaluate_aba(
    baseline: f64,
    candidate: f64,
    reference_samples: i32,
    reference_total: f64,
    candidate_min_present: u8,
    candidate_min: f64,
    candidate_max_present: u8,
    candidate_max: f64,
    reference_min_present: u8,
    reference_min: f64,
    reference_max_present: u8,
    reference_max: f64,
    out_result: *mut AiFeedbackResult,
) -> i32 {
    if out_result.is_null() {
        return -1;
    }
    out_result.write(feedback_evaluate_aba(
        baseline,
        candidate,
        reference_samples,
        reference_total,
        (candidate_min_present != 0).then_some(candidate_min),
        (candidate_max_present != 0).then_some(candidate_max),
        (reference_min_present != 0).then_some(reference_min),
        (reference_max_present != 0).then_some(reference_max),
    ));
    0
}
