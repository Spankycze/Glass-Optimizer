use super::*;
use crate::net_semantics::{
    borrow_utf16_capped, fold_unit, is_cs_whitespace_unit, ordinal_eq_units_str,
};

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

// Managed RustNativeCore.AiItemEvidence mirrors this layout field by field.

const _: () = assert!(std::mem::size_of::<AiItemEvidence>() == 128);

pub(super) struct Ev<'a> {
    pub(super) kind: &'a [u16],
    pub(super) id: &'a [u16],
    pub(super) blocked: &'a [u16],
    pub(super) last_action: &'a [u16],
    pub(super) pending: &'a [u16],
    pub(super) benefit_abs: f64,
    pub(super) benefit_percent: f64,
    pub(super) ram: Option<f64>,
    pub(super) proof: Option<(i64, u8)>,
    pub(super) cooldown: Option<(i64, u8)>,
    pub(super) feat_use: Option<(i64, u8)>,
    pub(super) feat_obs: Option<(i64, u8)>,
    pub(super) managed: bool,
    pub(super) sleeping: bool,
    pub(super) perf_verified: bool,
    pub(super) usage: i32,
    pub(super) rollbacks: i32,
    pub(super) failed: i32,
    pub(super) verif_samples: i32,
    pub(super) feat_samples: i32,
}

/// Null text pointers mean an absent/empty journal string (null-safe managed
/// comparisons treat null as whitespace/empty). Over-long buffers fail closed.
pub(super) unsafe fn text<'a>(ptr: *const u16) -> Option<&'a [u16]> {
    if ptr.is_null() {
        return Some(&[]);
    }
    borrow_utf16_capped(ptr, MAX_TEXT_UNITS)
}

pub(super) fn nullable_dt(ticks: i64, kind: u8) -> Option<(i64, u8)> {
    if kind == KIND_NULL {
        None
    } else {
        Some((ticks, kind))
    }
}

pub(super) unsafe fn read_ev<'a>(ptr: *const AiItemEvidence) -> Option<Ev<'a>> {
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

pub(super) fn is_service(kind: &[u16]) -> bool {
    ordinal_eq_units_str(kind, "service")
}

pub(super) fn is_task(kind: &[u16]) -> bool {
    ordinal_eq_units_str(kind, "task")
}

pub(super) fn exact_prefix(s: &[u16], prefix: &str) -> bool {
    let mut actual = s.iter().copied();
    prefix
        .encode_utf16()
        .all(|unit| actual.next() == Some(unit))
}

pub(super) fn ordinal_starts_with_units(value: &[u16], prefix: &str) -> bool {
    let mut expected = prefix.encode_utf16();
    value
        .iter()
        .copied()
        .map(fold_unit)
        .zip(expected.by_ref().map(fold_unit))
        .all(|(left, right)| left == right)
        && expected.next().is_none()
}

pub(super) fn trim_units(mut value: &[u16]) -> &[u16] {
    while value
        .first()
        .is_some_and(|&unit| is_cs_whitespace_unit(unit))
    {
        value = &value[1..];
    }
    while value
        .last()
        .is_some_and(|&unit| is_cs_whitespace_unit(unit))
    {
        value = &value[..value.len() - 1];
    }
    value
}

pub(super) fn valid_cpu_load(v: f64) -> bool {
    v.is_finite() && (0.0..=100.0).contains(&v)
}

pub(super) fn smoothness_fresh(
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

pub(super) fn credible_cpu_proof(abs: f64, percent: f64) -> bool {
    abs.is_finite()
        && abs > 0.0
        && abs <= MAX_QUIET_LOAD
        && percent.is_finite()
        && (0.0..=100.0).contains(&percent)
}

pub(super) fn credible_ram(ram: Option<f64>) -> bool {
    match ram {
        Some(v) => v.is_finite() && (MIN_OBSERVED_DIFF..=MAX_HISTORICAL_RAM).contains(&v),
        None => false,
    }
}
