use super::*;

#[allow(clippy::too_many_arguments)]
pub(super) fn observation_activated(
    prev_present: u8,
    first_ticks: i64,
    first_kind: u8,
    last_ticks: i64,
    last_kind: u8,
    samples: i32,
    was_running: u8,
    running: u8,
    now_ticks: i64,
    now_kind: u8,
) -> bool {
    running != 0
        && now_kind == KIND_UTC
        && prev_present != 0
        && was_running == 0
        && samples >= 1
        && first_kind == KIND_UTC
        && last_kind == KIND_UTC
        && first_ticks <= last_ticks
        && last_ticks <= now_ticks
        && now_ticks - last_ticks <= OBS_MAX_GAP
}

#[no_mangle]
pub extern "C" fn spanky_ai_observation_was_recently_started(
    prev_present: u8,
    first_ticks: i64,
    first_kind: u8,
    last_ticks: i64,
    last_kind: u8,
    samples: i32,
    was_running: u8,
    live_status: i32,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    // ServiceControllerStatus.Running = 4, StartPending = 2.
    let live = live_status == 4 || live_status == 2;
    i32::from(
        live && observation_activated(
            prev_present,
            first_ticks,
            first_kind,
            last_ticks,
            last_kind,
            samples,
            was_running,
            1,
            now_ticks,
            now_kind,
        ),
    )
}

#[derive(Clone, Copy)]
pub(super) struct ObservationRow {
    pub(super) first_ticks: i64,
    pub(super) first_kind: u8,
    pub(super) last_ticks: i64,
    pub(super) last_kind: u8,
    pub(super) samples: i32,
    pub(super) was_running: u8,
}

struct ObservationOutputs {
    first_ticks: *mut i64,
    first_kind: *mut u8,
    last_ticks: *mut i64,
    last_kind: *mut u8,
    samples: *mut i32,
    was_running: *mut u8,
}

fn observation_outputs_valid(out: &ObservationOutputs) -> bool {
    let slots: [*const (); 6] = [
        out.first_ticks as *const (),
        out.first_kind as *const (),
        out.last_ticks as *const (),
        out.last_kind as *const (),
        out.samples as *const (),
        out.was_running as *const (),
    ];
    slots.into_iter().all(|slot| !slot.is_null())
}

pub(super) fn observation_row_valid(
    prev_present: u8,
    row: &ObservationRow,
    now_ticks: i64,
    running: u8,
) -> bool {
    prev_present != 0
        && row.first_kind == KIND_UTC
        && row.last_kind == KIND_UTC
        && row.samples >= 1
        && row.first_ticks <= row.last_ticks
        && row.last_ticks <= now_ticks
        && now_ticks - row.last_ticks <= OBS_MAX_GAP
        && (row.was_running != 0) == (running != 0)
}

unsafe fn observation_write(out: &ObservationOutputs, row: &ObservationRow) {
    *out.first_ticks = row.first_ticks;
    *out.first_kind = row.first_kind;
    *out.last_ticks = row.last_ticks;
    *out.last_kind = row.last_kind;
    *out.samples = row.samples;
    *out.was_running = row.was_running;
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_observation_next(
    prev_present: u8,
    first_ticks: i64,
    first_kind: u8,
    last_ticks: i64,
    last_kind: u8,
    samples: i32,
    was_running: u8,
    now_ticks: i64,
    now_kind: u8,
    running: u8,
    out_first_ticks: *mut i64,
    out_first_kind: *mut u8,
    out_last_ticks: *mut i64,
    out_last_kind: *mut u8,
    out_samples: *mut i32,
    out_was_running: *mut u8,
) -> i32 {
    let out = ObservationOutputs {
        first_ticks: out_first_ticks,
        first_kind: out_first_kind,
        last_ticks: out_last_ticks,
        last_kind: out_last_kind,
        samples: out_samples,
        was_running: out_was_running,
    };
    if !observation_outputs_valid(&out) {
        return -1;
    }
    let row = ObservationRow {
        first_ticks,
        first_kind,
        last_ticks,
        last_kind,
        samples,
        was_running,
    };
    if now_kind != KIND_UTC || !observation_row_valid(prev_present, &row, now_ticks, running) {
        observation_write(
            &out,
            &ObservationRow {
                first_ticks: now_ticks,
                first_kind: now_kind,
                last_ticks: now_ticks,
                last_kind: now_kind,
                samples: 1,
                was_running: running,
            },
        );
        return 0;
    }
    if now_ticks - last_ticks < OBS_SAMPLE_INTERVAL {
        observation_write(&out, &row);
        return 0;
    }
    observation_write(
        &out,
        &ObservationRow {
            last_ticks: now_ticks,
            last_kind: now_kind,
            samples: samples.wrapping_add(1).min(1_000_000),
            was_running: running,
            ..row
        },
    );
    0
}

#[no_mangle]
pub extern "C" fn spanky_ai_has_long_stopped_observation(
    first_ticks: i64,
    first_kind: u8,
    last_ticks: i64,
    last_kind: u8,
    samples: i32,
    was_running: u8,
    now_ticks: i64,
) -> i32 {
    let long = was_running == 0
        && samples >= 6
        && first_kind == KIND_UTC
        && last_kind == KIND_UTC
        && first_ticks <= last_ticks
        && last_ticks <= now_ticks
        && now_ticks - last_ticks <= OBS_MAX_GAP
        && last_ticks - first_ticks >= OBS_LONG_WINDOW;
    i32::from(long)
}

#[no_mangle]
pub extern "C" fn spanky_ai_probe_due(
    last_present: u8,
    last_ticks: i64,
    last_kind: u8,
    now_ticks: i64,
    now_kind: u8,
) -> i32 {
    if now_kind != KIND_UTC {
        return 0;
    }
    if last_present == 0 || last_kind != KIND_UTC || last_ticks > now_ticks {
        return 1;
    }
    i32::from(now_ticks - last_ticks >= PROBE_MIN_INTERVAL)
}

#[no_mangle]
pub extern "C" fn spanky_ai_probe_must_refresh(
    device_probe_due: u8,
    prev_present: u8,
    prev_first_ticks: i64,
    prev_last_ticks: i64,
    prev_samples: i32,
    prev_was_running: u8,
    next_first_ticks: i64,
    next_last_ticks: i64,
    next_samples: i32,
    next_was_running: u8,
) -> i32 {
    if device_probe_due != 0 {
        return 1;
    }
    if prev_present == 0 {
        return 1;
    }
    // Record-struct equality compares DateTime ticks only (Kind is ignored).
    let different = prev_first_ticks != next_first_ticks
        || prev_last_ticks != next_last_ticks
        || prev_samples != next_samples
        || (prev_was_running != 0) != (next_was_running != 0);
    i32::from(different)
}

// ---------------------------------------------------------------------------
// Passive physical-memory A/B/A evidence
// ---------------------------------------------------------------------------
