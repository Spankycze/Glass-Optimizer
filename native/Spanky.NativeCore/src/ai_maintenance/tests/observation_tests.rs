use super::*;

#[test]
fn observation_row_gate_requires_utc_ordered_stamps() {
    let row = super::observation_state::ObservationRow {
        first_ticks: 100,
        first_kind: KIND_UTC,
        last_ticks: 200,
        last_kind: KIND_UTC,
        samples: 2,
        was_running: 1,
    };
    assert!(observation_row_valid(1, &row, 300, 1));
    assert!(!observation_row_valid(0, &row, 300, 1));
    assert!(!observation_row_valid(1, &row, 300, 0));
    assert!(!observation_row_valid(1, &row, 199, 1));
    assert!(!observation_row_valid(1, &row, 200 + OBS_MAX_GAP + 1, 1));
    let mut bad_kind = row;
    bad_kind.last_kind = 0;
    assert!(!observation_row_valid(1, &bad_kind, 300, 1));
    let mut no_samples = row;
    no_samples.samples = 0;
    assert!(!observation_row_valid(1, &no_samples, 300, 1));
}
#[test]
fn observation_next_resets_skips_or_counts_samples() {
    let (mut ft, mut fkind, mut lt, mut lkind, mut samples, mut was) =
        (0i64, 0u8, 0i64, 0u8, 0i32, 0u8);
    unsafe {
        assert_eq!(
            spanky_ai_observation_next(
                1,
                100,
                KIND_UTC,
                200,
                KIND_UTC,
                2,
                1,
                300,
                KIND_UTC,
                1,
                std::ptr::null_mut(),
                &mut fkind,
                &mut lt,
                &mut lkind,
                &mut samples,
                &mut was
            ),
            -1
        );
        assert_eq!(
            spanky_ai_observation_next(
                1,
                100,
                KIND_UTC,
                200,
                KIND_UTC,
                2,
                1,
                300,
                KIND_UTC,
                1,
                &mut ft,
                &mut fkind,
                &mut lt,
                &mut lkind,
                &mut samples,
                &mut was
            ),
            0
        );
    }
    assert_eq!((ft, lt, samples, was), (100, 200, 2, 1));
    let next_now = 200 + OBS_SAMPLE_INTERVAL;
    unsafe {
        assert_eq!(
            spanky_ai_observation_next(
                1,
                100,
                KIND_UTC,
                200,
                KIND_UTC,
                2,
                1,
                next_now,
                KIND_UTC,
                1,
                &mut ft,
                &mut fkind,
                &mut lt,
                &mut lkind,
                &mut samples,
                &mut was
            ),
            0
        );
    }
    assert_eq!((ft, lt, samples, was), (100, next_now, 3, 1));
    unsafe {
        assert_eq!(
            spanky_ai_observation_next(
                0,
                100,
                KIND_UTC,
                200,
                KIND_UTC,
                2,
                1,
                400,
                KIND_UTC,
                1,
                &mut ft,
                &mut fkind,
                &mut lt,
                &mut lkind,
                &mut samples,
                &mut was
            ),
            0
        );
    }
    assert_eq!(
        (ft, fkind, lt, lkind, samples, was),
        (400, KIND_UTC, 400, KIND_UTC, 1, 1)
    );
}
#[test]
fn quiet_epoch_reports_now_invalid_preconditions_and_previous_start() {
    let now = 639_000_000_000_000_000;
    let prev = now - 600 * TPS;
    let ticks = [now - 400 * TPS, now - 200 * TPS, now];
    let kinds = [KIND_UTC; 3];
    let loads = [1.0f64; 3];
    let (mut out_ticks, mut out_kind) = (0i64, 0u8);
    unsafe {
        assert_eq!(
            spanky_ai_next_quiet_epoch_start(
                1,
                prev,
                KIND_UTC,
                ticks.as_ptr(),
                kinds.as_ptr(),
                loads.as_ptr(),
                3,
                1,
                now,
                KIND_UTC,
                std::ptr::null_mut(),
                &mut out_kind
            ),
            -1
        );
        assert_eq!(
            spanky_ai_next_quiet_epoch_start(
                1,
                prev,
                KIND_UTC,
                ticks.as_ptr(),
                kinds.as_ptr(),
                loads.as_ptr(),
                3,
                1,
                now,
                KIND_UTC,
                &mut out_ticks,
                &mut out_kind
            ),
            2
        );
    }
    assert_eq!((out_ticks, out_kind), (prev, KIND_UTC));
    unsafe {
        assert_eq!(
            spanky_ai_next_quiet_epoch_start(
                1,
                prev,
                KIND_UTC,
                ticks.as_ptr(),
                kinds.as_ptr(),
                loads.as_ptr(),
                3,
                0,
                now,
                KIND_UTC,
                &mut out_ticks,
                &mut out_kind
            ),
            0
        );
        assert_eq!(
            spanky_ai_next_quiet_epoch_start(
                1,
                now,
                KIND_UTC,
                ticks.as_ptr(),
                kinds.as_ptr(),
                loads.as_ptr(),
                3,
                1,
                now,
                KIND_UTC,
                &mut out_ticks,
                &mut out_kind
            ),
            1
        );
    }
    assert_eq!((out_ticks, out_kind), (now, KIND_UTC));
    let late_ticks = [now - 400 * TPS, now - 200 * TPS, now + 1];
    let late_loads = [1.0f64, 1.0, 9.0];
    unsafe {
        assert_eq!(
            spanky_ai_next_quiet_epoch_start(
                1,
                prev,
                KIND_UTC,
                late_ticks.as_ptr(),
                kinds.as_ptr(),
                loads.as_ptr(),
                3,
                1,
                now,
                KIND_UTC,
                &mut out_ticks,
                &mut out_kind
            ),
            1
        );
        assert_eq!(
            spanky_ai_next_quiet_epoch_start(
                1,
                prev,
                KIND_UTC,
                ticks.as_ptr(),
                kinds.as_ptr(),
                late_loads.as_ptr(),
                3,
                1,
                now,
                KIND_UTC,
                &mut out_ticks,
                &mut out_kind
            ),
            1
        );
    }
    let single = [now];
    unsafe {
        assert_eq!(
            spanky_ai_next_quiet_epoch_start(
                1,
                prev,
                KIND_UTC,
                single.as_ptr(),
                kinds.as_ptr(),
                loads.as_ptr(),
                1,
                1,
                now,
                KIND_UTC,
                &mut out_ticks,
                &mut out_kind
            ),
            1
        );
    }
}

#[test]
fn candidate_observation_start_credits_only_the_running_epoch() {
    let now = 639_000_000_000_000_000;
    assert_eq!(
        candidate_observation_start_ticks(now, now - 10 * TPS, None),
        now - 10 * TPS
    );
    assert_eq!(
        candidate_observation_start_ticks(now, now - 120 * TPS, None),
        now - 60 * TPS
    );
    assert_eq!(
        candidate_observation_start_ticks(now, now - 30 * TPS, Some(now - 20 * TPS)),
        now - 20 * TPS
    );
    assert_eq!(
        candidate_observation_start_ticks(now, now - 90 * TPS, Some(now - 10 * TPS)),
        now - 10 * TPS
    );
    assert_eq!(
        candidate_observation_start_ticks(now, now - 90 * TPS, Some(now - 200 * TPS)),
        now - 60 * TPS
    );
    assert_eq!(
        candidate_observation_start_ticks(now, now - 90 * TPS, Some(now + 5 * TPS)),
        now
    );
}

#[test]
fn quiet_sample_appends_restarts_or_reports_not_comparable() {
    let now = 639_000_000_000_000_000;
    let ticks = [now - 40 * TPS, now - 20 * TPS];
    let kinds = [KIND_UTC, KIND_UTC];
    let loads = [1.0f64, 1.0];
    let (mut action, mut present, mut out_ticks, mut out_kind) = (-1i32, 9u8, 0i64, 9u8);
    unsafe {
        assert_eq!(
            spanky_ai_quiet_sample_and_next_epoch(
                1, now - 60 * TPS, KIND_UTC, ticks.as_ptr(), kinds.as_ptr(), loads.as_ptr(), 2, 1,
                now, KIND_UTC, 1.0, std::ptr::null_mut(), &mut present, &mut out_ticks, &mut out_kind
            ),
            -1
        );
        assert_eq!(
            spanky_ai_quiet_sample_and_next_epoch(
                1, now - 60 * TPS, KIND_UTC, ticks.as_ptr(), kinds.as_ptr(), loads.as_ptr(), 5, 1,
                now, KIND_UTC, 1.0, &mut action, &mut present, &mut out_ticks, &mut out_kind
            ),
            -1
        );
        assert_eq!(
            spanky_ai_quiet_sample_and_next_epoch(
                1, now - 60 * TPS, KIND_UTC, ticks.as_ptr(), kinds.as_ptr(), loads.as_ptr(), 2, 0,
                now, KIND_UTC, 1.0, &mut action, &mut present, &mut out_ticks, &mut out_kind
            ),
            0
        );
    }
    assert_eq!((action, present), (0, 0));

    let (mut action, mut present, mut out_ticks, mut out_kind) = (-1i32, 9u8, 0i64, 9u8);
    unsafe {
        assert_eq!(
            spanky_ai_quiet_sample_and_next_epoch(
                1, now - 60 * TPS, KIND_UTC, ticks.as_ptr(), kinds.as_ptr(), loads.as_ptr(), 2, 1,
                now, KIND_UTC, 1.0, &mut action, &mut present, &mut out_ticks, &mut out_kind
            ),
            0
        );
    }
    assert_eq!((action, present), (2, 1));
    assert_eq!((out_ticks, out_kind), (now - 60 * TPS, KIND_UTC));

    let (mut action, mut present, mut out_ticks, mut out_kind) = (-1i32, 9u8, 0i64, 9u8);
    let restart_kinds = [KIND_UTC, 0];
    unsafe {
        assert_eq!(
            spanky_ai_quiet_sample_and_next_epoch(
                1, now - 60 * TPS, KIND_UTC, ticks.as_ptr(), restart_kinds.as_ptr(),
                loads.as_ptr(), 2, 1, now, KIND_UTC, 1.0, &mut action, &mut present, &mut out_ticks,
                &mut out_kind
            ),
            0
        );
    }
    assert_eq!((action, present), (3, 1));
    assert_eq!((out_ticks, out_kind), (now, KIND_UTC));
}
