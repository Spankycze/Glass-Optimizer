//! Smoothness sampling behind the RuntimeHost AI safety gates.
//!
//! Split along its seams: the NativeCore export table in `exports`, the health
//! snapshot with its logical-core evidence in `health`, memory and PDH readings
//! in `readers`, state naming, rounding and evidence policy in `policy`, the
//! sampling pipeline in `sample` and the guard service with its freshness gates
//! in `service`. Every public export, JSON field name, threshold and
//! user-facing detail string stays unchanged.

mod exports;
mod health;
mod policy;
mod readers;
mod sample;
mod service;

#[cfg(test)]
mod tests;

use crate::time::TICKS_PER_SECOND;

pub use health::AiSystemSmoothnessHealth;
pub use service::AiSystemSmoothnessGuardService;

const RECOVERY_COOLDOWN_TICKS: i64 = 120 * TICKS_PER_SECOND;
const PERSIST_INTERVAL_TICKS: i64 = 90 * TICKS_PER_SECOND;
const CURRENT_MAX_AGE_TICKS: i64 = 120 * TICKS_PER_SECOND;
const QUIET_SAMPLES_REQUIRED: i32 = 3;
const MAX_SUSTAINED_SAMPLES: i32 = 3;
const KIND_UTC: u8 = 1;
