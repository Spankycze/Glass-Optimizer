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

impl Default for WorkingSetCache {
    fn default() -> Self {
        Self {
            entries: [None; MEMORY_TARGET_COUNT],
            last_refresh_utc: DotNetDateTime::MIN_VALUE,
        }
    }
}

impl WorkingSetCache {
    fn should_refresh(&self, now: DotNetDateTime) -> bool {
        self.last_refresh_utc == DotNetDateTime::MIN_VALUE
            || now < self.last_refresh_utc
            || now.ticks() as i128 - self.last_refresh_utc.ticks() as i128
                >= WORKING_SET_REFRESH_TICKS as i128
    }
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

impl AdaptiveProcessSampler {
    pub(crate) fn new(native: Arc<NativeCore>) -> io::Result<Self> {
        let history = native.create_process_cpu_history()?;
        let frequency = qpc_frequency()?;
        Ok(Self {
            native,
            history,
            frequency,
            previous_timestamp: 0,
            last_process_sample_utc: DotNetDateTime::MIN_VALUE,
            name_refresh_cycle: 0,
            working_sets: WorkingSetCache::default(),
        })
    }

    pub(crate) fn sample(
        &mut self,
        foreground_pid: i32,
        cancellation: &CancellationToken,
    ) -> io::Result<ProcessSample> {
        ensure_active(cancellation)?;
        let now = DotNetDateTime::utc_now();
        let sample_timestamp = qpc_now()?;
        let logical = i32::try_from(std::thread::available_parallelism()?.get())
            .map_err(|_| io::Error::other("Počet logických CPU se nevešel do i32"))?;
        let comparable_window = self.native.adaptive_cpu_window_comparable(
            self.previous_timestamp,
            sample_timestamp,
            self.frequency,
        )?;
        let elapsed = self.native.adaptive_cpu_window_seconds(
            self.previous_timestamp,
            sample_timestamp,
            self.frequency,
        )?;
        let refresh_names = self.next_name_refresh();
        let refresh_working_sets = self.working_sets.should_refresh(now);
        let mut snapshot_attempted = false;

        let result = (|| -> io::Result<(ProcessSample, WorkingSetCache)> {
            ensure_active(cancellation)?;
            snapshot_attempted = true;
            if let Ok((summary, preparation_id)) = self.history.summary(
                comparable_window,
                refresh_names,
                foreground_pid,
                elapsed,
                logical,
            ) {
                let mut sample = sample_from_summary(&summary, foreground_pid);
                let mut next_cache = self.working_sets.clone();
                let observed = apply_working_sets(
                    &mut sample,
                    &mut next_cache,
                    refresh_working_sets,
                    self.previous_timestamp,
                    sample_timestamp,
                    now,
                );
                sample.working_set_observed_utc = observed.then_some(now);
                ensure_active(cancellation)?;
                if self
                    .history
                    .commit(preparation_id, &summary.retained, summary.process_count)
                    .is_ok()
                {
                    return Ok((sample, next_cache));
                }
            }

            // Summary i jeho commit musí vést ke skutečnému raw fallbacku,
            // nikoli k prázdné nebo vymyšlené CPU hodnotě.
            ensure_active(cancellation)?;
            let (rows, preparation_id) =
                self.history
                    .snapshot(comparable_window, refresh_names, foreground_pid)?;
            let (mut sample, retained) = self.sample_from_rows(
                &rows,
                comparable_window,
                elapsed,
                logical,
                foreground_pid,
                cancellation,
            )?;
            let mut next_cache = self.working_sets.clone();
            let observed = apply_working_sets(
                &mut sample,
                &mut next_cache,
                refresh_working_sets,
                self.previous_timestamp,
                sample_timestamp,
                now,
            );
            sample.working_set_observed_utc = observed.then_some(now);
            ensure_active(cancellation)?;
            self.history.commit(
                preparation_id,
                &retained,
                i32::try_from(rows.len())
                    .map_err(|_| io::Error::other("Počet procesů se nevešel do i32"))?,
            )?;
            Ok((sample, next_cache))
        })();

        match result {
            Ok((sample, working_sets)) => {
                self.working_sets = working_sets;
                self.previous_timestamp = sample_timestamp;
                self.last_process_sample_utc = if comparable_window && sample.comparable_count > 0 {
                    now
                } else {
                    DotNetDateTime::MIN_VALUE
                };
                Ok(sample)
            }
            Err(error) => {
                if snapshot_attempted {
                    self.reset_after_failure(sample_timestamp);
                }
                Err(error)
            }
        }
    }

    pub(crate) fn last_process_sample_utc(&self) -> DotNetDateTime {
        self.last_process_sample_utc
    }

    fn next_name_refresh(&mut self) -> bool {
        self.name_refresh_cycle = self.name_refresh_cycle.wrapping_add(1);
        self.name_refresh_cycle & 3 == 0
    }

    fn reset_history(&mut self) {
        if self.history.reset().is_err() {
            // Pokud native reset selže, nahraď poškozenou instanci novou RAII
            // historií. Selže i vytvoření, další sample selže fail-closed.
            if let Ok(history) = self.native.create_process_cpu_history() {
                self.history = history;
            }
        }
    }

    fn reset_after_failure(&mut self, sample_timestamp: i64) {
        self.reset_history();
        self.previous_timestamp = sample_timestamp;
        self.last_process_sample_utc = DotNetDateTime::MIN_VALUE;
        self.working_sets = WorkingSetCache::default();
    }

    fn sample_from_rows(
        &self,
        rows: &[RawProcessRow],
        comparable_window: bool,
        elapsed: f64,
        logical: i32,
        foreground_pid: i32,
        cancellation: &CancellationToken,
    ) -> io::Result<(ProcessSample, Vec<u8>)> {
        let process_count = i32::try_from(rows.len())
            .map_err(|_| io::Error::other("Počet procesů se nevešel do i32"))?;
        let mut retained = vec![0_u8; rows.len().div_ceil(8)];
        let mut targets = [ProcessTarget::default(); 7];
        let mut target_cpu_seconds = [0.0_f64; 7];
        let mut thread_count = 0_i32;
        let mut comparable_count = 0_i32;
        let mut foreground_found = false;
        let mut foreground_comparable = false;
        let mut foreground_process = String::new();
        let mut game_active = false;
        let mut total_cpu_seconds = 0.0_f64;
        let mut top_cpu_seconds = 0.0_f64;
        let mut top_process = String::new();

        for (index, row) in rows.iter().enumerate() {
            ensure_active(cancellation)?;
            thread_count = thread_count.saturating_add(row.thread_count);
            let cpu_known =
                row.status & STATUS_CPU_READABLE != 0 && row.cpu_ticks <= i64::MAX as u64;
            let current_ticks = if cpu_known { row.cpu_ticks as i64 } else { 0 };
            let previously_seen = row.previous_cpu_ticks >= 0;
            let comparable = comparable_window
                && self.native.process_counter_comparable(
                    cpu_known,
                    previously_seen,
                    row.previous_cpu_ticks,
                    current_ticks,
                    elapsed,
                    logical,
                )?;
            if comparable {
                comparable_count = comparable_count.saturating_add(1);
            }
            if cpu_known {
                retained[index / 8] |= 1_u8 << (index % 8);
            }

            if foreground_pid != 0 && row.pid == foreground_pid {
                foreground_found = true;
                foreground_comparable = comparable;
                foreground_process.clone_from(&row.name);
            }
            if !game_active {
                game_active = self.native.is_known_game(Some(&row.name))?;
            }

            if let Some(target_index) = target_index(&row.name) {
                let target = &mut targets[target_index];
                target.instances = target.instances.saturating_add(1);
                target.pid = if target.instances == 1 { row.pid } else { 0 };
                target.flags = u32::from(comparable);
                target.working_set = 0;
                if target.instances == 1 && target_index != EPIC_GAMES {
                    target.working_set = row.working_set;
                    if row.status & STATUS_WORKING_SET_READABLE != 0 {
                        target.flags |= FLAG_WORKING_SET_READABLE;
                    }
                }
            }

            if comparable {
                let delta = (current_ticks as i128 - row.previous_cpu_ticks as i128) as f64
                    / TICKS_PER_SECOND as f64;
                if delta > 0.0 {
                    total_cpu_seconds += delta;
                    if let Some(target_index) = target_index(&row.name) {
                        target_cpu_seconds[target_index] += delta;
                    }
                    if delta > top_cpu_seconds {
                        top_cpu_seconds = delta;
                        top_process.clone_from(&row.name);
                    }
                }
            }
        }

        let cpu_evidence = comparable_window && comparable_count > 0;
        for (index, target) in targets.iter_mut().enumerate() {
            let percent = self.native.process_cpu_percent(
                target.instances,
                target.flags & FLAG_CPU_COMPARABLE != 0,
                target_cpu_seconds[index],
                elapsed,
                logical,
            )?;
            target.cpu_percent = percent.unwrap_or(0.0);
            if percent.is_some() {
                target.flags |= FLAG_CPU_PRESENT;
            }
        }
        let total_percent = self
            .native
            .process_cpu_percent(1, cpu_evidence, total_cpu_seconds, elapsed, logical)?
            .unwrap_or(0.0);
        let top_percent = self
            .native
            .process_cpu_percent(1, cpu_evidence, top_cpu_seconds, elapsed, logical)?
            .unwrap_or(0.0);
        let representative_coverage = self.native.process_foreground_coverage(
            comparable_count,
            process_count,
            foreground_comparable,
        )?;

        let mut sample = ProcessSample {
            total_percent,
            top_process,
            top_percent,
            foreground_process: if foreground_found {
                foreground_process
            } else {
                String::new()
            },
            foreground_pid,
            game_active,
            representative_coverage,
            comparable_count,
            process_count,
            thread_count,
            one_drive: targets[ONE_DRIVE],
            dropbox: targets[DROPBOX],
            q_bittorrent: targets[Q_BITTORRENT],
            search_indexer: targets[SEARCH_INDEXER],
            search_protocol_host: targets[SEARCH_PROTOCOL_HOST],
            search_filter_host: targets[SEARCH_FILTER_HOST],
            ..ProcessSample::default()
        };
        sample.working_set_observed_utc = None;
        Ok((sample, retained))
    }
}

fn sample_from_summary(summary: &ReducedSummary, foreground_pid: i32) -> ProcessSample {
    let targets = summary.targets;
    ProcessSample {
        total_percent: summary.total_percent,
        top_process: summary.top_process.clone(),
        top_percent: summary.top_percent,
        foreground_process: if summary.flags & FLAG_FOREGROUND_FOUND != 0 {
            summary.foreground_process.clone()
        } else {
            String::new()
        },
        foreground_pid,
        game_active: summary.flags & FLAG_GAME_ACTIVE != 0,
        representative_coverage: summary.flags & FLAG_REPRESENTATIVE_COVERAGE != 0,
        comparable_count: summary.comparable_count,
        process_count: summary.process_count,
        thread_count: summary.thread_count,
        one_drive: targets[ONE_DRIVE],
        dropbox: targets[DROPBOX],
        q_bittorrent: targets[Q_BITTORRENT],
        search_indexer: targets[SEARCH_INDEXER],
        search_protocol_host: targets[SEARCH_PROTOCOL_HOST],
        search_filter_host: targets[SEARCH_FILTER_HOST],
        ..ProcessSample::default()
    }
}

fn apply_working_sets(
    sample: &mut ProcessSample,
    cache: &mut WorkingSetCache,
    refresh: bool,
    previous_window: i64,
    current_window: i64,
    now: DotNetDateTime,
) -> bool {
    if refresh {
        cache.entries = [None; MEMORY_TARGET_COUNT];
        cache.last_refresh_utc = now;
    }

    // Hodnoty bereme ze stejného NativeCore snapshotu, který je čte přes
    // OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION) + GetProcessMemoryInfo.
    // Epic ani víceročetné instance se do cache ani do výstupu nedostanou.
    let mut observed = false;
    let read = read_working_set(
        cache,
        0,
        sample.one_drive,
        refresh,
        previous_window,
        current_window,
        now,
    );
    sample.one_drive_working_set_mib = read.value_mib;
    observed |= read.observed;
    let read = read_working_set(
        cache,
        1,
        sample.dropbox,
        refresh,
        previous_window,
        current_window,
        now,
    );
    sample.dropbox_working_set_mib = read.value_mib;
    observed |= read.observed;
    let read = read_working_set(
        cache,
        2,
        sample.q_bittorrent,
        refresh,
        previous_window,
        current_window,
        now,
    );
    sample.q_bittorrent_working_set_mib = read.value_mib;
    observed |= read.observed;
    let read = read_working_set(
        cache,
        3,
        sample.search_indexer,
        refresh,
        previous_window,
        current_window,
        now,
    );
    sample.search_indexer_working_set_mib = read.value_mib;
    observed |= read.observed;
    let read = read_working_set(
        cache,
        4,
        sample.search_protocol_host,
        refresh,
        previous_window,
        current_window,
        now,
    );
    sample.search_protocol_host_working_set_mib = read.value_mib;
    observed |= read.observed;
    let read = read_working_set(
        cache,
        5,
        sample.search_filter_host,
        refresh,
        previous_window,
        current_window,
        now,
    );
    sample.search_filter_host_working_set_mib = read.value_mib;
    observed |= read.observed;
    observed
}

fn read_working_set(
    cache: &mut WorkingSetCache,
    slot: usize,
    target: ProcessTarget,
    refresh: bool,
    previous_window: i64,
    current_window: i64,
    now: DotNetDateTime,
) -> WorkingSetRead {
    if target.instances != 1 || target.pid <= 0 {
        return WorkingSetRead::default();
    }
    if refresh {
        let value_mib = target
            .working_set()
            .map(|bytes| (bytes as f64 / MIB_BYTES * 100.0).round_ties_even() / 100.0);
        cache.entries[slot] = Some(WorkingSetCacheEntry {
            pid: target.pid,
            cpu_window: current_window,
            observed_utc: now,
            value_mib,
        });
        return WorkingSetRead {
            value_mib,
            observed: value_mib.is_some(),
        };
    }

    let Some(entry) = cache.entries[slot] else {
        return WorkingSetRead::default();
    };
    let fresh = entry.observed_utc != DotNetDateTime::MIN_VALUE
        && entry.observed_utc <= now
        && now.ticks() as i128 - entry.observed_utc.ticks() as i128
            <= WORKING_SET_MAX_AGE_TICKS as i128;
    if target.flags & FLAG_CPU_COMPARABLE == 0
        || entry.pid != target.pid
        || entry.cpu_window != previous_window
        || !fresh
    {
        cache.entries[slot] = None;
        return WorkingSetRead::default();
    }
    // Cache hit neslouží jako další nezávislé A/B/A pozorování RAM.
    WorkingSetRead {
        value_mib: entry.value_mib,
        observed: false,
    }
}

fn target_index(name: &str) -> Option<usize> {
    if name.is_ascii() {
        return TARGET_NAMES
            .iter()
            .position(|expected| name.eq_ignore_ascii_case(expected));
    }
    let name = name.encode_utf16().collect::<Vec<_>>();
    TARGET_NAMES.iter().position(|expected| {
        let expected = expected.encode_utf16().collect::<Vec<_>>();
        // SAFETY: Oba UTF-16 slice žijí po celé porovnání a délky jim odpovídají.
        unsafe { CompareStringOrdinal(&name, &expected, true) == CSTR_EQUAL }
    })
}

fn ensure_active(cancellation: &CancellationToken) -> io::Result<()> {
    if cancellation.is_cancelled() {
        Err(io::Error::new(
            io::ErrorKind::Interrupted,
            "Sběr procesů byl zrušen",
        ))
    } else {
        Ok(())
    }
}
