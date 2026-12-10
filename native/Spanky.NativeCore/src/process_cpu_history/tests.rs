use super::*;

fn prepare(history: &mut ProcessCpuHistory, rows: &[(u32, &str, u64)]) -> u64 {
    history.begin_prepare();
    for &(pid, name, ticks) in rows {
        history.stage(pid, name, ticks, Some(1));
    }
    assert!(history.finish_prepare());
    history.preparation_id
}

fn mask(rows: usize, retained: &[usize]) -> Vec<u8> {
    let mut value = vec![0u8; rows.div_ceil(8)];
    for &index in retained {
        value[index / 8] |= 1u8 << (index % 8);
    }
    value
}

#[test]
fn matches_pid_creation_time_and_dotnet_ordinal_ignore_case_name() {
    let mut history = ProcessCpuHistory::new();
    let id = prepare(
        &mut history,
        &[(42, "I", 10), (43, "ſ", 20), (44, "K", 30), (45, "ı", 40)],
    );
    assert!(history.commit(id, &mask(4, &[0, 1, 2, 3]), 4));
    assert_eq!(history.previous_cpu_ticks(42, "i", Some(1)), Some(10));
    assert_eq!(history.previous_cpu_ticks(42, "ı", Some(1)), None);
    assert_eq!(history.previous_cpu_ticks(43, "S", Some(1)), Some(20));
    assert_eq!(history.previous_cpu_ticks(44, "k", Some(1)), None);
    assert_eq!(history.previous_cpu_ticks(44, "K", Some(1)), Some(30));
    assert_eq!(history.previous_cpu_ticks(45, "I", Some(1)), None);
    assert_eq!(history.previous_cpu_ticks(45, "ı", Some(1)), Some(40));
    assert_eq!(history.previous_cpu_ticks(42, "other", Some(1)), None);
    assert_eq!(history.previous_cpu_ticks(46, "I", Some(1)), None);
    assert_eq!(history.previous_cpu_ticks(42, "i", Some(2)), None);
    assert_eq!(history.previous_cpu_ticks(42, "i", None), None);
}

#[test]
fn retained_mask_duplicates_and_clamping_match_managed_history() {
    let mut history = ProcessCpuHistory::new();
    let id = prepare(
        &mut history,
        &[
            (7, "first", 1),
            (7, "second", 2),
            (8, "skipped", 3),
            (9, "max", u64::MAX),
        ],
    );
    assert!(history.commit(id, &mask(4, &[0, 1, 3]), 4));
    assert_eq!(history.previous_cpu_ticks(7, "first", Some(1)), None);
    assert_eq!(history.previous_cpu_ticks(7, "second", Some(1)), Some(2));
    assert_eq!(history.previous_cpu_ticks(8, "skipped", Some(1)), None);
    assert_eq!(
        history.previous_cpu_ticks(9, "max", Some(1)),
        Some(i64::MAX)
    );

    history.begin_prepare();
    history.stage(10, "readable", 5, Some(1));
    history.stage_unreadable();
    assert!(history.finish_prepare());
    assert!(history.commit(history.preparation_id, &mask(2, &[0]), 2));
    assert_eq!(history.previous_cpu_ticks(10, "readable", Some(1)), Some(5));
}

#[test]
fn failed_or_uncommitted_prepare_preserves_previous() {
    let mut history = ProcessCpuHistory::new();
    let id = prepare(&mut history, &[(1, "stable", 10)]);
    assert!(history.commit(id, &mask(1, &[0]), 1));
    let stale = prepare(&mut history, &[(1, "stable", 20), (2, "new", 30)]);
    assert!(!history.commit(stale, &mask(2, &[0, 1]), 1));
    assert!(!history.commit(stale, &[0xff, 0xff], 2));
    assert_eq!(history.previous_cpu_ticks(1, "stable", Some(1)), Some(10));
    assert_eq!(history.previous_cpu_ticks(2, "new", Some(1)), None);
    let current = prepare(&mut history, &[(1, "stable", 40)]);
    assert_eq!(history.previous_cpu_ticks(1, "stable", Some(1)), Some(10));
    assert!(history.commit(current, &mask(1, &[0]), 1));
    assert_eq!(history.previous_cpu_ticks(1, "stable", Some(1)), Some(40));
}

#[test]
fn adaptive_name_preserves_reuse_refresh_foreground_and_counter_reset() {
    let mut history = ProcessCpuHistory::new();
    let id = prepare(&mut history, &[(7, "cached", 100)]);
    assert!(history.commit(id, &mask(1, &[0]), 1));

    let (source, previous) = history.adaptive_source(7, true, false, 0, true, 100, Some(1));
    assert_eq!(history.adaptive_name(source, "fresh"), "cached");
    assert_eq!(previous, 100);
    assert!(matches!(source, AdaptiveNameSource::Previous(_)));

    let (source, previous) = history.adaptive_source(7, true, false, 0, true, 99, Some(1));
    assert_eq!(history.adaptive_name(source, "fresh"), "fresh");
    assert_eq!(previous, 100);
    assert!(matches!(source, AdaptiveNameSource::Current));

    for (comparable, refresh, foreground, known) in [
        (false, false, 0, true),
        (true, true, 0, true),
        (true, false, 7, true),
        (true, false, 0, false),
    ] {
        let (source, previous) =
            history.adaptive_source(7, comparable, refresh, foreground, known, 100, Some(1));
        assert_eq!(history.adaptive_name(source, "fresh"), "fresh");
        assert_eq!(previous, if comparable { 100 } else { -1 });
        assert!(matches!(source, AdaptiveNameSource::Current));
    }

    for creation_time in [Some(2), None] {
        let (source, previous) =
            history.adaptive_source(7, true, false, 0, true, 100, creation_time);
        assert_eq!(history.adaptive_name(source, "fresh"), "fresh");
        assert_eq!(previous, -1);
        assert!(matches!(source, AdaptiveNameSource::Current));
    }

    let (source, previous) = history.adaptive_source(8, true, false, 0, true, 100, Some(1));
    assert_eq!(history.adaptive_name(source, "new"), "new");
    assert_eq!(previous, -1);
    assert!(matches!(source, AdaptiveNameSource::Current));
}

#[test]
fn reset_clears_previous_and_invalidates_prepare() {
    let mut history = ProcessCpuHistory::new();
    let id = prepare(&mut history, &[(1, "stable", 10)]);
    assert!(history.commit(id, &mask(1, &[0]), 1));
    let stale = prepare(&mut history, &[(2, "pending", 20)]);
    history.reset();
    assert!(!history.commit(stale, &mask(1, &[0]), 1));
    assert_eq!(history.previous_cpu_ticks(1, "stable", Some(1)), None);
    assert_eq!(history.previous_cpu_ticks(2, "pending", Some(1)), None);
}

#[test]
fn empty_snapshot_commit_clears_history() {
    let mut history = ProcessCpuHistory::new();
    let first = prepare(&mut history, &[(1, "gone", 10)]);
    assert!(history.commit(first, &mask(1, &[0]), 1));
    let empty = prepare(&mut history, &[]);
    assert!(history.commit(empty, &[], 0));
    assert_eq!(history.previous_cpu_ticks(1, "gone", Some(1)), None);
}
