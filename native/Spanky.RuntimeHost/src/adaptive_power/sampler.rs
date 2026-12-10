use std::io;

use std::sync::Arc;


use windows::Win32::Globalization::{CompareStringOrdinal, CSTR_EQUAL};


use crate::adaptive_power_types::{ProcessSample, ProcessTarget, RawProcessRow, ReducedSummary};

use crate::cancel::CancellationToken;

use crate::native::process::ProcessCpuHistory;

use crate::native::NativeCore;

use crate::time::{qpc_frequency, qpc_now, DotNetDateTime, TICKS_PER_SECOND};


const TARGET_NAMES: [&str; 7] = [
    "OneDrive",
    "Dropbox",
    "EpicGamesLauncher",
    "qbittorrent",
    "SearchIndexer",
    "SearchProtocolHost",
    "SearchFilterHost",
];

const ONE_DRIVE: usize = 0;

const DROPBOX: usize = 1;

const EPIC_GAMES: usize = 2;

const Q_BITTORRENT: usize = 3;

const SEARCH_INDEXER: usize = 4;

const SEARCH_PROTOCOL_HOST: usize = 5;

const SEARCH_FILTER_HOST: usize = 6;

const MEMORY_TARGET_COUNT: usize = 6;

const FLAG_FOREGROUND_FOUND: u32 = 1 << 0;

const FLAG_GAME_ACTIVE: u32 = 1 << 2;

const FLAG_REPRESENTATIVE_COVERAGE: u32 = 1 << 3;

const FLAG_CPU_COMPARABLE: u32 = 1 << 0;

const FLAG_WORKING_SET_READABLE: u32 = 1 << 1;

const FLAG_CPU_PRESENT: u32 = 1 << 2;

const STATUS_WORKING_SET_READABLE: u32 = 1 << 0;

const STATUS_CPU_READABLE: u32 = 1 << 1;

const WORKING_SET_REFRESH_TICKS: i64 = 8 * TICKS_PER_SECOND;

const WORKING_SET_MAX_AGE_TICKS: i64 = 20 * TICKS_PER_SECOND;

const MIB_BYTES: f64 = 1_048_576.0;

#[derive(Clone, Copy)]
struct WorkingSetCacheEntry {
    pid: i32,
    cpu_window: i64,
    observed_utc: DotNetDateTime,
    value_mib: Option<f64>,
}

#[derive(Clone)]
struct WorkingSetCache {
    entries: [Option<WorkingSetCacheEntry>; MEMORY_TARGET_COUNT],
    last_refresh_utc: DotNetDateTime,
}

#[derive(Clone, Copy, Default)]
struct WorkingSetRead {
    value_mib: Option<f64>,
    observed: bool,
}

/// Sequenční sběr procesního CPU a working-set evidence pro adaptive power runtime.
pub(crate) struct AdaptiveProcessSampler {
    native: Arc<NativeCore>,
    history: ProcessCpuHistory,
    frequency: i64,
    previous_timestamp: i64,
    last_process_sample_utc: DotNetDateTime,
    name_refresh_cycle: u32,
    working_sets: WorkingSetCache,
}

mod part1;
mod part2;

