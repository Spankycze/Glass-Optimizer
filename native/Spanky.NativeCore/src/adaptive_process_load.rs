use crate::ai_known_game::known_game_units;

use crate::ai_process_cpu::{has_comparable_counter, percent, representative_foreground_coverage};

use crate::net_semantics::{is_cs_whitespace_str, ordinal_eq};

use std::panic::catch_unwind;


const TARGET_NAMES: [&str; 7] = [
    "OneDrive",
    "Dropbox",
    "EpicGamesLauncher",
    "qbittorrent",
    "SearchIndexer",
    "SearchProtocolHost",
    "SearchFilterHost",
];

#[derive(Clone, Copy, Default)]
struct Target {
    instances: usize,
    pid: i32,
    comparable: bool,
    cpu_seconds: f64,
    working_set: i64,
    working_set_readable: bool,
    memory_target: bool,
}

#[derive(Default)]
struct Reduction {
    process_count: usize,
    thread_count: i32,
    comparable_count: usize,
    invalid_deltas: usize,
    reused_names: usize,
    native_names: usize,
    foreground_found: bool,
    foreground_comparable: bool,
    foreground_process: String,
    game_active: bool,
    total_cpu_seconds: f64,
    top_cpu_seconds: f64,
    top_process: String,
    duplicate_working_set_candidates: usize,
    representative_coverage: bool,
    retained: Vec<u8>,
    targets: [Target; 7],
}

pub(crate) struct AdaptiveProcessLoadRow<'a> {
    pub(crate) name: &'a str,
    pub(crate) pid: i32,
    pub(crate) working_set: i64,
    pub(crate) cpu_ticks: u64,
    pub(crate) thread_count: i32,
    pub(crate) status: u32,
    pub(crate) previous_ticks: i64,
}

pub(crate) struct AdaptiveProcessLoadAccumulator {
    result: Reduction,
    known_game_name: Vec<u16>,
    elapsed_seconds: f64,
    logical_processors: i32,
    foreground_pid: i32,
}

const SUMMARY_MAGIC: [u8; 4] = *b"APL2";

const FLAG_FOREGROUND_FOUND: u32 = 1 << 0;

const FLAG_FOREGROUND_COMPARABLE: u32 = 1 << 1;

const FLAG_GAME_ACTIVE: u32 = 1 << 2;

const FLAG_REPRESENTATIVE_COVERAGE: u32 = 1 << 3;

const FLAG_CPU_COMPARABLE: u32 = 1 << 0;

const FLAG_WORKING_SET_READABLE: u32 = 1 << 1;

const FLAG_CPU_PRESENT: u32 = 1 << 2;

mod part1;
mod part2;

#[cfg(test)]
mod tests;
