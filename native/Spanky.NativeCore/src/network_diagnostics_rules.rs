//! Pure cache-freshness, parity-marker, phase-statistics, evidence, and scoring rules for
//! `NetworkTransitionStateService.cs` and `BufferbloatDiagnosticService.cs`
//! (Wave 12a, ABI `0x000D9000`).
//!
//! Basic min/avg/max/jitter/loss latency summaries remain in `network_latency.rs`
//! (no duplication). This module covers:
//! - `NetworkTransitionStateService`:
//!   - `spanky_net_transition_cache_fresh`
//!   - `spanky_net_transition_is_snapshot_cacheable`
//!   - `spanky_net_transition_check_batch_parity`
//! - `BufferbloatDiagnosticService`:
//!   - `spanky_bufferbloat_phase_stats` (average, P95, jitter)
//!   - `spanky_bufferbloat_has_evidence`
//!   - `spanky_bufferbloat_evaluate_report` (deltas, comparison validity, grade)

use std::cmp::Ordering;

use std::mem::size_of;

use std::panic::{catch_unwind, AssertUnwindSafe};


use crate::power_guard::is_whitespace;

use crate::{read_bounded_utf16_units, TOOL_OUTPUT_LIMIT};


const MAX_BUFFERBLOAT_SAMPLES: u32 = 256;

const MIN_BUFFERBLOAT_PROBES: i32 = 5;

/// `spanky_net_transition_check_batch_parity` status codes.
pub const NET_PARITY_NO_MARKER: i32 = 0;

pub const NET_PARITY_MATCH: i32 = 1;

pub const NET_PARITY_MISMATCH: i32 = 2;

/// `spanky_bufferbloat_evaluate_report` severity grade codes.
pub const BUFFERBLOAT_GRADE_INSUFFICIENT: i32 = 0;

pub const BUFFERBLOAT_GRADE_LOW: i32 = 1;

pub const BUFFERBLOAT_GRADE_MODERATE: i32 = 2;

pub const BUFFERBLOAT_GRADE_SEVERE: i32 = 3;

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct BufferbloatPhaseStatsFfi {
    pub average_ms: f64,
    pub p95_ms: f64,
    pub jitter_ms: f64,
}

const _: () = assert!(size_of::<BufferbloatPhaseStatsFfi>() == 24);

#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct BufferbloatReportInputFfi {
    pub idle_average_ms: f64,
    pub download_average_ms: f64,
    pub upload_average_ms: f64,
    pub idle_received: i32,
    pub down_evidence: u8,
    pub up_evidence: u8,
    pub reserved0: u8,
    pub reserved1: u8,
}

const _: () = assert!(size_of::<BufferbloatReportInputFfi>() == 32);

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct BufferbloatReportEvalFfi {
    pub download_delta_ms: f64,
    pub upload_delta_ms: f64,
    pub max_rise_ms: f64,
    pub grade: i32,
    pub has_valid_comparison: u8,
    pub reserved0: u8,
    pub reserved1: u8,
    pub reserved2: u8,
}

const _: () = assert!(size_of::<BufferbloatReportEvalFfi>() == 32);

mod part1;
mod part2;

#[cfg(test)]
mod tests;
