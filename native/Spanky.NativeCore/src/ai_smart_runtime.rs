//! AI Smart runtime arithmetic/state machine. C# owns records, dictionaries and I/O.
//! ABI v1: repr(C), doubles/i64/i32 only, DateTime ticks (Kind ignored).
//! No fast-math/FMA; min/max propagate NaN like System.Math. Status -3 is
//! DateTime.AddMinutes(5) overflow, -1 invalid ABI, 0 success (unless boolean).

use crate::{ai_fan, ai_gates, ai_power};

const HALF_SECOND: i64 = 5_000_000;
const THIRTY_SECONDS: i64 = 300_000_000;
const FIVE_MINUTES: i64 = 3_000_000_000;
const MAX_DATE: i64 = 3_155_378_975_999_999_999;

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct Baseline {
    temp: f64,
    power: f64,
    load: f64,
    rpm: f64,
    clock: f64,
    updated: i64,
    samples: i32,
    reserved: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct State {
    previous_temp: f64,
    trend: f64,
    anomaly: f64,
    previous_ticks: i64,
    anomaly_ticks: i64,
    confidence_ticks: i64,
    previous_present: i32,
    anomaly_votes: i32,
    confidence_workload: i32,
    stable_samples: i32,
    previous_kind: i32,
    anomaly_kind: i32,
    confidence_kind: i32,
    reserved: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct Input {
    baseline: Baseline,
    now: i64,
    last_model_ticks: i64,
    temp: f64,
    power: f64,
    clock: f64,
    load: f64,
    rpm: f64,
    target: i32,
    workload: i32,
    last_model_workload: i32,
    enabled: i32,
    hid: i32,
    game: i32,
    idle: i32,
    reserved: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct Output {
    temp: f64,
    power: f64,
    clock: f64,
    load: f64,
    trend: f64,
    anomaly: f64,
    confidence: f64,
    predicted: f64,
    rounded_anomaly: f64,
    rounded_confidence: f64,
    rounded_predicted: f64,
    temperature_available: i32,
    phase: i32,
    mode: i32,
    bias: i32,
    performance: i32,
    idle: i32,
    learn: i32,
    reserved: i32,
}

mod learn;
mod scalars;
mod signals;
mod tick;

pub(crate) use learn::*;
pub(crate) use scalars::*;
pub(crate) use signals::*;
