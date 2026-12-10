use std::collections::HashMap;

use std::panic::{catch_unwind, AssertUnwindSafe};


use crate::net_semantics::ordinal_eq;


const CPU_TICKS_MAX: i64 = i64::MAX;

#[derive(Clone, Copy)]
pub(crate) struct StoredCpuTime {
    ticks: i64,
    creation_time: Option<u64>,
    name_start: u32,
    name_len: u32,
}

#[derive(Default)]
struct CpuTimeMap {
    values: HashMap<i32, StoredCpuTime>,
    names: String,
}

struct PreparedCpuTime {
    pid: i32,
    sample: StoredCpuTime,
}

#[derive(Clone, Copy)]
pub(crate) enum AdaptiveNameSource {
    Current,
    Previous(StoredCpuTime),
}

pub(crate) struct ProcessCpuHistory {
    previous: CpuTimeMap,
    next: CpuTimeMap,
    prepared: Vec<Option<PreparedCpuTime>>,
    preparation_id: u64,
    preparing: bool,
    prepared_valid: bool,
}

#[repr(transparent)]
pub(crate) struct ProcessCpuHistoryHandle(pub(crate) *mut ProcessCpuHistory);

mod part1;
mod part2;

#[cfg(test)]
mod tests;
