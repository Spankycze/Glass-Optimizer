use super::evidence::{
    credible_cpu_proof, credible_ram, is_service, is_task, read_ev, text, AiItemEvidence, Ev,
};
use super::policy::counts_as_blocked;
use super::*;
use crate::net_semantics::{ordinal_eq_units_str, round_digits, units_are_blank};

#[derive(Default)]
pub(super) struct MeasuredCounts {
    pub(super) managed: i32,
    pub(super) sleeping: i32,
    pub(super) blocked: i32,
    pub(super) managed_services: i32,
    pub(super) managed_tasks: i32,
    pub(super) managed_drivers: i32,
}

#[derive(Default)]
pub(super) struct MeasuredLatest<'a> {
    pub(super) proof: Option<(i64, u8)>,
    pub(super) abs: f64,
    pub(super) percent: f64,
    pub(super) ram: Option<f64>,
    pub(super) kind: Option<&'static str>,
    pub(super) id: Option<&'a [u16]>,
}

#[derive(Default)]
pub(super) struct MeasuredTally<'a> {
    pub(super) counts: MeasuredCounts,
    pub(super) active: i32,
    pub(super) recent: i32,
    pub(super) latest: MeasuredLatest<'a>,
}

pub(super) struct MeasuredOutputs {
    pub(super) active: *mut i32,
    pub(super) recent: *mut i32,
    pub(super) pp: *mut f64,
    pub(super) percent: *mut f64,
    pub(super) target_reuse: *mut u8,
    pub(super) target: *mut u16,
    pub(super) target_cap: u32,
    pub(super) target_len: *mut u32,
    pub(super) date_present: *mut u8,
    pub(super) date_ticks: *mut i64,
    pub(super) date_kind: *mut u8,
    pub(super) ram_present: *mut u8,
    pub(super) ram: *mut f64,
    pub(super) managed: *mut i32,
    pub(super) sleeping: *mut i32,
    pub(super) blocked: *mut i32,
    pub(super) managed_services: *mut i32,
    pub(super) managed_tasks: *mut i32,
    pub(super) managed_drivers: *mut i32,
}

fn measured_inputs_valid(
    evidence: *const AiItemEvidence,
    count: u32,
    out: &MeasuredOutputs,
) -> bool {
    if count > MAX_ITEMS {
        return false;
    }
    if count > 0 && evidence.is_null() {
        return false;
    }
    let slots: [*const (); 17] = [
        out.active as *const (),
        out.recent as *const (),
        out.pp as *const (),
        out.percent as *const (),
        out.target_reuse as *const (),
        out.target_len as *const (),
        out.date_present as *const (),
        out.date_ticks as *const (),
        out.date_kind as *const (),
        out.ram_present as *const (),
        out.ram as *const (),
        out.managed as *const (),
        out.sleeping as *const (),
        out.blocked as *const (),
        out.managed_services as *const (),
        out.managed_tasks as *const (),
        out.managed_drivers as *const (),
    ];
    slots.into_iter().all(|slot| !slot.is_null())
}

pub(super) fn measured_oldest(now_ticks: i64) -> i64 {
    const WEEK: i64 = 7 * 24 * 3600 * TPS;
    if now_ticks >= WEEK {
        now_ticks - WEEK
    } else {
        0
    }
}

pub(super) fn measured_counts_absorb(
    counts: &mut MeasuredCounts,
    ev: &Ev<'_>,
    service: bool,
    task: bool,
) {
    if ev.managed {
        counts.managed += 1;
        if service {
            counts.managed_services += 1;
        } else if task {
            counts.managed_tasks += 1;
        } else if ordinal_eq_units_str(ev.kind, "driver") {
            counts.managed_drivers += 1;
        }
    }
    if ev.sleeping {
        counts.sleeping += 1;
    }
    if counts_as_blocked(ev) {
        counts.blocked += 1;
    }
}

pub(super) fn measured_item_absorb<'a>(
    tally: &mut MeasuredTally<'a>,
    ev: &Ev<'a>,
    service: bool,
    task: bool,
    now_ticks: i64,
    oldest: i64,
) {
    if (!service && !task) || units_are_blank(ev.id) {
        return;
    }
    let active_candidate = ev.managed && ev.sleeping && ev.perf_verified;
    let recent_candidate =
        matches!(ev.proof, Some((ticks, KIND_UTC)) if ticks <= now_ticks && ticks >= oldest);
    if (!active_candidate && !recent_candidate)
        || !credible_cpu_proof(ev.benefit_abs, ev.benefit_percent)
    {
        return;
    }
    if active_candidate {
        tally.active += 1;
    }
    let Some(proof) = ev.proof.filter(|_| recent_candidate) else {
        return;
    };
    tally.recent += 1;
    if !tally.latest.proof.is_none_or(|(ticks, _)| proof.0 > ticks) {
        return;
    }
    tally.latest = MeasuredLatest {
        proof: Some(proof),
        abs: ev.benefit_abs,
        percent: ev.benefit_percent,
        kind: Some(if service { "service" } else { "task" }),
        id: Some(ev.id),
        ram: credible_ram(ev.ram).then(|| round_digits(ev.ram.unwrap_or(0.0), 1)),
    };
}

unsafe fn measured_clear(out: &MeasuredOutputs) {
    *out.active = 0;
    *out.recent = 0;
    *out.pp = 0.0;
    *out.percent = 0.0;
    *out.date_present = 0;
    *out.date_ticks = 0;
    *out.date_kind = KIND_NULL;
    *out.ram_present = 0;
    *out.ram = 0.0;
    *out.managed = 0;
    *out.sleeping = 0;
    *out.blocked = 0;
    *out.managed_services = 0;
    *out.managed_tasks = 0;
    *out.managed_drivers = 0;
}

unsafe fn measured_write(out: &MeasuredOutputs, tally: &MeasuredTally<'_>) {
    *out.active = tally.active;
    *out.recent = tally.recent;
    *out.pp = round_digits(tally.latest.abs, 3);
    *out.percent = round_digits(tally.latest.percent, 1);
    match tally.latest.proof {
        Some((ticks, kind)) => {
            *out.date_present = 1;
            *out.date_ticks = ticks;
            *out.date_kind = kind;
        }
        None => {
            *out.date_present = 0;
            *out.date_ticks = 0;
            *out.date_kind = KIND_NULL;
        }
    }
    match tally.latest.ram {
        Some(value) => {
            *out.ram_present = 1;
            *out.ram = value;
        }
        None => {
            *out.ram_present = 0;
            *out.ram = 0.0;
        }
    }
    *out.managed = tally.counts.managed;
    *out.sleeping = tally.counts.sleeping;
    *out.blocked = tally.counts.blocked;
    *out.managed_services = tally.counts.managed_services;
    *out.managed_tasks = tally.counts.managed_tasks;
    *out.managed_drivers = tally.counts.managed_drivers;
}

pub(super) unsafe fn measured_write_target(
    out: &MeasuredOutputs,
    previous: &[u16],
    kind: Option<&'static str>,
    id: Option<&[u16]>,
) -> i32 {
    let (Some(kind), Some(id)) = (kind, id) else {
        *out.target_reuse = 0;
        *out.target_len = 0;
        return 0;
    };
    let kind_units = kind.encode_utf16().count();
    let target_len = kind_units + 1 + id.len();
    let same = !previous.is_empty()
        && kind
            .encode_utf16()
            .chain(std::iter::once(u16::from(b' ')))
            .chain(id.iter().copied())
            .eq(previous.iter().copied());
    if same {
        *out.target_reuse = 1;
        *out.target_len = 0;
        return 0;
    }
    if target_len > out.target_cap as usize || out.target.is_null() {
        return -1;
    }
    // Move the borrowed id before writing the prefix so overlapping output cannot corrupt it.
    std::ptr::copy(id.as_ptr(), out.target.add(kind_units + 1), id.len());
    let mut written = 0usize;
    for unit in kind.encode_utf16() {
        *out.target.add(written) = unit;
        written += 1;
    }
    *out.target.add(written) = u16::from(b' ');
    *out.target_reuse = 0;
    *out.target_len = target_len as u32;
    0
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
    let out = MeasuredOutputs {
        active: out_active,
        recent: out_recent,
        pp: out_pp,
        percent: out_percent,
        target_reuse: out_target_reuse,
        target: out_target,
        target_cap,
        target_len: out_target_len,
        date_present: out_date_present,
        date_ticks: out_date_ticks,
        date_kind: out_date_kind,
        ram_present: out_ram_present,
        ram: out_ram,
        managed: out_managed,
        sleeping: out_sleeping,
        blocked: out_blocked,
        managed_services: out_managed_services,
        managed_tasks: out_managed_tasks,
        managed_drivers: out_managed_drivers,
    };
    if !measured_inputs_valid(evidence, count, &out) {
        return -1;
    }
    let Some(previous) = text(previous_target) else {
        return -1;
    };
    if now_kind != KIND_UTC {
        measured_clear(&out);
        return measured_write_target(&out, previous, None, None);
    }
    let oldest = measured_oldest(now_ticks);
    let mut tally = MeasuredTally::default();
    for item in std::slice::from_raw_parts(evidence, count as usize) {
        let Some(ev) = read_ev(item) else {
            return -1;
        };
        let service = is_service(ev.kind);
        let task = is_task(ev.kind);
        if include_counts != 0 {
            measured_counts_absorb(&mut tally.counts, &ev, service, task);
        }
        measured_item_absorb(&mut tally, &ev, service, task, now_ticks, oldest);
    }
    measured_write(&out, &tally);
    measured_write_target(&out, previous, tally.latest.kind, tally.latest.id)
}

// ---------------------------------------------------------------------------
// Shared workload resolution
// ---------------------------------------------------------------------------
