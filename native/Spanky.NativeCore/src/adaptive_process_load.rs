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

impl AdaptiveProcessLoadAccumulator {
    pub(crate) fn new(
        elapsed_seconds: f64,
        logical_processors: i32,
        foreground_pid: i32,
    ) -> Result<Self, ()> {
        if !elapsed_seconds.is_finite()
            || elapsed_seconds <= 0.0
            || logical_processors <= 0
            || foreground_pid < 0
        {
            return Err(());
        }
        Ok(Self {
            result: Reduction::default(),
            known_game_name: Vec::new(),
            elapsed_seconds,
            logical_processors,
            foreground_pid,
        })
    }

    pub(crate) fn is_empty(&self) -> bool {
        self.result.process_count == 0
    }

    pub(crate) fn push(&mut self, row: AdaptiveProcessLoadRow<'_>) -> Result<(), ()> {
        if is_cs_whitespace_str(row.name)
            || row.name.contains('\r')
            || row.name.contains('\n')
            || row.name.contains('\t')
            || row.pid <= 0
            || row.working_set < 0
            || row.thread_count < 0
            || row.status & !7 != 0
            || row.previous_ticks < -1
            || row.status & 4 != 0 && row.previous_ticks < 0
        {
            return Err(());
        }

        let result = &mut self.result;
        let row_index = result.process_count;
        result.process_count += 1;
        result.thread_count = result.thread_count.saturating_add(row.thread_count);

        let cpu_known = row.status & 2 != 0 && row.cpu_ticks <= i64::MAX as u64;
        let current_ticks = if cpu_known { row.cpu_ticks as i64 } else { 0 };
        let previously_seen = row.previous_ticks >= 0;
        let comparable = has_comparable_counter(
            cpu_known,
            previously_seen,
            row.previous_ticks,
            current_ticks,
            self.elapsed_seconds,
            self.logical_processors,
        );
        if comparable {
            result.comparable_count += 1;
        } else if cpu_known && previously_seen {
            result.invalid_deltas += 1;
        }

        let reused = row.status & 4 != 0;
        if reused {
            result.reused_names += 1;
        } else {
            result.native_names += 1;
        }
        if row_index.is_multiple_of(8) {
            result.retained.push(0);
        }
        if cpu_known {
            result.retained[row_index / 8] |= 1 << (row_index % 8);
        }

        if self.foreground_pid != 0 && row.pid == self.foreground_pid {
            result.foreground_found = true;
            result.foreground_comparable = comparable;
            result.foreground_process.clear();
            result.foreground_process.push_str(row.name);
        }

        self.known_game_name.clear();
        self.known_game_name.extend(row.name.encode_utf16());
        if known_game_units(&self.known_game_name) {
            result.game_active = true;
        }

        let target_index = target_index(row.name);
        if let Some(index) = target_index {
            let target = &mut result.targets[index];
            target.instances += 1;
            target.pid = row.pid;
            target.comparable = comparable;
            if target.instances == 1 {
                target.working_set = row.working_set;
                target.working_set_readable = row.status & 1 != 0;
                target.memory_target = true;
            } else {
                target.working_set = 0;
                target.working_set_readable = false;
                target.memory_target = false;
            }
        }

        if comparable {
            let delta = (current_ticks - row.previous_ticks) as f64 / 10_000_000.0;
            if delta > 0.0 {
                result.total_cpu_seconds += delta;
                if let Some(index) = target_index {
                    result.targets[index].cpu_seconds += delta;
                }
                if delta > result.top_cpu_seconds {
                    result.top_cpu_seconds = delta;
                    result.top_process.clear();
                    result.top_process.push_str(row.name);
                }
            }
        }
        Ok(())
    }

    fn finalize(&mut self) {
        self.result.duplicate_working_set_candidates = self
            .result
            .targets
            .iter()
            .filter(|target| target.instances > 1)
            .map(|target| target.instances)
            .sum();
        self.result.representative_coverage = representative_foreground_coverage(
            self.result.comparable_count,
            self.result.process_count,
            self.result.foreground_comparable,
        );
    }

    fn into_reduction(mut self) -> Reduction {
        self.finalize();
        self.result
    }

    pub(crate) fn write_summary(&mut self) -> Result<Vec<u8>, ()> {
        self.finalize();
        write_summary(&self.result, self.elapsed_seconds, self.logical_processors)
    }
}

fn target_index(name: &str) -> Option<usize> {
    TARGET_NAMES
        .iter()
        .position(|expected| ordinal_eq(name, expected))
}

fn parse_row(line: &str) -> Option<AdaptiveProcessLoadRow<'_>> {
    let mut fields = line.split('\t');
    let name = fields.next()?;
    let pid = fields.next()?.parse::<i32>().ok()?;
    let working_set = fields.next()?.parse::<i64>().ok()?;
    let cpu_ticks = fields.next()?.parse::<u64>().ok()?;
    let thread_count = fields.next()?.parse::<i32>().ok()?;
    let status = fields.next()?.parse::<u32>().ok()?;
    let previous_ticks = fields.next()?.parse::<i64>().ok()?;
    if fields.next().is_some() {
        return None;
    }
    Some(AdaptiveProcessLoadRow {
        name,
        pid,
        working_set,
        cpu_ticks,
        thread_count,
        status,
        previous_ticks,
    })
}

fn reduce(
    snapshot: &str,
    elapsed_seconds: f64,
    logical_processors: i32,
    foreground_pid: i32,
) -> Result<Reduction, ()> {
    if snapshot.is_empty() {
        return Err(());
    }
    let mut accumulator =
        AdaptiveProcessLoadAccumulator::new(elapsed_seconds, logical_processors, foreground_pid)?;
    for raw_line in snapshot.split('\n') {
        let line = raw_line.strip_suffix('\r').unwrap_or(raw_line);
        if line.is_empty() {
            continue;
        }
        accumulator.push(parse_row(line).ok_or(())?)?;
    }
    Ok(accumulator.into_reduction())
}

const SUMMARY_MAGIC: [u8; 4] = *b"APL2";
const FLAG_FOREGROUND_FOUND: u32 = 1 << 0;
const FLAG_FOREGROUND_COMPARABLE: u32 = 1 << 1;
const FLAG_GAME_ACTIVE: u32 = 1 << 2;
const FLAG_REPRESENTATIVE_COVERAGE: u32 = 1 << 3;
const FLAG_CPU_COMPARABLE: u32 = 1 << 0;
const FLAG_WORKING_SET_READABLE: u32 = 1 << 1;
const FLAG_CPU_PRESENT: u32 = 1 << 2;

fn append_u32(output: &mut Vec<u8>, value: u32) {
    output.extend_from_slice(&value.to_le_bytes());
}

fn append_i32(output: &mut Vec<u8>, value: i32) {
    output.extend_from_slice(&value.to_le_bytes());
}

fn append_i64(output: &mut Vec<u8>, value: i64) {
    output.extend_from_slice(&value.to_le_bytes());
}

fn append_f64(output: &mut Vec<u8>, value: f64) {
    output.extend_from_slice(&value.to_le_bytes());
}

fn append_string(output: &mut Vec<u8>, value: &str) -> Result<(), ()> {
    let length = u32::try_from(value.len()).map_err(|_| ())?;
    append_u32(output, length);
    output.extend_from_slice(value.as_bytes());
    Ok(())
}

fn write_summary(
    result: &Reduction,
    elapsed_seconds: f64,
    logical_processors: i32,
) -> Result<Vec<u8>, ()> {
    let total_percent = (result.total_cpu_seconds / elapsed_seconds * 100.0
        / logical_processors as f64)
        .clamp(0.0, 100.0);
    let top_percent = (result.top_cpu_seconds / elapsed_seconds * 100.0
        / logical_processors as f64)
        .clamp(0.0, 100.0);
    let mut output = Vec::with_capacity(
        512 + result.retained.len() + result.foreground_process.len() + result.top_process.len(),
    );
    output.extend_from_slice(&SUMMARY_MAGIC);
    let flags = (u32::from(result.foreground_found) * FLAG_FOREGROUND_FOUND)
        | (u32::from(result.foreground_comparable) * FLAG_FOREGROUND_COMPARABLE)
        | (u32::from(result.game_active) * FLAG_GAME_ACTIVE)
        | (u32::from(result.representative_coverage) * FLAG_REPRESENTATIVE_COVERAGE);
    append_u32(&mut output, flags);
    append_i32(
        &mut output,
        i32::try_from(result.process_count).map_err(|_| ())?,
    );
    append_i32(&mut output, result.thread_count);
    append_i32(
        &mut output,
        i32::try_from(result.comparable_count).map_err(|_| ())?,
    );
    append_i32(
        &mut output,
        i32::try_from(result.invalid_deltas).map_err(|_| ())?,
    );
    append_i32(
        &mut output,
        i32::try_from(result.reused_names).map_err(|_| ())?,
    );
    append_i32(
        &mut output,
        i32::try_from(result.native_names).map_err(|_| ())?,
    );
    append_f64(&mut output, total_percent);
    append_string(&mut output, &result.foreground_process)?;
    append_string(&mut output, &result.top_process)?;
    append_f64(&mut output, top_percent);
    append_i32(
        &mut output,
        i32::try_from(result.duplicate_working_set_candidates).map_err(|_| ())?,
    );
    append_u32(
        &mut output,
        u32::try_from(result.retained.len()).map_err(|_| ())?,
    );
    output.extend_from_slice(&result.retained);
    for target in &result.targets {
        let cpu_percent = if target.instances == 1 && target.comparable {
            percent(target.cpu_seconds, elapsed_seconds, logical_processors)
        } else {
            None
        };
        let pid = if target.instances == 1 { target.pid } else { 0 };
        let flags = (u32::from(target.comparable) * FLAG_CPU_COMPARABLE)
            | (u32::from(target.working_set_readable) * FLAG_WORKING_SET_READABLE)
            | (u32::from(cpu_percent.is_some()) * FLAG_CPU_PRESENT);
        append_i32(
            &mut output,
            i32::try_from(target.instances).map_err(|_| ())?,
        );
        append_i32(&mut output, pid);
        append_u32(&mut output, flags);
        append_i64(&mut output, target.working_set);
        append_f64(&mut output, cpu_percent.unwrap_or(0.0));
    }
    Ok(output)
}

/// Reduces a mode-8 adaptive process snapshot without materializing managed rows.
/// A null buffer/zero capacity returns the required size as a negative value.
/// # Safety
/// `snapshot` must point to `snapshot_len` readable UTF-8 bytes. `buffer` must be
/// null or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_reduce_adaptive_process_load_binary(
    snapshot: *const u8,
    snapshot_len: usize,
    elapsed_seconds: f64,
    logical_processors: i32,
    foreground_pid: i32,
    buffer: *mut u8,
    capacity: usize,
) -> isize {
    let run = || {
        if snapshot_len == 0
            || snapshot_len > 16 * 1024 * 1024
            || snapshot.is_null()
            || buffer.is_null() && capacity != 0
        {
            return Err(());
        }
        // SAFETY: the caller guarantees `snapshot_len` readable bytes.
        let bytes = unsafe { std::slice::from_raw_parts(snapshot, snapshot_len) };
        let snapshot = std::str::from_utf8(bytes).map_err(|_| ())?;
        let result = reduce(
            snapshot,
            elapsed_seconds,
            logical_processors,
            foreground_pid,
        )?;
        let output = write_summary(&result, elapsed_seconds, logical_processors)?;
        let bytes = output.as_slice();
        if bytes.len() > isize::MAX as usize {
            return Err(());
        }
        if buffer.is_null() {
            return Ok(-(bytes.len() as isize));
        }
        if capacity < bytes.len() {
            return Ok(-(bytes.len() as isize));
        }
        // SAFETY: the caller guarantees `capacity` writable bytes and the
        // validated output length fits within that allocation.
        unsafe { std::ptr::copy_nonoverlapping(bytes.as_ptr(), buffer, bytes.len()) };
        Ok(bytes.len() as isize)
    };
    match catch_unwind(run) {
        Ok(Ok(length)) => length,
        _ => -1,
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::fmt::Write as _;

    #[test]
    fn reduces_counters_targets_and_retained_rows() {
        let snapshot = concat!(
            "OneDrive\t10\t1024\t20_000_000\t2\t3\t10_000_000\n",
            "cs2.exe\t20\t2048\t30_000_000\t4\t3\t10_000_000\n",
            "OneDrive\t30\t4096\t5_000_000\t1\t2\t40_000_000\n",
            "Unknown\t40\t8192\t99\t0\t0\t-1\n",
        )
        .replace('_', "");
        let result = reduce(&snapshot, 2.0, 4, 20).unwrap();
        assert_eq!(result.process_count, 4);
        assert_eq!(result.thread_count, 7);
        assert_eq!(result.comparable_count, 2);
        assert_eq!(result.invalid_deltas, 1);
        assert_eq!(result.retained, vec![0b0111]);
        assert_eq!(result.targets[0].instances, 2);
        assert_eq!(result.targets[0].cpu_seconds, 1.0);
        assert!(!result.targets[0].memory_target);
        assert!(result.foreground_found);
        assert!(result.foreground_comparable);
        assert_eq!(result.foreground_process, "cs2.exe");
        assert!(result.game_active);
        assert_eq!(result.top_process, "cs2.exe");
        assert_eq!(result.duplicate_working_set_candidates, 2);
        let summary = write_summary(&result, 2.0, 4).unwrap();
        assert!(summary.starts_with(b"APL2"));
        assert!(summary.len() < 512);
        let mut accumulator = AdaptiveProcessLoadAccumulator::new(2.0, 4, 20).unwrap();
        for raw_line in snapshot.lines() {
            accumulator.push(parse_row(raw_line).unwrap()).unwrap();
        }
        assert_eq!(summary, accumulator.write_summary().unwrap());
    }

    #[test]
    fn rejects_malformed_rows_and_invalid_windows() {
        assert!(reduce(
            "Good\t1\t0\t0\t0\t3\t-1\nBad\t2\t0\t0\t0\t8\t-1\n",
            1.0,
            1,
            0
        )
        .is_err());
        assert!(reduce("Good\t1\t0\t0\t0\t3\t-1\n", 0.0, 1, 0).is_err());
        assert!(reduce("Good\t1\t0\t0\t0\t3\t-1\n", 1.0, 0, 0).is_err());
        assert!(reduce(" \t1\t0\t0\t0\t3\t-1\n", 1.0, 1, 0).is_err());
        let mut accumulator = AdaptiveProcessLoadAccumulator::new(1.0, 1, 0).unwrap();
        assert!(accumulator
            .push(AdaptiveProcessLoadRow {
                name: "Bad\tName",
                pid: 1,
                working_set: 0,
                cpu_ticks: 0,
                thread_count: 0,
                status: 3,
                previous_ticks: -1,
            })
            .is_err());
    }

    #[test]
    fn retained_mask_has_exact_byte_length() {
        let mut snapshot = String::new();
        for pid in 1..=9 {
            let status = if pid == 9 { 0 } else { 2 };
            let _ = writeln!(snapshot, "Process{pid}\t{pid}\t0\t0\t0\t{status}\t-1");
        }
        let result = reduce(&snapshot, 1.0, 1, 0).unwrap();
        assert_eq!(result.retained, vec![0xFF, 0]);
    }
}
