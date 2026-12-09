use super::evidence::{
    credible_cpu_proof, exact_prefix, is_service, is_task, ordinal_starts_with_units, read_ev,
    trim_units, AiItemEvidence, Ev,
};
use super::*;
use crate::net_semantics::{
    is_letter_or_digit, ordinal_contains_units, ordinal_eq_units_str, units_are_blank,
};

pub(super) fn has_recent_demand(ev: &Ev<'_>, now_ticks: i64, now_kind: u8) -> bool {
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

pub(super) fn has_recent_proven_benefit(ev: &Ev<'_>, now_ticks: i64, now_kind: u8) -> bool {
    if !(is_service(ev.kind) || is_task(ev.kind)) || ev.managed || ev.sleeping {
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
    if !(0..2).contains(&ev.rollbacks) || ev.failed != 0 || units_are_blank(ev.id) {
        return false;
    }
    if !credible_cpu_proof(ev.benefit_abs, ev.benefit_percent)
        || ev.benefit_abs < MIN_PROVEN_BENEFIT
    {
        return false;
    }
    if classify_blocked(ev.blocked) != CAT_NONE {
        return false;
    }
    if let Some((until, kind)) = ev.cooldown {
        if kind != KIND_UTC || until > now_ticks {
            return false;
        }
    }
    !is_service(ev.kind) || !has_recent_demand(ev, now_ticks, now_kind)
}

pub(super) fn requires_manual_recovery(reason: &[u16]) -> bool {
    !units_are_blank(reason)
        && (ordinal_contains_units(reason, "ruční obnova nutná")
            || ordinal_contains_units(reason, "manual recovery required"))
}

pub(super) fn classify_blocked(reason: &[u16]) -> i32 {
    if units_are_blank(reason) {
        return CAT_NONE;
    }
    let t = trim_units(reason);
    if ordinal_eq_units_str(t, "not installed") {
        return CAT_UNAVAILABLE;
    }
    if ordinal_eq_units_str(t, "not installed/unreadable")
        || ordinal_eq_units_str(t, "task status unreadable")
        || ordinal_eq_units_str(t, "service status unreadable")
    {
        return CAT_UNREADABLE;
    }
    let prefix = "AI learned protection";
    let learned = ordinal_starts_with_units(t, prefix)
        && (t.len() == prefix.len() || !is_letter_or_digit(t[prefix.len()]));
    let active_task_prefix = "task is active or scheduled:";
    let active_task = ordinal_starts_with_units(t, active_task_prefix)
        && !units_are_blank(&t[active_task_prefix.len()..]);
    if requires_manual_recovery(reason)
        || ordinal_eq_units_str(t, "critical denylist")
        || learned
        || ordinal_contains_units(t, "opakovaně obnoveno systémem")
        || ordinal_eq_units_str(t, "running dependent service")
        || ordinal_eq_units_str(t, "service nelze bezpečně zastavit")
        || ordinal_eq_units_str(t, "confirmed recent device use; service trial deferred")
        || active_task
    {
        return CAT_PROTECTED;
    }
    CAT_OTHER
}

pub(super) fn is_passive_observation(ev: &Ev<'_>) -> bool {
    ev.feat_samples > 0
        && !ev.managed
        && !ev.sleeping
        && ev.rollbacks == 0
        && ev.verif_samples == 0
        && is_service(ev.kind)
        && ordinal_eq_units_str(ev.last_action, "none")
        && exact_prefix(ev.blocked, "Sledování [")
}

pub(super) fn counts_as_blocked(ev: &Ev<'_>) -> bool {
    if units_are_blank(ev.blocked) {
        return false;
    }
    if is_passive_observation(ev) {
        return false;
    }
    let cat = classify_blocked(ev.blocked);
    cat == CAT_PROTECTED || cat == CAT_OTHER || ev.managed || ev.sleeping
}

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
