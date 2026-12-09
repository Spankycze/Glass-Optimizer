use super::super::quiet::spanky_ai_quiet_append_decision;
use super::super::*;
use super::NOW;

fn append(
    ticks: &[i64],
    kinds: &[u8],
    loads: &[f64],
    comparable: u8,
    new_ticks: i64,
    new_kind: u8,
    new_load: f64,
) -> i32 {
    // SAFETY: the arrays outlive the call and count matches their length.
    unsafe {
        spanky_ai_quiet_append_decision(
            ticks.as_ptr(),
            kinds.as_ptr(),
            loads.as_ptr(),
            ticks.len() as u32,
            comparable,
            new_ticks,
            new_kind,
            new_load,
        )
    }
}

#[test]
fn an_empty_quiet_queue_appends_the_first_sample() {
    assert_eq!(append(&[], &[], &[], 1, NOW, KIND_UTC, 1.0), 2);
}

#[test]
fn an_inadmissible_sample_only_clears_the_queue() {
    let ticks = [NOW];
    let kinds = [KIND_UTC];
    let loads = [1.0];
    assert_eq!(append(&ticks, &kinds, &loads, 0, NOW + 1, KIND_UTC, 1.0), 0);
    assert_eq!(append(&ticks, &kinds, &loads, 1, NOW + 1, 0, 1.0), 0);
    assert_eq!(
        append(&ticks, &kinds, &loads, 1, NOW + 1, KIND_UTC, f64::NAN),
        0
    );
    assert_eq!(append(&ticks, &kinds, &loads, 1, NOW + 1, KIND_UTC, 6.0), 0);
}

#[test]
fn a_corrupt_quiet_queue_restarts_with_the_new_sample() {
    let new = NOW + MAX_SAMPLE_GAP;
    // More samples than the window holds.
    let ticks = [
        0,
        MIN_SAMPLE_GAP,
        2 * MIN_SAMPLE_GAP,
        3 * MIN_SAMPLE_GAP,
        4 * MIN_SAMPLE_GAP,
    ];
    let kinds = [KIND_UTC; 5];
    let loads = [1.0; 5];
    assert_eq!(append(&ticks, &kinds, &loads, 1, new, KIND_UTC, 1.0), 3);
    // A non-UTC sample.
    let kinds = [KIND_UTC, 0];
    let ticks = [0, MIN_SAMPLE_GAP];
    let loads = [1.0, 1.0];
    assert_eq!(append(&ticks, &kinds, &loads, 1, new, KIND_UTC, 1.0), 3);
    // A load outside the quiet bound.
    let kinds = [KIND_UTC, KIND_UTC];
    let loads = [1.0, 7.0];
    assert_eq!(append(&ticks, &kinds, &loads, 1, new, KIND_UTC, 1.0), 3);
    // A gap between stored samples that is too short.
    let ticks = [0, MIN_SAMPLE_GAP - 1];
    let loads = [1.0, 1.0];
    assert_eq!(
        append(
            &ticks,
            &kinds,
            &loads,
            1,
            NOW + MAX_SAMPLE_GAP,
            KIND_UTC,
            1.0
        ),
        3
    );
}

#[test]
fn the_quiet_gap_decides_skip_append_or_restart() {
    let ticks = [0, MIN_SAMPLE_GAP];
    let kinds = [KIND_UTC, KIND_UTC];
    let loads = [1.0, 1.0];
    let last = MIN_SAMPLE_GAP;
    // A clock rollback restarts the epoch.
    assert_eq!(
        append(&ticks, &kinds, &loads, 1, last - 1, KIND_UTC, 1.0),
        3
    );
    // A gap longer than the window restarts it too.
    assert_eq!(
        append(
            &ticks,
            &kinds,
            &loads,
            1,
            last + MAX_SAMPLE_GAP + 1,
            KIND_UTC,
            1.0
        ),
        3
    );
    // A gap below the minimum is only skipped.
    assert_eq!(
        append(&ticks, &kinds, &loads, 1, last + 1, KIND_UTC, 1.0),
        1
    );
    // A gap inside the window appends.
    assert_eq!(
        append(
            &ticks,
            &kinds,
            &loads,
            1,
            last + MIN_SAMPLE_GAP,
            KIND_UTC,
            1.0
        ),
        2
    );
    assert_eq!(
        append(
            &ticks,
            &kinds,
            &loads,
            1,
            last + MAX_SAMPLE_GAP,
            KIND_UTC,
            1.0
        ),
        2
    );
}

#[test]
fn the_quiet_append_refuses_missing_arrays() {
    // SAFETY: null arrays with a non-zero count are rejected before any read.
    let status = unsafe {
        spanky_ai_quiet_append_decision(
            std::ptr::null(),
            std::ptr::null(),
            std::ptr::null(),
            1,
            1,
            NOW,
            KIND_UTC,
            1.0,
        )
    };
    assert_eq!(status, -1);
}
