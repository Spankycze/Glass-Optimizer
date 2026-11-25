use crate::ai_known_game::known_game_units;
use crate::ai_process_cpu::{has_comparable_counter, percent, representative_foreground_coverage};
use crate::net_semantics::{is_cs_whitespace_str, ordinal_eq};
use std::fmt::Write as _;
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

struct Row<'a> {
    name: &'a str,
    pid: i32,
    working_set: i64,
    cpu_ticks: u64,
    thread_count: i32,
    status: u32,
    previous_ticks: i64,
}

fn target_index(name: &str) -> Option<usize> {
    TARGET_NAMES
        .iter()
        .position(|expected| ordinal_eq(name, expected))
}

fn parse_row(line: &str) -> Option<Row<'_>> {
    let mut fields = line.split('\t');
    let name = fields.next()?;
    let pid = fields.next()?.parse::<i32>().ok()?;
    let working_set = fields.next()?.parse::<i64>().ok()?;
    let cpu_ticks = fields.next()?.parse::<u64>().ok()?;
    let thread_count = fields.next()?.parse::<i32>().ok()?;
    let status = fields.next()?.parse::<u32>().ok()?;
    let previous_ticks = fields.next()?.parse::<i64>().ok()?;
    if fields.next().is_some()
        || is_cs_whitespace_str(name)
        || name.contains('\r')
        || name.contains('\n')
        || pid <= 0
        || working_set < 0
        || thread_count < 0
        || status & !7 != 0
        || previous_ticks < -1
        || status & 4 != 0 && previous_ticks < 0
    {
        return None;
    }
    Some(Row {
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
    if snapshot.is_empty()
        || !elapsed_seconds.is_finite()
        || elapsed_seconds <= 0.0
        || logical_processors <= 0
        || foreground_pid < 0
    {
        return Err(());
    }

    let mut result = Reduction::default();
    let mut known_game_name = Vec::new();
    for raw_line in snapshot.split('\n') {
        let line = raw_line.strip_suffix('\r').unwrap_or(raw_line);
        if line.is_empty() {
            continue;
        }
        let row = parse_row(line).ok_or(())?;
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
            elapsed_seconds,
            logical_processors,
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
        if row_index % 8 == 0 {
            result.retained.push(0);
        }
        if cpu_known {
            result.retained[row_index / 8] |= 1 << (row_index % 8);
        }

        if foreground_pid != 0 && row.pid == foreground_pid {
            result.foreground_found = true;
            result.foreground_comparable = comparable;
            result.foreground_process.clear();
            result.foreground_process.push_str(row.name);
        }

        known_game_name.clear();
        known_game_name.extend(row.name.encode_utf16());
        if known_game_units(&known_game_name) {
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
    }

    result.duplicate_working_set_candidates = result
        .targets
        .iter()
        .filter(|target| target.instances > 1)
        .map(|target| target.instances)
        .sum();
    result.representative_coverage = representative_foreground_coverage(
        result.comparable_count,
        result.process_count,
        result.foreground_comparable,
    );
    Ok(result)
}

fn write_summary(result: &Reduction, elapsed_seconds: f64, logical_processors: i32) -> String {
    let total_percent = (result.total_cpu_seconds / elapsed_seconds * 100.0
        / logical_processors as f64)
        .clamp(0.0, 100.0);
    let top_percent = (result.top_cpu_seconds / elapsed_seconds * 100.0
        / logical_processors as f64)
        .clamp(0.0, 100.0);
    let mut output = String::with_capacity(2048);
    let _ = writeln!(output, "APLS1");
    let _ = writeln!(output, "{}", result.process_count);
    let _ = writeln!(output, "{}", result.thread_count);
    let _ = writeln!(output, "{}", result.comparable_count);
    let _ = writeln!(output, "{}", result.invalid_deltas);
    let _ = writeln!(output, "{}", result.reused_names);
    let _ = writeln!(output, "{}", result.native_names);
    let _ = writeln!(output, "{}", u8::from(result.foreground_found));
    let _ = writeln!(output, "{}", u8::from(result.foreground_comparable));
    let _ = writeln!(output, "{}", u8::from(result.game_active));
    let _ = writeln!(output, "{total_percent:?}");
    let _ = writeln!(output, "{}", result.foreground_process);
    let _ = writeln!(output, "{}", result.top_process);
    let _ = writeln!(output, "{top_percent:?}");
    let _ = writeln!(output, "{}", result.duplicate_working_set_candidates);
    let _ = writeln!(output, "{}", u8::from(result.representative_coverage));
    for byte in &result.retained {
        let _ = write!(output, "{byte:02X}");
    }
    output.push('\n');
    for (name, target) in TARGET_NAMES.iter().zip(result.targets) {
        let cpu_percent = if target.instances == 1 && target.comparable {
            percent(target.cpu_seconds, elapsed_seconds, logical_processors)
                .map(|value| format!("{value:?}"))
                .unwrap_or_default()
        } else {
            String::new()
        };
        let pid = if target.instances == 1 { target.pid } else { 0 };
        let _ = writeln!(
            output,
            "{name}\t{}\t{pid}\t{}\t{cpu_percent}\t{}\t{}",
            target.instances,
            u8::from(target.comparable),
            target.working_set,
            u8::from(target.working_set_readable),
        );
    }
    output
}

/// Reduces a mode-8 adaptive process snapshot without materializing managed rows.
/// A null buffer/zero capacity returns the required size as a negative value.
/// # Safety
/// `snapshot` must point to `snapshot_len` readable UTF-8 bytes. `buffer` must be
/// null or point to `capacity` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn spanky_reduce_adaptive_process_load_utf8(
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
        let output = write_summary(&result, elapsed_seconds, logical_processors);
        let bytes = output.as_bytes();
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
        let summary = write_summary(&result, 2.0, 4);
        assert!(summary.starts_with("APLS1\n4\n7\n2\n1\n"));
        assert!(summary.contains("OneDrive\t2\t0\t0\t\t0\t0\n"));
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
