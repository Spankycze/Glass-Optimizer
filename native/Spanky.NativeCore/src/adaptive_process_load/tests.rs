use super::part1::*;
use super::part2::*;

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

fn row(name: &str, pid: i32, status: u32, previous_ticks: i64) -> AdaptiveProcessLoadRow<'_> {
    AdaptiveProcessLoadRow {
        name,
        pid,
        working_set: 0,
        cpu_ticks: 0,
        thread_count: 0,
        status,
        previous_ticks,
    }
}

#[test]
fn push_rejects_each_invalid_field() {
    let mut accumulator = AdaptiveProcessLoadAccumulator::new(1.0, 1, 0).unwrap();
    assert!(accumulator.push(row("a\tb", 1, 3, -1)).is_err());
    assert!(accumulator.push(row("a\nb", 1, 3, -1)).is_err());
    assert!(accumulator.push(row("a\tb", 1, 3, -1)).is_err());
    assert!(accumulator.push(row("ok", 0, 3, -1)).is_err());
    assert!(accumulator.push(row("ok", 1, 8, -1)).is_err());
    assert!(accumulator.push(row("ok", 1, 3, -2)).is_err());
    assert!(accumulator.push(row("ok", 1, 7, -1)).is_err());
    let mut negative = row("ok", 1, 3, -1);
    negative.working_set = -1;
    assert!(accumulator.push(negative).is_err());
    let mut threads = row("ok", 1, 3, -1);
    threads.thread_count = -1;
    assert!(accumulator.push(threads).is_err());
    assert_eq!(accumulator.result.process_count, 0);
}

fn row_with_ticks(
    name: &str,
    pid: i32,
    status: u32,
    previous_ticks: i64,
    cpu_ticks: u64,
) -> AdaptiveProcessLoadRow<'_> {
    AdaptiveProcessLoadRow {
        cpu_ticks,
        ..row(name, pid, status, previous_ticks)
    }
}

#[test]
fn push_counts_reuse_and_missing_counters() {
    let mut accumulator = AdaptiveProcessLoadAccumulator::new(2.0, 4, 0).unwrap();
    accumulator
        .push(row_with_ticks("Known", 1, 3, 10, 20))
        .unwrap();
    accumulator
        .push(row_with_ticks("Reused", 2, 6, 10, 20))
        .unwrap();
    accumulator
        .push(row_with_ticks("Future", 3, 2, 10, 5))
        .unwrap();
    accumulator.push(row("NoCpu", 4, 0, -1)).unwrap();
    let result = accumulator.into_reduction();
    assert_eq!(result.process_count, 4);
    assert_eq!(result.comparable_count, 2);
    assert_eq!(result.invalid_deltas, 1);
    assert_eq!(result.reused_names, 1);
    assert_eq!(result.native_names, 3);
    assert_eq!(result.retained, vec![0b111]);
}

#[test]
fn target_instances_keep_the_first_memory_and_latest_pid() {
    let mut accumulator = AdaptiveProcessLoadAccumulator::new(1.0, 1, 0).unwrap();
    let mut first = row("OneDrive", 10, 1, -1);
    first.working_set = 100;
    accumulator.push(first).unwrap();
    let mut second = row("OneDrive", 11, 0, -1);
    second.working_set = 200;
    accumulator.push(second).unwrap();
    let result = accumulator.into_reduction();
    assert_eq!(result.targets[0].instances, 2);
    assert_eq!(result.targets[0].pid, 11);
    assert_eq!(result.targets[0].working_set, 0);
    assert!(!result.targets[0].working_set_readable);
    assert!(!result.targets[0].memory_target);
    assert_eq!(result.duplicate_working_set_candidates, 2);
}

#[test]
fn foreground_row_records_only_its_own_comparability() {
    let mut accumulator = AdaptiveProcessLoadAccumulator::new(2.0, 1, 5).unwrap();
    accumulator.push(row("Other", 1, 3, 10_000_000)).unwrap();
    assert!(!accumulator.result.foreground_found);
    accumulator.push(row("Foreground", 5, 0, -1)).unwrap();
    assert!(accumulator.result.foreground_found);
    assert!(!accumulator.result.foreground_comparable);
    assert_eq!(accumulator.result.foreground_process, "Foreground");
}

#[test]
fn game_names_mark_the_activity_flag() {
    let mut accumulator = AdaptiveProcessLoadAccumulator::new(1.0, 1, 0).unwrap();
    accumulator.push(row("cs2.exe", 1, 0, -1)).unwrap();
    assert!(accumulator.result.game_active);
}
